import Foundation
import Darwin
import DiskArbitration

struct StorageUnit: Identifiable {
    let id: String
    let name: String
    let totalBytes: Int64
    let freeBytes: Int64
    let isInternal: Bool

    var usedBytes: Int64 { max(totalBytes - freeBytes, 0) }
    var fraction: Double? { totalBytes > 0 ? min(Double(usedBytes) / Double(totalBytes), 1) : nil }
    var usedText: String { ByteCountFormatter.string(fromByteCount: usedBytes, countStyle: .decimal) }
    var totalText: String { ByteCountFormatter.string(fromByteCount: totalBytes, countStyle: .decimal) }
}

// diskutil 的 plist 一次提供所有 APFS 容器的容量和卷角色，包括有配额、未挂载的卷。
struct APFSInventory: Decodable {
    struct Container: Decodable {
        let id: String
        let capacity: Int64?
        let available: Int64?
        let volumes: [Volume]
        enum CodingKeys: String, CodingKey {
            case id = "ContainerReference", capacity = "CapacityCeiling", available = "CapacityFree", volumes = "Volumes"
        }
    }
    struct Volume: Decodable {
        let id: String
        let roles: [String]?
        enum CodingKeys: String, CodingKey { case id = "DeviceIdentifier", roles = "Roles" }
    }
    let containers: [Container]
    enum CodingKeys: String, CodingKey { case containers = "Containers" }

    static func read() -> Self? {
        let process = Process(), pipe = Pipe()
        process.executableURL = URL(fileURLWithPath: "/usr/sbin/diskutil")
        process.arguments = ["apfs", "list", "-plist"]
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        do { try process.run() } catch { return nil }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { return nil }
        return try? PropertyListDecoder().decode(Self.self, from: data)
    }
}

enum VolumeProbe {
    private static let auxiliaryRoles: Set<String> = [
        "preboot", "recovery", "vm", "update", "iscpreboot", "xart", "hardware", "prelogin", "baseband",
    ]

    static func run() -> [StorageUnit] {
        // 预留一项，并在挂载清单增长时重读，避免末尾挂载点丢失。
        var count = getfsstat(nil, 0, MNT_NOWAIT)
        while count > 0 {
            let capacity = Int(count) + 1
            guard let bytes = Int32(exactly: capacity * MemoryLayout<statfs>.stride) else { return [] }
            var mounts = Array<statfs>(repeating: .init(), count: capacity)
            count = getfsstat(&mounts, bytes, MNT_NOWAIT)
            guard count > 0 else { return [] }
            if count < capacity {
                return units(mounts.prefix(Int(count)), inventory: APFSInventory.read())
            }
            count = getfsstat(nil, 0, MNT_NOWAIT)
        }
        return []
    }

    static func units(_ mounts: ArraySlice<statfs>, inventory: APFSInventory?) -> [StorageUnit] {
        var containers: [String: APFSInventory.Container] = [:]
        var roles: [String: [String]] = [:]
        for container in inventory?.containers ?? [] {
            containers[container.id] = container
            for volume in container.volumes { roles[volume.id] = volume.roles ?? [] }
        }

        struct Group {
            var names: [String] = []
            var root = false
            var total: Int64 = 0
            var free: Int64 = 0
        }
        var groups: [String: Group] = [:]
        for fs in mounts {
            let type = fixedStr(fs.f_fstypename)
            guard type == "apfs" || type == "hfs" else { continue }
            let path = fixedStr(fs.f_mntonname)
            let url = URL(fileURLWithPath: path)
            let root = path == "/"
            guard root || (url.deletingLastPathComponent().path == "/Volumes" && !url.lastPathComponent.hasPrefix("."))
            else { continue }
            let source = fixedStr(fs.f_mntfromname)
            guard source.hasPrefix("/dev/disk") else { continue }
            let bsd = String(source.dropFirst(5))
            var id = bsd
            var total: Int64 = 0, free: Int64 = 0
            if type == "apfs" {
                // diskNsM 以及启动快照 diskNsMsK 都属于合成容器 diskN。
                let parts = bsd.dropFirst(4).split(separator: "s")
                guard let number = parts.first, UInt32(number) != nil else { continue }
                id = "disk" + number
                let volume = parts.count >= 2 ? id + "s" + parts[1] : bsd
                if !root && (roles[volume] ?? []).contains(where: { auxiliaryRoles.contains($0.lowercased()) }) { continue }
                if let container = containers[id], let size = container.capacity, let available = container.available,
                   size > 0, (0...size).contains(available) {
                    total = size
                    free = available
                }
            } else {
                let blockSize = UInt64(fs.f_bsize)
                if blockSize > 0, fs.f_blocks <= UInt64(Int64.max) / blockSize, fs.f_bavail <= fs.f_blocks {
                    total = Int64(fs.f_blocks * blockSize)
                    free = Int64(fs.f_bavail * blockSize)
                }
            }
            let name = root ? FileManager.default.displayName(atPath: "/") : url.lastPathComponent
            var group = groups[id] ?? Group()
            let displayName = name == "/" ? "Macintosh HD" : name
            if !group.names.contains(displayName) { group.names.append(displayName) }
            group.root = group.root || root
            group.total = total
            group.free = free
            groups[id] = group
        }

        let session = DASessionCreate(kCFAllocatorDefault)
        return groups.map { id, group in
            var isInternal = group.root
            if !isInternal, let session, let disk = DADiskCreateFromBSDName(kCFAllocatorDefault, session, "/dev/\(id)"),
               let description = DADiskCopyDescription(disk) as? [String: Any] {
                isInternal = description[kDADiskDescriptionDeviceInternalKey as String] as? Bool == true
            }
            return StorageUnit(id: id, name: group.names.joined(separator: " + "), totalBytes: group.total,
                               freeBytes: group.free, isInternal: isInternal)
        }.sorted {
            if $0.isInternal != $1.isInternal { return $0.isInternal }
            return $0.name < $1.name
        }
    }
}

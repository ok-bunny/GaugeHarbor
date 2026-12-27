import Darwin
import Foundation
import OSLog

/// Only these display values leave the process. Serial numbers, paths and interface IDs stay local.
struct PanelStatus {
    private var resources: [String: Any]?
    private var storage: [String: Any]?

    mutating func updateResources(at date: Date, cpu: Double?, memory: MemoryUsage?, network: NetworkRate?) {
        let percent = cpu.flatMap { $0.isFinite ? min(1, max(0, $0)) * 100 : nil }
        func rate(_ value: Double?) -> Double? {
            value.flatMap { $0.isFinite && $0 >= 0 ? $0 : nil }
        }
        resources = [
            "sampledAt": milliseconds(date),
            "cpuPercent": percent as Any,
            "memoryUsedBytes": memory?.usedBytes as Any,
            "memoryTotalBytes": memory?.totalBytes as Any,
            "downloadBytesPerSecond": rate(network?.downloadBytesPerSecond) as Any,
            "uploadBytesPerSecond": rate(network?.uploadBytesPerSecond) as Any,
        ]
    }

    mutating func updateStorage(at date: Date, interval: TimeInterval?, volumes: [StorageUnit], disks: [DiskEntry]) {
        let volumeRows: [[String: Any]] = volumes.enumerated().compactMap { index, volume in
            guard volume.totalBytes > 0 else { return nil }
            let name = volume.name.isEmpty || volume.name == volume.id ? "存储卷 \(index + 1)" : volume.name
            return ["name": name, "totalBytes": volume.totalBytes, "usedBytes": volume.usedBytes]
        }
        let diskRows: [[String: Any]] = disks.enumerated().map { index, disk in
            let health: String
            switch disk.health {
            case .ok: health = "healthy"
            case .warning: health = "warning"
            case .critical: health = "critical"
            case .unknown: health = "unknown"
            }
            return ["name": disk.model.isEmpty ? "磁盘 \(index + 1)" : disk.model,
                    "health": health, "temperatureC": disk.tempC as Any]
        }
        storage = ["sampledAt": milliseconds(date), "refreshIntervalSeconds": interval as Any,
                   "volumes": volumeRows, "disks": diskRows]
    }

    func data() throws -> Data {
        try JSONSerialization.data(withJSONObject: ["version": 1, "resources": resources as Any, "storage": storage as Any])
    }

    private func milliseconds(_ date: Date) -> Int64 { Int64(date.timeIntervalSince1970 * 1000) }
}

final class PanelStatusFile: Sendable {
    private let directory: URL
    private let queue = DispatchQueue(label: "GaugeHarbor.panel-status", qos: .utility)
    private let log = Logger(subsystem: "local.diskhealth.app", category: "PanelExport")

    init(directory: URL = URL.applicationSupportDirectory.appending(path: "GaugeHarbor/Panel")) {
        self.directory = directory
    }

    // The main actor submits complete samples and removal in order. A slower earlier write cannot win.
    @MainActor
    func submit(_ status: PanelStatus?) {
        do {
            let data = try status?.data()
            queue.async { [self] in
                do {
                    try store(data)
                } catch {
                    log.error("面板状态文件更新失败：\(error.localizedDescription, privacy: .private)")
                }
            }
        } catch {
            log.error("面板数据编码失败：\(error.localizedDescription, privacy: .private)")
        }
    }

    private func store(_ data: Data?) throws {
        let destination = directory.appending(path: "status.json")
        guard let data else {
            if unlink(destination.path) != 0 && errno != ENOENT { throw POSIXError(.init(rawValue: errno) ?? .EIO) }
            return
        }
        let fm = FileManager.default
        try fm.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let attrs = try fm.attributesOfItem(atPath: directory.path)
        guard attrs[.type] as? FileAttributeType == .typeDirectory else { throw POSIXError(.ENOTDIR) }
        if attrs[.posixPermissions] as? Int != 0o700 {
            try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: directory.path)
        }
        var template = Array(directory.appending(path: ".status.XXXXXX").path.utf8CString)
        let fd = mkstemp(&template)  // The temporary file starts with owner-only permissions.
        guard fd >= 0 else { throw POSIXError(.init(rawValue: errno) ?? .EIO) }
        let temporary = String(cString: template)
        defer { unlink(temporary) }
        let file = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        try file.write(contentsOf: data)
        try file.close()
        if rename(temporary, destination.path) != 0 { throw POSIXError(.init(rawValue: errno) ?? .EIO) }
    }
}

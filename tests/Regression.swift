import Foundation
import Darwin

@main struct Regression {
    static func fill<T>(_ value: String, _ destination: inout T) {
        withUnsafeMutableBytes(of: &destination) { $0.copyBytes(from: value.utf8CString.map { UInt8(bitPattern: $0) }) }
    }

    static func mount(_ bsd: String, _ path: String, type: String = "apfs") -> statfs {
        var fs: statfs = .init()
        fill("/dev/" + bsd, &fs.f_mntfromname)
        fill(path, &fs.f_mntonname)
        fill(type, &fs.f_fstypename)
        fs.f_bsize = 4096
        fs.f_blocks = 100
        fs.f_bavail = 1
        return fs
    }

    static func main() {
        set_fixture(64, 1)
        let disks = DiskProbe.run()!
        precondition(disks.count == 64 && Set(disks.map(\.bsd)).count == 64)
        precondition(disks.first { $0.bsd == "disk17" }?.health == .critical)
        precondition(DiskHealthSummaryLine.lines(for: disks, isRefreshing: false).first?.title == "disk17 磁盘健康危险")
        precondition(fixture_whole_reads() == 67 && fixture_smart_opens() == 1)
        var legacy = Array(repeating: dh_disk_info_t(), count: Int(DH_MAX_DISKS))
        set_fixture(17, 1)
        precondition(dh_probe_disks(&legacy, DH_MAX_DISKS) == -ENOSPC)
        set_fixture(1, 1)
        precondition(DiskProbe.run()?.map(\.bsd) == ["disk1"])
        set_fixture(64, 0)
        precondition(DiskProbe.run() == nil)
        precondition(DiskHealthSummaryLine.lines(for: disks, isRefreshing: false, complete: false).first?.level == .unknown)

        var raw = dh_disk_info_t()
        raw.ata_lba_written = .init(raw: 32768, present: 1)
        raw.ata_lba_read = raw.ata_lba_written
        fill("INTEL SSDSC2BB480G4", &raw.model)
        for written in [false, true] { precondition(DiskEntry(info: raw).transferText(written: written) == "1.10 TB") }
        raw.model = dh_disk_info_t().model
        fill("Unknown SSD", &raw.model)
        precondition(DiskEntry(info: raw).transferText(written: true).contains("32768（原始计数"))
        raw.ata_lba_written.present = 0
        precondition(DiskEntry(info: raw).transferText(written: true) == "—")

        let volumes = [
            APFSInventory.Volume(id: "disk99991s1", roles: ["System"]),
            .init(id: "disk99991s2", roles: []),
            .init(id: "disk99991s3", roles: ["VM"]),
        ]
        let inventory = APFSInventory(containers: [
            .init(id: "disk99991", capacity: 1000, available: 600, volumes: volumes)
        ])
        let mounts = [mount("disk99991s1s1", "/"), mount("disk99991s2", "/Volumes/VM"),
                      mount("disk99991s3", "/Volumes/Swap Service"), mount("disk99992s1", "/Volumes/Recovery", type: "hfs")]
        let units = VolumeProbe.units(mounts[...], inventory: inventory)
        precondition(units.count == 2)
        let container = units.first { $0.id == "disk99991" }!
        precondition(container.fraction == 0.4 && container.isInternal && container.name.contains("VM"))
        precondition(!container.name.contains("Swap Service"))
        precondition(units.contains { $0.name == "Recovery" && $0.freeBytes == 4096 })
        let unknown = VolumeProbe.units(mounts[...], inventory: nil).first { $0.id == "disk99991" }
        precondition(unknown != nil && unknown?.fraction == nil)
        print("Passed disk discovery, incomplete scans, ATA units, APFS capacity and volume roles")
    }
}

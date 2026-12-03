import Darwin
import Foundation
import SystemConfiguration

struct NetworkRate {
    let downloadBytesPerSecond: Double
    let uploadBytesPerSecond: Double
}

struct NetworkSnapshot {
    struct Counters {
        let index: UInt32
        let lastChange: Int64
        let received: UInt64
        let sent: UInt64
    }

    let time: ContinuousClock.Instant
    let interfaces: [String: Counters]

    func rate(since previous: Self) -> NetworkRate? {
        let interval = previous.time.duration(to: time)
        // ContinuousClock 包含休眠时间。过期的样本不能代表当前网速。
        guard interval > .zero, interval <= .seconds(6), !interfaces.isEmpty,
              interfaces.count == previous.interfaces.count else { return nil }
        var received = 0.0
        var sent = 0.0
        for (name, current) in interfaces {
            guard let old = previous.interfaces[name],
                  current.index == old.index, current.lastChange == old.lastChange,
                  current.received >= old.received, current.sent >= old.sent else { return nil }
            received += Double(current.received - old.received)
            sent += Double(current.sent - old.sent)
        }
        let (whole, fraction) = interval.components
        let seconds = Double(whole) + Double(fraction) / 1e18
        return NetworkRate(downloadBytesPerSecond: received / seconds, uploadBytesPerSecond: sent / seconds)
    }
}

actor NetworkProbe {
    private let store = SCDynamicStoreCreate(nil, "Network monitor" as CFString, nil, nil)
    private let linkPattern = SCDynamicStoreKeyCreateNetworkInterfaceEntity(
        nil, kSCDynamicStoreDomainState, kSCCompAnyRegex, kSCEntNetLink)

    func snapshot() -> NetworkSnapshot? {
        guard !Task.isCancelled,
              let links = SCDynamicStoreCopyMultiple(store, nil, [linkPattern] as CFArray) as? [String: [String: Any]],
              let devices = SCNetworkInterfaceCopyAll() as? [SCNetworkInterface] else { return nil }
        var interfaces: [String: NetworkSnapshot.Counters] = [:]
        for device in devices {
            let type = SCNetworkInterfaceGetInterfaceType(device)
            // macOS 的物理 Wi-Fi / 以太网使用 enN。部分虚拟网卡也报告 Ethernet 类型。
            guard type == kSCNetworkInterfaceTypeIEEE80211 || type == kSCNetworkInterfaceTypeEthernet,
                  let name = SCNetworkInterfaceGetBSDName(device) as String?, name.hasPrefix("en"),
                  UInt32(name.dropFirst(2)) != nil, interfaces[name] == nil else { continue }
            let key = SCDynamicStoreKeyCreateNetworkInterfaceEntity(
                nil, kSCDynamicStoreDomainState, name as CFString, kSCEntNetLink)
            guard links[key as String]?[kSCPropNetLinkActive as String] as? Bool == true else { continue }

            let index = if_nametoindex(name)
            guard index != 0 else { return nil }
            var mib = [CTL_NET, PF_LINK, NETLINK_GENERIC, IFMIB_IFDATA, Int32(bitPattern: index), IFDATA_GENERAL]
            var row = ifmibdata()
            var size = MemoryLayout.size(ofValue: row)
            guard sysctl(&mib, u_int(mib.count), &row, &size, nil, 0) == 0,
                  size == MemoryLayout.size(ofValue: row) else { return nil }
            guard row.ifmd_flags & UInt32(IFF_UP) != 0 else { continue }
            let stats = row.ifmd_data
            let changed = stats.ifi_lastchange
            let lastChange = Int64(changed.tv_sec) * 1_000_000 + Int64(changed.tv_usec)
            interfaces[name] = .init(index: index, lastChange: lastChange,
                                     received: stats.ifi_ibytes, sent: stats.ifi_obytes)
        }
        guard !interfaces.isEmpty else { return nil }
        return NetworkSnapshot(time: .now, interfaces: interfaces)
    }
}

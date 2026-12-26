import SwiftUI

struct SystemUptimeView: View {
    var inline = false
    @Environment(\.colorScheme) private var scheme
    // 将分钟刷新对齐到开机时长的进位，而非系统时钟的整分。
    private static let minuteAnchor: Date = {
        let remainder = (SystemProbe.uptimeSeconds() ?? 0) % 60
        return Date.now.addingTimeInterval(-TimeInterval(remainder))
    }()

    var body: some View {
        TimelineView(.periodic(from: Self.minuteAnchor, by: 60)) { _ in
            HStack(spacing: 4) {
                Label("已开机", systemImage: "clock")
                    .foregroundStyle(MonitorStyle.detail(scheme))
                if !inline { Spacer(minLength: 4) }
                Text(verbatim: SystemProbe.uptimeSeconds().map(Self.durationText) ?? "—")
                    .monospacedDigit()
                    .foregroundStyle(MonitorStyle.ink(scheme))
            }
        }
        .accessibilityElement(children: .combine)
        .help("自这台 Mac 上次启动以来的时长，包含睡眠时间")
    }

    static func durationText(_ seconds: Int) -> String {
        let minutes = seconds / 60
        if minutes == 0 { return "不足 1 分钟" }
        let hours = minutes / 60
        if hours >= 24 { return "\(hours / 24) 天 \(hours % 24) 小时 \(minutes % 60) 分钟" }
        if hours > 0 { return "\(hours) 小时 \(minutes % 60) 分钟" }
        return "\(minutes) 分钟"
    }
}

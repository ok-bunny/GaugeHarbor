import SwiftUI

struct NetworkRateView: View {
    let rate: NetworkRate?
    var compact = false
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        HStack(spacing: compact ? 7 : 12) {
            reading("下载", symbol: "arrow.down.left", bytesPerSecond: rate?.downloadBytesPerSecond)
            Rectangle().fill(MonitorStyle.outline(scheme)).frame(width: 1, height: compact ? 20 : 24)
                .accessibilityHidden(true)
            reading("上传", symbol: "arrow.up.right", bytesPerSecond: rate?.uploadBytesPerSecond)
        }
        .padding(.horizontal, compact ? 7 : 10)
        .padding(.vertical, compact ? 5 : 7)
        .background(RoundedRectangle(cornerRadius: compact ? 7 : 8)
            .fill(MonitorStyle.detail(scheme).opacity(scheme == .dark ? 0.08 : 0.06)))
        .help("下载和上传速率，单位为字节/秒")
    }

    private func reading(_ label: String, symbol: String, bytesPerSecond: Double?) -> some View {
        let value = Self.rateText(bytesPerSecond)
        return HStack(spacing: compact ? 4 : 7) {
            Image(systemName: symbol)
                .font(.system(size: compact ? 10 : 12, weight: .semibold))
                .foregroundStyle(MonitorStyle.accent(scheme))
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 1) {
                Text(verbatim: label).font(.system(size: compact ? 9 : 10, weight: .medium))
                    .foregroundStyle(MonitorStyle.detail(scheme))
                Text(verbatim: value)
                    .font(.system(size: compact ? 11 : 14, weight: .semibold, design: .rounded).monospacedDigit())
                    .lineLimit(1).minimumScaleFactor(0.82)
                    .foregroundStyle(MonitorStyle.ink(scheme))
            }
        }
        .frame(minWidth: 0, maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: label))
        .accessibilityValue(Text(verbatim: value == "—" ? "暂无读数" : value))
    }

    static func rateText(_ bytesPerSecond: Double?) -> String {
        guard let bytesPerSecond, bytesPerSecond.isFinite, bytesPerSecond >= 0 else { return "—" }
        if bytesPerSecond == 0 { return "0 B/s" }
        if bytesPerSecond < 1 { return "<1 B/s" }

        let units = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s", "PB/s", "EB/s"]
        var value = bytesPerSecond
        var unit = 0
        // 一位小数四舍五入到 1000 时即换到下一单位。
        while value >= 999.95, unit < units.count - 1 {
            value /= 1_000
            unit += 1
        }
        let number = value.formatted(.number.grouping(.never).precision(.fractionLength(0...1)))
        return "\(number) \(units[unit])"
    }
}

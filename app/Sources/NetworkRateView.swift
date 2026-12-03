import SwiftUI

struct NetworkRateView: View {
    let rate: NetworkRate?
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        HStack(spacing: 4) {
            reading("↓ 下载", bytesPerSecond: rate?.downloadBytesPerSecond)
            Spacer(minLength: 4)
            reading("↑ 上传", bytesPerSecond: rate?.uploadBytesPerSecond)
        }
        .lineLimit(1)
        .help("下载和上传速率，单位为字节/秒")
    }

    private func reading(_ label: String, bytesPerSecond: Double?) -> some View {
        let value = Self.rateText(bytesPerSecond)
        return HStack(spacing: 3) {
            Text(verbatim: label)
                .foregroundStyle(scheme == .dark ? ResourceMeterColors.darkDetail : ResourceMeterColors.lightDetail)
            Text(verbatim: value).monospacedDigit()
                .foregroundStyle(scheme == .dark ? ResourceMeterColors.darkPrimary : Color.primary)
        }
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

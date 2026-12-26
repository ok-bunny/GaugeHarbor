import SwiftUI

extension MemoryUsage {
    var capacityText: String {
        let used = usedBytes == 0 ? "0 B" : ByteCountFormatter.string(fromByteCount: usedBytes, countStyle: .memory)
        let total = ByteCountFormatter.string(fromByteCount: totalBytes, countStyle: .memory)
        return "\(used) / \(total)"
    }

    var swapPercentText: String {
        fraction > 0 && fraction < 0.001
            ? "<0.1%" : fraction.formatted(.percent.precision(.fractionLength(0...1)))
    }
}

enum ResourceKind: String {
    case cpu = "CPU", memory = "内存", swap = "Swap"

    var symbol: String {
        switch self {
        case .cpu: "cpu"
        case .memory: "memorychip"
        case .swap: "arrow.left.arrow.right"
        }
    }

    func tint(in scheme: ColorScheme) -> Color {
        switch self {
        case .cpu: return MonitorStyle.accent(scheme)
        case .memory:
            return scheme == .dark ? Color(red: 0.85, green: 0.80, blue: 0.97) : Color(red: 0.39, green: 0.33, blue: 0.58)
        case .swap:
            return scheme == .dark ? Color(red: 0.74, green: 0.86, blue: 0.91) : Color(red: 0.27, green: 0.41, blue: 0.48)
        }
    }
}

struct ResourceReading: Identifiable {
    let kind: ResourceKind
    let fraction: Double?
    let detail: String?
    var precisionValue: String?
    var id: ResourceKind { kind }
    var value: String { precisionValue ?? fraction?.formatted(.percent.precision(.fractionLength(0))) ?? "—" }

    @MainActor static func readings(from monitor: ResourceMonitor) -> [Self] {
        let swap = monitor.swap.flatMap { $0.totalBytes > 0 ? $0 : nil }
        return [
            Self(kind: .cpu, fraction: monitor.cpuUsage, detail: "\(ProcessInfo.processInfo.activeProcessorCount) 核心"),
            Self(kind: .memory, fraction: monitor.memory?.fraction, detail: monitor.memory?.capacityText),
            Self(kind: .swap, fraction: swap?.fraction,
                 detail: swap?.capacityText ?? (monitor.swap == nil ? nil : "尚未分配"),
                 precisionValue: swap?.swapPercentText)
        ]
    }
}

struct ResourceSampleHeader: View {
    @ObservedObject var monitor: ResourceMonitor
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        HStack(spacing: 5) {
            SectionHeading(title: "系统资源", symbol: "waveform.path.ecg")
            Spacer(minLength: 3)
            Text(sampleStatus).monospacedDigit()
                .fontWeight(.regular)
                .foregroundStyle(MonitorStyle.detail(scheme))
        }
    }

    private var sampleStatus: String {
        if monitor.isRefreshing { return "采样中…" }
        guard let date = monitor.lastRefresh else { return "暂无采样" }
        let time = date.formatted(date: .omitted, time: .standard)
        return monitor.autoRefresh ? "采样 \(time)" : "已暂停 · \(time)"
    }
}

struct ResourceUsageView: View {
    @ObservedObject var monitor: ResourceMonitor
    @Environment(\.colorScheme) private var scheme
    var compact = false

    var body: some View {
        let readings = ResourceReading.readings(from: monitor)
        if compact {
            VStack(alignment: .leading, spacing: 7) {
                ForEach(readings) { reading in
                    VStack(spacing: 4) {
                        HStack(spacing: 5) {
                            Text(verbatim: reading.kind.rawValue).fontWeight(.semibold)
                            if let detail = reading.detail {
                                Text(verbatim: detail).monospacedDigit().foregroundStyle(MonitorStyle.detail(scheme))
                            }
                            Spacer(minLength: 2)
                            Text(verbatim: reading.value).fontWeight(.bold).monospacedDigit()
                        }
                        UsageTrack(fraction: reading.fraction, tint: reading.kind.tint(in: scheme))
                    }
                    .accessibilityElement(children: .combine)
                }
                NetworkRateView(rate: monitor.networkRate, compact: true)
            }
            .font(.system(size: 10))
        } else {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 7) {
                    ResourceSampleHeader(monitor: monitor)
                    RefreshButton(label: "刷新系统资源", busy: monitor.isRefreshing, action: monitor.refresh)
                }
                HStack(alignment: .top, spacing: 8) {
                    ForEach(readings) { reading in
                        ResourceTile(reading: reading)
                    }
                }
                NetworkRateView(rate: monitor.networkRate)
                Divider()
                HStack(spacing: 8) {
                    SystemUptimeView(inline: true)
                    Spacer(minLength: 2)
                    Toggle("每 2 秒刷新", isOn: Binding(get: { monitor.autoRefresh }, set: monitor.setAutoRefresh))
                        .toggleStyle(.switch).controlSize(.mini)
                        .help("每 2 秒自动采样 CPU、内存、Swap 和网速")
                }
                .font(.caption)
            }
            .font(.subheadline)
            .padding(12)
            .background(RoundedRectangle(cornerRadius: 13).fill(MonitorStyle.surface(scheme)))
            .overlay(RoundedRectangle(cornerRadius: 13).strokeBorder(MonitorStyle.outline(scheme)))
        }
    }
}

private struct ResourceTile: View {
    let reading: ResourceReading
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        let tint = reading.kind.tint(in: scheme)
        VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 5) {
                Image(systemName: reading.kind.symbol).foregroundStyle(tint).accessibilityHidden(true)
                Text(verbatim: reading.kind.rawValue)
            }
            .font(.system(size: 11, weight: .semibold))
            Text(verbatim: reading.value)
                .font(.system(size: 24, weight: .semibold, design: .rounded).monospacedDigit())
                .lineLimit(1).minimumScaleFactor(0.76)
            UsageTrack(fraction: reading.fraction, tint: tint)
            Text(verbatim: reading.detail ?? "—")
                .font(.system(size: 10).monospacedDigit())
                .foregroundStyle(MonitorStyle.detail(scheme)).lineLimit(1).minimumScaleFactor(0.78)
        }
        .frame(minWidth: 0, maxWidth: .infinity, alignment: .leading)
        .padding(8)
        .background(RoundedRectangle(cornerRadius: 8).fill(tint.opacity(scheme == .dark ? 0.085 : 0.065)))
        .accessibilityElement(children: .combine)
        .help(reading.kind == .swap ? "Swap 已用容量 / 系统已分配容量" : reading.kind.rawValue)
    }
}

struct RefreshButton: View {
    let label: String
    let busy: Bool
    let action: () -> Void
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        Button(action: action) {
            ZStack {
                if busy {
                    ProgressView().controlSize(.mini)
                } else {
                    Image(systemName: "arrow.clockwise").font(.system(size: 11, weight: .semibold))
                }
            }
            .frame(width: 23, height: 21)
            .background(RoundedRectangle(cornerRadius: 5).fill(MonitorStyle.detail(scheme).opacity(0.10)))
        }
        .buttonStyle(.plain).disabled(busy)
        .help(label).accessibilityLabel(Text(verbatim: label))
    }
}

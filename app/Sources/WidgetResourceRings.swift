import SwiftUI

struct WidgetResourceRings: View {
    @ObservedObject var monitor: ResourceMonitor
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        VStack(spacing: 9) {
            HStack(alignment: .top, spacing: 4) {
                ForEach(ResourceReading.readings(from: monitor)) { reading in
                    ring(reading)
                }
            }
            NetworkRateView(rate: monitor.networkRate, compact: true)
        }
    }

    private func ring(_ reading: ResourceReading) -> some View {
        VStack(spacing: 3) {
            ZStack {
                Circle().strokeBorder(MonitorStyle.track(scheme), lineWidth: 4)
                if let fraction = reading.fraction {
                    Circle().inset(by: 2)
                        .trim(from: 0, to: min(max(fraction, 0), 1))
                        .stroke(reading.kind.tint(in: scheme), style: StrokeStyle(lineWidth: 4, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                        .animation(reduceMotion ? nil : .easeOut(duration: 0.22), value: fraction)
                }
                Text(verbatim: reading.value)
                    .font(.system(size: 12, weight: .semibold, design: .rounded).monospacedDigit())
                    .lineLimit(1).minimumScaleFactor(0.78).padding(.horizontal, 4)
            }
            .frame(width: 50, height: 50)
            Text(verbatim: reading.kind.rawValue).font(.system(size: 10, weight: .semibold))
            if let detail = reading.detail {
                ViewThatFits(in: .horizontal) {
                    Text(verbatim: detail).fixedSize()
                    Text(verbatim: detail.replacingOccurrences(of: " / ", with: " /\n"))
                        .fixedSize(horizontal: false, vertical: true)
                }
                .font(.system(size: 9).monospacedDigit())
                .foregroundStyle(MonitorStyle.detail(scheme))
                .multilineTextAlignment(.center)
                .padding(.horizontal, 3)
            }
        }
        .foregroundStyle(MonitorStyle.ink(scheme))
        .padding(.vertical, 5)
        .frame(minWidth: 0, maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .background(RoundedRectangle(cornerRadius: 8)
            .fill(reading.kind.tint(in: scheme).opacity(scheme == .dark ? 0.085 : 0.06)))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: reading.kind.rawValue))
        .accessibilityValue(Text(verbatim: [reading.value, reading.detail].compactMap { $0 }.joined(separator: "，")))
    }
}

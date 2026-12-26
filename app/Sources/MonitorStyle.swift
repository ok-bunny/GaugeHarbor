import SwiftUI

enum MonitorStyle {
    static func ink(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(white: 0.97) : Color(red: 0.10, green: 0.13, blue: 0.15)
    }

    static func detail(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(red: 0.82, green: 0.84, blue: 0.85) : Color(red: 0.25, green: 0.29, blue: 0.31)
    }

    static func accent(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(red: 0.65, green: 0.92, blue: 0.85) : Color(red: 0.03, green: 0.39, blue: 0.35)
    }

    static func surface(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(red: 0.30, green: 0.34, blue: 0.36).opacity(0.22) : Color.white.opacity(0.38)
    }

    static func outline(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? .white.opacity(0.15) : .black.opacity(0.11)
    }

    static func track(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(white: 0.43) : Color(red: 0.80, green: 0.84, blue: 0.84)
    }
}

extension HealthLevel {
    func tint(in scheme: ColorScheme) -> Color {
        switch self {
        case .ok: return MonitorStyle.accent(scheme)
        case .unknown: return MonitorStyle.detail(scheme)
        case .warning: return scheme == .dark ? .orange : Color(red: 0.59, green: 0.31, blue: 0.04)
        case .critical: return scheme == .dark ? Color(red: 1, green: 0.53, blue: 0.49) : Color(red: 0.72, green: 0.16, blue: 0.17)
        }
    }

    var symbol: String {
        switch self {
        case .ok: "checkmark.circle.fill"
        case .unknown: "questionmark.circle"
        case .warning: "exclamationmark.triangle.fill"
        case .critical: "exclamationmark.octagon.fill"
        }
    }
}

struct UsageTrack: View {
    let fraction: Double?
    let tint: Color
    var height: CGFloat = 4
    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        GeometryReader { bounds in
            ZStack(alignment: .leading) {
                Capsule().fill(MonitorStyle.track(scheme))
                if let fraction {
                    Capsule().fill(tint)
                        .frame(width: bounds.size.width * min(max(0, fraction), 1))
                        .animation(reduceMotion ? nil : .easeOut(duration: 0.2), value: fraction)
                }
            }
        }
        .frame(height: height)
        .accessibilityHidden(true)
    }
}

struct SectionHeading: View {
    let title: String
    let symbol: String

    var body: some View {
        HStack(spacing: 5) {
            Image(systemName: symbol).accessibilityHidden(true)
            Text(verbatim: title)
        }
        .fontWeight(.semibold)
        .accessibilityAddTraits(.isHeader)
    }
}

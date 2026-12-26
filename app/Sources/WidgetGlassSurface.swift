import AppKit
import SwiftUI

/// 卡片的材质跟随窗口边界，前景内容独立测量并保持清晰。
final class MonitorGlassSurface: NSView {
    enum Placement { case menu, widget }

    init(frame: NSRect, placement: Placement, content: NSView? = nil) {
        super.init(frame: frame)
        let radius: CGFloat = 16
        let surface: NSView
        if #available(macOS 26.4, *) {
            let glass = NSGlassEffectView(frame: bounds)
            glass.style = .regular
            glass.cornerRadius = radius
            surface = glass
        } else {
            let frost = NSVisualEffectView(frame: bounds)
            frost.material = .popover
            frost.blendingMode = .behindWindow
            frost.state = .active
            let side = 2 * radius + 1
            let mask = NSImage(size: NSSize(width: side, height: side), flipped: false) { rect in
                NSColor.white.setFill()
                NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius).fill()
                return true
            }
            mask.capInsets = NSEdgeInsets(top: radius, left: radius, bottom: radius, right: radius)
            mask.resizingMode = .stretch
            frost.maskImage = mask
            surface = frost
        }
        surface.autoresizingMask = [.width, .height]
        addSubview(surface)

        // 非激活的面板也要保持数字清晰。玻璃只负责背景，文字独立合成。
        let wash = NSBox(frame: bounds)
        wash.boxType = .custom
        wash.titlePosition = .noTitle
        wash.borderWidth = 0
        wash.cornerRadius = radius
        wash.fillColor = NSColor(name: nil) { appearance in
            let dark = appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
            guard dark else { return .white.withAlphaComponent(0.18) }
            // 小组件对应主面板的资源卡片；两种衬色都允许玻璃透出背景。
            switch placement {
            case .menu: return NSColor(srgbRed: 0.101, green: 0.120, blue: 0.145, alpha: 0.72)
            case .widget: return NSColor(srgbRed: 0.163, green: 0.193, blue: 0.214, alpha: 0.70)
            }
        }
        wash.autoresizingMask = [.width, .height]
        addSubview(wash)
        if let content {
            content.frame = bounds
            content.autoresizingMask = [.width, .height]
            addSubview(content)
        }
    }

    required init?(coder: NSCoder) { nil }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        // 透明窗口允许 WindowServer 采样后面的内容，前景文字保持独立。
        window?.isOpaque = false
        window?.backgroundColor = .clear
    }
}

struct MenuGlassBackground: NSViewRepresentable {
    func makeNSView(context: Context) -> MonitorGlassSurface {
        MonitorGlassSurface(frame: .zero, placement: .menu)
    }
    func updateNSView(_ nsView: MonitorGlassSurface, context: Context) {}
}

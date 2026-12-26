import SwiftUI
import AppKit
import Combine

// MARK: - 桌面小组件：无边框卡片（原生顺滑拖动、普通窗口层级、所有空间可见）

/// 背景点击交给系统拖动窗口，标题里的原生按钮自行接收点击。
final class DraggableHostingView<Content: View>: NSHostingView<Content> {
    override func mouseDown(with event: NSEvent) {
        window?.performDrag(with: event)
    }
}

private struct WidgetButton: View {
    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let symbol: String
    let label: String
    var highlighted = false
    var angle: Double = 0
    let action: () -> Void

    var body: some View {
        let color = highlighted ? MonitorStyle.accent(scheme) : MonitorStyle.detail(scheme)
        Image(systemName: symbol)
            .font(.system(size: 11, weight: .semibold))
            .foregroundStyle(color)
            .rotationEffect(.degrees(angle))
            .animation(reduceMotion ? nil : .easeInOut(duration: 0.26), value: angle)
            .accessibilityHidden(true)
            .frame(width: 22, height: 22)
            .overlay { WidgetButtonTarget(label: label, action: action) }
    }
}

// 固定点击区域；动的是 SwiftUI 图标，AppKit 按钮的约束不会跟着旋转。
private struct WidgetButtonTarget: NSViewRepresentable {
    let label: String
    let action: () -> Void

    final class Coordinator: NSObject {
        var action: () -> Void
        init(_ action: @escaping () -> Void) { self.action = action }
        @objc func performAction() { action() }
    }

    func makeCoordinator() -> Coordinator { Coordinator(action) }

    func makeNSView(context: Context) -> NSButton {
        let button = NSButton(title: "", target: context.coordinator, action: #selector(Coordinator.performAction))
        button.isBordered = false
        button.isTransparent = true
        return button
    }

    func updateNSView(_ button: NSButton, context: Context) {
        context.coordinator.action = action
        button.toolTip = label
        button.setAccessibilityLabel(label)
    }
}

@MainActor
final class DesktopWidgetController: NSObject {
    static let shared = DesktopWidgetController()
    private var panel: NSPanel?
    private var hosted = false
    private var naturalSize: CGSize?
    private var resizeScheduled = false
    private let backdrop = WidgetBackdrop()
    private var backdropObservation: AnyCancellable?
    private var wallpaperTimer: Timer?

    func setVisible(_ on: Bool, store: DiskStore) {
        if on {
            if panel == nil { buildPanel() }
            guard let p = panel else { return }
            if !hosted {
                let host = DraggableHostingView(rootView: WidgetView { [weak self] size in
                    self?.requestPanelSize(size)
                }.environmentObject(store))
                host.sizingOptions = []
                host.safeAreaRegions = []
                p.contentView = MonitorGlassSurface(frame: p.contentView?.bounds ?? .zero, placement: .widget, content: host)
                hosted = true
            }
            setAlwaysOnTop(store.widgetAlwaysOnTop)
            p.orderFrontRegardless()
            backdrop.update(for: p)
            if wallpaperTimer == nil {
                wallpaperTimer = Timer.scheduledTimer(timeInterval: 30, target: self, selector: #selector(refreshBackdrop(_:)),
                                                      userInfo: nil, repeats: true)
                wallpaperTimer?.tolerance = 5
            }
        } else {
            panel?.orderOut(nil)
            wallpaperTimer?.invalidate()
            wallpaperTimer = nil
        }
    }

    @objc private func refreshBackdrop(_ sender: Any) {
        if let panel, panel.isVisible { backdrop.update(for: panel) }
    }

    private func requestPanelSize(_ size: CGSize) {
        naturalSize = size
        guard !resizeScheduled else { return }
        resizeScheduled = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.resizeScheduled = false
            guard let size = self.naturalSize, let panel = self.panel else { return }
            let old = panel.frame
            let ideal = panel.frameRect(forContentRect: NSRect(origin: .zero, size: size)).size
            var frame = NSRect(x: old.minX, y: old.maxY - ideal.height, width: ideal.width, height: ideal.height)
            if let bounds = (panel.screen ?? NSScreen.main)?.visibleFrame {
                frame.size.height = min(ideal.height, bounds.height)
                frame.origin.y = max(bounds.minY, min(old.maxY, bounds.maxY) - frame.height)
                frame.origin.x = max(bounds.minX, min(old.minX, bounds.maxX - frame.width))
            }
            if old != frame { panel.setFrame(frame, display: false) }
        }
    }

    @objc private func screenChanged(_ notification: Notification) {
        if let naturalSize { requestPanelSize(naturalSize) }
        refreshBackdrop(notification)
    }

    func setAlwaysOnTop(_ on: Bool) {
        guard let panel else { return }
        panel.collectionBehavior = on ? [.canJoinAllSpaces, .stationary, .fullScreenAuxiliary, .canJoinAllApplications]
                                      : [.canJoinAllSpaces, .stationary]
        panel.level = on ? .statusBar : .normal
        if on && panel.isVisible { panel.orderFrontRegardless() }
    }

    private func buildPanel() {
        // 隐藏标题栏，窗口尺寸跟随卡片的实际布局。
        let p = NSPanel(contentRect: NSRect(x: 200, y: 400, width: 254, height: 300),
                        styleMask: [.titled, .fullSizeContentView, .nonactivatingPanel],
                        backing: .buffered, defer: false)
        p.title = "GaugeHarbor"
        p.titleVisibility = .hidden
        p.titlebarAppearsTransparent = true
        p.isMovableByWindowBackground = true   // 双保险：AppKit 原生背景拖动
        p.isFloatingPanel = false
        p.hidesOnDeactivate = false
        p.isReleasedWhenClosed = false
        p.isOpaque = false
        p.backgroundColor = .clear
        p.hasShadow = true
        p.standardWindowButton(.closeButton)?.isHidden = true
        p.standardWindowButton(.miniaturizeButton)?.isHidden = true
        p.standardWindowButton(.zoomButton)?.isHidden = true
        p.setFrameAutosaveName("DiskHealthWidgetFrame")
        panel = p
        backdropObservation = backdrop.$prefersDark.removeDuplicates().sink { [weak p] darkWallpaper in
            p?.appearance = darkWallpaper ? NSAppearance(named: .darkAqua) : nil
        }
        let center = NotificationCenter.default
        center.addObserver(self, selector: #selector(refreshBackdrop(_:)), name: NSWindow.didMoveNotification, object: p)
        center.addObserver(self, selector: #selector(screenChanged(_:)), name: NSWindow.didChangeScreenNotification, object: p)
        center.addObserver(self, selector: #selector(screenChanged(_:)), name: NSApplication.didChangeScreenParametersNotification, object: nil)
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(refreshBackdrop(_:)),
                                                          name: NSWorkspace.activeSpaceDidChangeNotification, object: nil)
    }
}

// MARK: - 小组件内容

private struct WidgetContentHeight: PreferenceKey {
    static let defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) { value += nextValue() }
}

private struct HeightMeasurement: View {
    var body: some View {
        GeometryReader { proxy in
            Color.clear.preference(key: WidgetContentHeight.self, value: proxy.size.height)
        }
        .allowsHitTesting(false)
    }
}

struct WidgetView: View {
    @EnvironmentObject var store: DiskStore
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.colorScheme) private var scheme
    @AppStorage("dh_widgetCollapsed") private var collapsed = false
    private let padding: CGFloat = 12
    private let spacing: CGFloat = 8
    var onSizeChange: (CGSize) -> Void = { _ in }

    private var toggleAnimation: Animation? { reduceMotion ? nil : .easeInOut(duration: 0.30) }

    var body: some View {
        VStack(alignment: .leading, spacing: spacing) {
            header.fixedSize(horizontal: false, vertical: true)
                .background(HeightMeasurement())
            ScrollView(.vertical) {
                readings
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .fixedSize(horizontal: false, vertical: true)
                    .background(HeightMeasurement())
            }
            .scrollBounceBehavior(.basedOnSize)
        }
        .padding(padding)
        .foregroundStyle(MonitorStyle.ink(scheme))
        .help("拖动移动")
        .onPreferenceChange(WidgetContentHeight.self) { height in
            guard height > 0 else { return }
            onSizeChange(CGSize(width: 230, height: ceil(height + spacing + 2 * padding)))
        }
    }

    private var header: some View {
        HStack(spacing: 5) {
            DiskHealthHeader(disks: store.disks, isRefreshing: store.isRefreshing, complete: store.diskScanComplete, compact: true)
            HStack(spacing: 0) {
                WidgetButton(symbol: store.widgetAlwaysOnTop ? "pin.fill" : "pin",
                             label: store.widgetAlwaysOnTop ? "取消小组件置顶" : "将小组件置顶",
                             highlighted: store.widgetAlwaysOnTop, angle: store.widgetAlwaysOnTop ? 0 : -20) {
                    store.setWidgetAlwaysOnTop(!store.widgetAlwaysOnTop)
                }
                Rectangle().fill(MonitorStyle.outline(scheme)).frame(width: 1, height: 10)
                    .accessibilityHidden(true)
                WidgetButton(symbol: "chevron.up",
                             label: collapsed ? "展开小组件" : "收拢小组件", angle: collapsed ? 180 : 0) {
                    collapsed.toggle()
                }
            }
            .background(Capsule().fill(MonitorStyle.detail(scheme).opacity(0.09)))
            .overlay(Capsule().strokeBorder(MonitorStyle.outline(scheme)).allowsHitTesting(false))
        }
    }

    private var readings: some View {
        VStack(alignment: .leading, spacing: spacing) {
            Divider()
            ResourceSampleHeader(monitor: store.resources)
                .font(.system(size: 10))
            WidgetModesLayout(compactness: collapsed ? 1 : 0) {
                VStack(alignment: .leading, spacing: 7) {
                    ResourceUsageView(monitor: store.resources, compact: true)
                    diskDetails
                }
                .opacity(collapsed ? 0 : 1)
                .accessibilityHidden(collapsed)
                .allowsHitTesting(!collapsed)
                WidgetResourceRings(monitor: store.resources)
                    .opacity(collapsed ? 1 : 0)
                    .accessibilityHidden(!collapsed)
                    .allowsHitTesting(collapsed)
            }
            .clipped()
            .animation(toggleAnimation, value: collapsed)
            Divider()
            SystemUptimeView().font(.system(size: 10))
        }
    }

    @ViewBuilder
    private var diskDetails: some View {
        Divider()
        HStack(spacing: 4) {
            SectionHeading(title: "物理磁盘", symbol: "externaldrive")
            Spacer()
            if store.isRefreshing {
                Text("刷新中…")
            } else if let time = store.lastRefresh {
                Text("更新 " + time.formatted(date: .omitted, time: .shortened)).monospacedDigit()
            }
        }
        .font(.system(size: 10))
        .foregroundStyle(MonitorStyle.detail(scheme))

        VStack(alignment: .leading, spacing: 5) {
            ForEach(store.disks) { disk in
                HStack(spacing: 5) {
                    Image(systemName: disk.health.symbol).font(.system(size: 9))
                        .foregroundStyle(disk.health.tint(in: scheme)).accessibilityHidden(true)
                    Text(disk.displayName.isEmpty ? "未命名磁盘" : disk.displayName)
                        .lineLimit(1).truncationMode(.middle)
                    Spacer(minLength: 3)
                    if let temp = disk.tempC {
                        Text("\(temp)°C")
                            .font(.system(size: 11, weight: .semibold, design: .rounded).monospacedDigit())
                            .foregroundStyle(temp >= 70 ? Color.red : (temp >= 60 ? .orange : MonitorStyle.ink(scheme)))
                    }
                }
                .font(.system(size: 10))
                .help([disk.bsd, disk.displayName, disk.health.label].filter { !$0.isEmpty }.joined(separator: " · "))
                .accessibilityElement(children: .combine)
                .accessibilityValue(Text(verbatim: disk.health.label))
            }
        }

        if !store.volumes.isEmpty {
            Divider()
            SectionHeading(title: "存储卷", symbol: "square.stack.3d.up")
                .font(.system(size: 10)).foregroundStyle(MonitorStyle.detail(scheme))
            ForEach(store.volumes) { unit in
                let status = unit.fraction.map { $0 >= 0.95 ? HealthLevel.critical : ($0 >= 0.8 ? .warning : .ok) } ?? .unknown
                VStack(alignment: .leading, spacing: 3) {
                    HStack(spacing: 4) {
                        Text(unit.name).fontWeight(.medium).lineLimit(1).truncationMode(.middle)
                        if unit.isInternal {
                            Text("内置").font(.system(size: 9)).foregroundStyle(MonitorStyle.detail(scheme))
                        }
                        Spacer(minLength: 2)
                        Text(unit.fraction?.formatted(.percent.precision(.fractionLength(0)).rounded(rule: .down)) ?? "—")
                            .fontWeight(.semibold).monospacedDigit()
                            .foregroundStyle(status == .ok ? MonitorStyle.ink(scheme) : status.tint(in: scheme))
                    }
                    .font(.system(size: 10))
                    UsageTrack(fraction: unit.fraction, tint: status.tint(in: scheme))
                    Text(verbatim: unit.fraction == nil ? "用量暂不可用" : "\(unit.usedText) / \(unit.totalText)")
                        .font(.system(size: 9).monospacedDigit()).foregroundStyle(MonitorStyle.detail(scheme))
                }
                .accessibilityElement(children: .combine)
            }
        }
    }
}

/// 两种布局都以实际内容测量。窗口高度和内容淡化使用同一个可反向的动画。
private struct WidgetModesLayout: Layout {
    var compactness: CGFloat
    var animatableData: CGFloat {
        get { compactness }
        set { compactness = newValue }
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let natural = ProposedViewSize(width: proposal.width, height: nil)
        let expanded = subviews[0].sizeThatFits(natural)
        let compact = subviews[1].sizeThatFits(natural)
        return CGSize(width: max(expanded.width, compact.width),
                      height: expanded.height + (compact.height - expanded.height) * compactness)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let natural = ProposedViewSize(width: bounds.width, height: nil)
        for subview in subviews {
            subview.place(at: bounds.origin, anchor: .topLeading, proposal: natural)
        }
    }
}

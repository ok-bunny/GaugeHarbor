import SwiftUI
import AppKit
import Combine

// MARK: - 数据中心：探测磁盘（自动刷新默认关闭，可手动刷新）

@MainActor
final class DiskStore: ObservableObject {
    let resources = ResourceMonitor()
    @Published private(set) var diskScanComplete = true
    @Published var disks: [DiskEntry] = []
    @Published var volumes: [StorageUnit] = []
    @Published var lastRefresh: Date?
    @Published var isRefreshing = false
    @Published var expanded = Set<String>()   // 展开详情的磁盘 id（避开 @State 宏）

    // 设置（UserDefaults 持久化，手动 setter 写入，避免 init 触发副作用）
    @Published private(set) var autoRefresh: Bool
    @Published private(set) var refreshInterval: TimeInterval
    @Published private(set) var widgetVisible: Bool
    @Published private(set) var widgetAlwaysOnTop: Bool
    @Published private(set) var panelExportEnabled: Bool

    private var timer: Timer?
    private let d = UserDefaults.standard
    private let panelFile = PanelStatusFile()
    private var panelStatus = PanelStatus()
    private var resourceObservation: AnyCancellable?

    var overall: HealthLevel {
        let highest = disks.map(\.health).max() ?? .unknown
        return diskScanComplete ? highest : max(highest, .unknown)
    }

    static let refreshOptions: [(seconds: TimeInterval, label: String)] = [
        (10, "10 秒"), (30, "30 秒"), (60, "1 分钟"), (300, "5 分钟"), (3600, "1 小时"),
    ]

    private static func validInterval(_ interval: TimeInterval?) -> TimeInterval {
        guard let interval, refreshOptions.contains(where: { $0.seconds == interval }) else { return 60 }
        return interval
    }

    init() {
        autoRefresh = (d.object(forKey: "dh_autoRefresh") as? Bool) ?? false
        refreshInterval = Self.validInterval(d.object(forKey: "dh_interval") as? Double)
        widgetVisible = d.bool(forKey: "dh_widgetVisible")
        widgetAlwaysOnTop = d.bool(forKey: "dh_widgetAlwaysOnTop")
        panelExportEnabled = d.bool(forKey: "gh_panelExportEnabled")
        panelFile.submit(panelExportEnabled ? panelStatus : nil)
        resourceObservation = resources.$lastRefresh.sink { [weak self] date in
            guard let self, self.panelExportEnabled, let date else { return }
            self.updatePanelResources(at: date)
            self.panelFile.submit(self.panelStatus)
        }
        refresh()
        // 启动时恢复桌面小组件（等 AppKit 就绪）
        let restore = widgetVisible
        Task { @MainActor [weak self] in
            guard let self else { return }
            DesktopWidgetController.shared.setVisible(restore, store: self)
        }
    }

    func setAutoRefresh(_ on: Bool) {
        autoRefresh = on
        d.set(on, forKey: "dh_autoRefresh")
        scheduleNext()
        exportPanelStorage()
    }

    func setRefreshInterval(_ t: TimeInterval) {
        refreshInterval = Self.validInterval(t)
        d.set(refreshInterval, forKey: "dh_interval")
        if autoRefresh { scheduleNext() }
        exportPanelStorage()
    }

    func setPanelExportEnabled(_ enabled: Bool) {
        guard panelExportEnabled != enabled else { return }
        panelExportEnabled = enabled
        d.set(enabled, forKey: "gh_panelExportEnabled")
        panelStatus = PanelStatus()
        if enabled {
            if let date = resources.lastRefresh { updatePanelResources(at: date) }
            if let lastRefresh { updatePanelStorage(at: lastRefresh) }
        }
        panelFile.submit(enabled ? panelStatus : nil)
    }

    private func updatePanelResources(at date: Date) {
        panelStatus.updateResources(at: date, cpu: resources.cpuUsage, memory: resources.memory,
                                    network: resources.networkRate)
    }

    private func updatePanelStorage(at date: Date) {
        panelStatus.updateStorage(at: date, interval: autoRefresh ? refreshInterval : nil,
                                  volumes: volumes, disks: disks)
    }

    private func exportPanelStorage() {
        guard panelExportEnabled, let lastRefresh else { return }
        updatePanelStorage(at: lastRefresh)
        panelFile.submit(panelStatus)
    }

    func setWidgetVisible(_ on: Bool) {
        widgetVisible = on
        d.set(on, forKey: "dh_widgetVisible")
        DesktopWidgetController.shared.setVisible(on, store: self)
    }

    func setWidgetAlwaysOnTop(_ on: Bool) {
        widgetAlwaysOnTop = on
        d.set(on, forKey: "dh_widgetAlwaysOnTop")
        DesktopWidgetController.shared.setAlwaysOnTop(on)
    }

    func refresh() {
        guard !isRefreshing else { return }
        isRefreshing = true
        timer?.invalidate()
        Task.detached(priority: .utility) { [weak self] in
            let result = DiskProbe.run()
            let vols = VolumeProbe.run()
            await MainActor.run { [weak self] in
                guard let self else { return }
                self.diskScanComplete = result != nil
                if let result {
                    self.disks = result
                    self.volumes = vols
                    self.lastRefresh = Date()
                    self.exportPanelStorage()
                }
                self.isRefreshing = false
                self.scheduleNext()
            }
        }
    }

    private func scheduleNext() {
        timer?.invalidate()
        timer = nil
        guard autoRefresh, !isRefreshing else { return }
        timer = Timer.scheduledTimer(withTimeInterval: refreshInterval, repeats: false) { [weak self] _ in
            // 该定时器注册在主线程的 RunLoop，直接处理可避免已取消的刷新再次入队。
            MainActor.assumeIsolated { self?.refresh() }
        }
    }
}

// MARK: - 菜单栏应用入口

@main
struct GaugeHarborApp: App {
    @StateObject private var store = DiskStore()

    var body: some Scene {
        MenuBarExtra {
            ContentView()
                .environmentObject(store)
        } label: {
            HStack(spacing: 2) {
                Image(nsImage: Self.menuBarMark)
                if store.overall >= .warning {
                    Image(systemName: "exclamationmark.circle.fill")
                        .foregroundStyle(store.overall == .critical ? Color.red : Color.orange)
                }
            }
            .accessibilityLabel("GaugeHarbor · 磁盘健康\(store.overall.label)")
        }
        .menuBarExtraStyle(.window)
    }

    // 菜单栏使用相同的弧线和指针，模板图随菜单栏明暗变化。
    private static let menuBarMark: NSImage = {
        let image = NSImage(size: NSSize(width: 18, height: 16), flipped: false) { _ in
            NSColor.black.setStroke()
            let arc = NSBezierPath()
            arc.appendArc(withCenter: NSPoint(x: 9, y: 5.9), radius: 7,
                          startAngle: 192, endAngle: -12, clockwise: true)
            arc.lineWidth = 2.1
            arc.lineCapStyle = .round
            arc.stroke()
            let needle = NSBezierPath()
            needle.move(to: NSPoint(x: 8.7, y: 5.0))
            needle.line(to: NSPoint(x: 11.7, y: 9.2))
            needle.lineWidth = 2.0
            needle.lineCapStyle = .round
            needle.stroke()
            return true
        }
        image.isTemplate = true
        return image
    }()
}

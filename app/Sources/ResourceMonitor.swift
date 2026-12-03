import Foundation
import Combine

@MainActor
final class ResourceMonitor: ObservableObject {
    @Published private(set) var cpuUsage: Double?
    @Published private(set) var memory: MemoryUsage?
    @Published private(set) var swap: MemoryUsage?
    @Published private(set) var networkRate: NetworkRate?
    @Published private(set) var lastRefresh: Date?
    @Published private(set) var isRefreshing = false
    @Published private(set) var autoRefresh: Bool

    private let defaults: UserDefaults
    private let networkProbe = NetworkProbe()
    private let autoRefreshKey = "dh_resourceAutoRefresh"
    private var samplingTask: Task<Void, Never>?

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        autoRefresh = defaults.bool(forKey: autoRefreshKey)
        refresh()
    }

    deinit { samplingTask?.cancel() }

    func setAutoRefresh(_ on: Bool) {
        guard on != autoRefresh else { return }
        autoRefresh = on
        defaults.set(on, forKey: autoRefreshKey)
        if on {
            refresh()
        } else {
            samplingTask?.cancel()
            isRefreshing = false
        }
    }

    func refresh() {
        samplingTask?.cancel()
        isRefreshing = true
        samplingTask = Task { [weak self, networkProbe] in
            guard !Task.isCancelled else { return }
            var previous = SystemProbe.cpuTicks()
            var previousNetwork = await networkProbe.snapshot()
            // 单次刷新也需要两个采样点，以免显示从开机起的平均占用率。
            var interval = Duration.milliseconds(500)
            var firstSampleRetries = 3
            while true {
                do { try await Task.sleep(for: interval) } catch { return }
                guard !Task.isCancelled else { return }
                let current = SystemProbe.cpuTicks()
                let usage = previous.flatMap { current?.usage(since: $0) }
                let network = await networkProbe.snapshot()
                guard let self, !Task.isCancelled else { return }
                let rate = previousNetwork.flatMap { network?.rate(since: $0) }
                // CPU 计数可能暂时不变，新接入的网卡也需要第二个采样点。
                if firstSampleRetries > 0 && (usage == nil || (network != nil && rate == nil)) {
                    firstSampleRetries -= 1
                    previous = previous ?? current
                    if rate == nil { previousNetwork = network }
                    continue
                }
                self.cpuUsage = usage
                self.memory = SystemProbe.memory()
                self.swap = SystemProbe.swap()
                self.networkRate = rate
                self.lastRefresh = Date()
                self.isRefreshing = false
                guard self.autoRefresh else { return }
                firstSampleRetries = 0
                previous = current
                previousNetwork = network
                interval = .seconds(2)
            }
        }
    }
}

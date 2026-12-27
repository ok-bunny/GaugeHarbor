import SwiftUI
import AppKit

struct ContentView: View {
    @EnvironmentObject private var store: DiskStore
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        if #available(macOS 15, *) {
            panel.containerBackground(.clear, for: .window)
        } else {
            panel
        }
    }

    private var panel: some View {
        VStack(alignment: .leading, spacing: 0) {
            masthead
                .padding(.horizontal, 14).padding(.vertical, 12)
            ResourceUsageView(monitor: store.resources)
                .padding(.horizontal, 12)
            diskToolbar
                .padding(.horizontal, 15).padding(.top, 14).padding(.bottom, 7)
            ScrollView {
                VStack(spacing: 8) {
                    if store.disks.isEmpty {
                        VStack(spacing: 7) {
                            Image(systemName: "externaldrive.badge.questionmark").font(.title2)
                            Text(store.isRefreshing ? "正在检测磁盘…" : "未发现物理磁盘").font(.callout)
                        }
                        .foregroundStyle(MonitorStyle.detail(scheme))
                        .frame(maxWidth: .infinity).padding(.vertical, 26)
                    } else {
                        ForEach(store.disks) { DiskCard(entry: $0) }
                    }
                }
                .padding(.horizontal, 12).padding(.bottom, 12)
            }
        }
        .foregroundStyle(MonitorStyle.ink(scheme))
        .frame(width: 400, height: min(590, (NSScreen.main?.visibleFrame.height ?? 680) - 36))
        .background(MenuGlassBackground().allowsHitTesting(false).accessibilityHidden(true))
    }

    private var masthead: some View {
        HStack(alignment: .top, spacing: 9) {
            Image(nsImage: NSImage(named: "AppIcon") ?? NSApp.applicationIconImage)
                .resizable().interpolation(.high).frame(width: 32, height: 32)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 3) {
                Text("GaugeHarbor").font(.system(size: 17, weight: .semibold, design: .rounded))
                DiskHealthHeader(disks: store.disks, isRefreshing: store.isRefreshing, complete: store.diskScanComplete)
            }
            Spacer(minLength: 2)
            HStack(alignment: .center, spacing: 9) {
                widgetToggle
                Menu {
                    Toggle("面板数据导出", isOn: Binding(get: { store.panelExportEnabled },
                                                       set: store.setPanelExportEnabled))
                        .help("将最新读数写入本机 GaugeHarbor/Panel/status.json，关闭时删除文件")
                    Divider()
                    Button("退出 GaugeHarbor") { NSApp.terminate(nil) }
                } label: {
                    Image(systemName: "ellipsis.circle").font(.system(size: 16))
                        .frame(width: 24, height: 23)
                }
                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                .help("更多选项").accessibilityLabel("更多选项")
            }
        }
    }

    private var widgetToggle: some View {
        let visible = store.widgetVisible
        let tint = scheme == .dark ? Color(red: 0.67, green: 0.83, blue: 0.98)
                                   : Color(red: 0.12, green: 0.34, blue: 0.54)
        return Toggle(isOn: Binding(get: { store.widgetVisible }, set: store.setWidgetVisible)) {
            Label("小组件", systemImage: "rectangle.on.rectangle")
                .symbolVariant(visible ? .fill : .none)
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(visible ? tint : MonitorStyle.detail(scheme))
                .padding(.horizontal, 9)
                .frame(height: 23)
                .background(visible ? tint.opacity(0.13) : MonitorStyle.detail(scheme).opacity(0.06),
                            in: RoundedRectangle(cornerRadius: 8, style: .continuous))
                .contentShape(Rectangle())
        }
        .toggleStyle(.button)
        .buttonStyle(.plain)
        .fixedSize()
        .animation(.easeInOut(duration: 0.16), value: visible)
        .help(visible ? "隐藏桌面小组件" : "显示桌面小组件")
    }

    private var diskToolbar: some View {
        HStack(spacing: 6) {
            SectionHeading(title: "物理磁盘", symbol: "externaldrive")
                .font(.subheadline)
            if let date = store.lastRefresh {
                Text(date.formatted(date: .omitted, time: .shortened)).font(.caption2.monospacedDigit())
                    .foregroundStyle(MonitorStyle.detail(scheme))
                    .help("上次磁盘更新时间").accessibilityLabel("上次磁盘更新").accessibilityValue(Text(date, style: .time))
            }
            Spacer(minLength: 2)
            Toggle("自动", isOn: Binding(get: { store.autoRefresh }, set: store.setAutoRefresh))
                .toggleStyle(.switch).controlSize(.mini).font(.caption)
                .help("磁盘自动刷新").accessibilityLabel("磁盘自动刷新")
            Picker("磁盘刷新间隔", selection: Binding(get: { store.refreshInterval }, set: store.setRefreshInterval)) {
                ForEach(DiskStore.refreshOptions, id: \.seconds) { option in
                    Text(verbatim: option.label).tag(option.seconds)
                }
            }
            .labelsHidden().pickerStyle(.menu).controlSize(.small).fixedSize()
            .disabled(!store.autoRefresh)
            RefreshButton(label: "刷新磁盘", busy: store.isRefreshing, action: store.refresh)
        }
    }
}

struct DiskHealthHeader: View {
    let disks: [DiskEntry]
    let isRefreshing: Bool
    var complete = true
    var compact = false
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            ForEach(DiskHealthSummaryLine.lines(for: disks, isRefreshing: isRefreshing, complete: complete)) { line in
                HStack(alignment: .firstTextBaseline, spacing: 4) {
                    Image(systemName: line.level.symbol)
                        .foregroundStyle(line.level.tint(in: scheme)).accessibilityHidden(true)
                    Text(verbatim: line.title)
                        .lineLimit(compact ? 2 : nil)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .help(line.details).accessibilityElement(children: .combine)
                .accessibilityHint(Text(verbatim: line.details))
            }
        }
        .font(.system(size: compact ? 11 : 10, weight: compact ? .semibold : .medium))
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

struct DiskCard: View {
    let entry: DiskEntry
    @EnvironmentObject private var store: DiskStore
    @Environment(\.colorScheme) private var scheme

    private var expanded: Binding<Bool> {
        Binding(
            get: { store.expanded.contains(entry.id) },
            set: { on in
                if on { store.expanded.insert(entry.id) } else { store.expanded.remove(entry.id) }
            }
        )
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            HStack(spacing: 8) {
                Image(systemName: entry.info.is_internal == 1 ? "internaldrive" : "externaldrive")
                    .font(.system(size: 16, weight: .medium))
                    .foregroundStyle(statusColor).frame(width: 30, height: 30)
                    .background(RoundedRectangle(cornerRadius: 8).fill(statusColor.opacity(0.11)))
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 3) {
                    Text(entry.displayName.isEmpty ? "未命名磁盘" : entry.displayName)
                        .font(.system(size: 13, weight: .semibold)).lineLimit(1).truncationMode(.middle)
                        .help(entry.displayName)
                    Text(verbatim: [entry.bsd, entry.info.is_internal == 1 ? "内置" : "外接", entry.transport,
                                    entry.sizeText == "—" ? "" : entry.sizeText].filter { !$0.isEmpty }.joined(separator: " · "))
                        .font(.caption2).foregroundStyle(MonitorStyle.detail(scheme))
                        .lineLimit(1).truncationMode(.middle)
                }
                Spacer(minLength: 3)
                if let temp = entry.tempC {
                    Text("\(temp)°C")
                        .font(.system(size: 15, weight: .medium, design: .rounded).monospacedDigit())
                        .foregroundStyle(temp >= 70 ? Color.red : (temp >= 60 ? .orange : MonitorStyle.ink(scheme)))
                }
                Text(entry.health.label).font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(statusColor).padding(.horizontal, 6).padding(.vertical, 3)
                    .background(Capsule().fill(statusColor.opacity(scheme == .dark ? 0.16 : 0.09)))
            }

            if entry.hasNVMeDetail {
                VStack(spacing: 4) {
                    meter(label: "已用寿命", value: Double(entry.info.percentage_used),
                          display: "\(entry.info.percentage_used)%", tint: entry.info.percentage_used >= 80 ? .orange : MonitorStyle.accent(scheme))
                    meter(label: "可用备件", value: Double(entry.info.spare),
                          display: "\(entry.info.spare)% / 阈值 \(entry.info.spare_threshold)%",
                          tint: entry.info.spare < entry.info.spare_threshold ? .orange : MonitorStyle.accent(scheme))
                }
            }

            ForEach(entry.healthReasons, id: \.self) { reason in
                Label(reason, systemImage: entry.health.symbol)
                    .font(.caption)
                    .foregroundStyle(entry.health >= .warning ? statusColor : MonitorStyle.detail(scheme))
            }
            if entry.smartDetailUnavailable {
                Label("未取得可用的 SMART 数据", systemImage: "info.circle")
                    .font(.caption).foregroundStyle(MonitorStyle.detail(scheme))
            }

            DisclosureGroup(isExpanded: expanded) {
                detail
            } label: {
                Text("详细数据").font(.caption.weight(.medium))
            }
            .tint(MonitorStyle.detail(scheme))
        }
        .padding(11)
        .background(RoundedRectangle(cornerRadius: 11).fill(MonitorStyle.surface(scheme)))
        .overlay(RoundedRectangle(cornerRadius: 11).strokeBorder(
            entry.health >= .warning ? statusColor.opacity(0.65) : MonitorStyle.outline(scheme)))
    }

    private var statusColor: Color { entry.health.tint(in: scheme) }

    private func meter(label: String, value: Double, display: String, tint: Color) -> some View {
        HStack(spacing: 8) {
            Text(label).frame(width: 44, alignment: .leading)
            UsageTrack(fraction: value / 100, tint: tint, height: 3)
            Text(verbatim: display).monospacedDigit().frame(width: 100, alignment: .trailing)
        }
        .font(.caption2).foregroundStyle(MonitorStyle.detail(scheme))
        .accessibilityElement(children: .combine)
    }

    @ViewBuilder
    private var detail: some View {
        VStack(alignment: .leading, spacing: 5) {
            row("序列号", entry.serial.isEmpty ? "—" : entry.serial)
            row("固件", entry.firmware.isEmpty ? "—" : entry.firmware)
            if !entry.hasNVMeDetail { row("SMART 状态", smartStatusText) }
            if entry.hasAnyDetail {
                row("累计读取", entry.transferText(written: false))
                row("累计写入", entry.transferText(written: true))
                row("通电时间", entry.powerOnText)
                row("通电次数", entry.powerCycles.map { "\($0) 次" } ?? "—")
                row("异常断电", entry.unsafeShutdowns.map { "\($0) 次" } ?? "—")
            }
            if entry.hasNVMeDetail {
                row("控制器繁忙", entry.busyText)
                row("介质错误", entry.info.media_errors == 0 ? "0（正常）" : "\(entry.info.media_errors)")
                row("错误日志条目", "\(entry.info.error_log_entries)")
                row("主机读/写命令", "\(entry.info.host_read_cmds) / \(entry.info.host_write_cmds)")
                row("临界警告位", entry.info.critical_warning == 0 ? "0x00（正常）" : "0x\(String(entry.info.critical_warning, radix: 16))")
            } else if entry.hasATADetail {
                row("重映射扇区", sectorCount(entry.info.ata_realloc_sectors))
                row("待映射扇区", sectorCount(entry.info.ata_pending_sectors))
                row("离线坏扇区", sectorCount(entry.info.ata_offline_unc))
                row("UDMA CRC 错误", entry.info.ata_crc_errors.value.map(String.init) ?? "—")
            } else {
                Text("未取得可识别的 SMART 明细")
                    .font(.caption2).foregroundStyle(.tertiary)
            }
        }
        .padding(.top, 4)
    }

    private func sectorCount(_ attribute: dh_ata_value_t) -> String {
        guard let value = attribute.value else { return "—" }
        return value == 0 ? "0（正常）" : String(value)
    }

    private var smartStatusText: String {
        switch entry.info.smart_status {
        case Int32(DH_SMART_VERIFIED): return "Verified（正常）"
        case Int32(DH_SMART_FAILING): return "Failing（故障）"
        default: return "不可读"
        }
    }

    private func row(_ k: String, _ v: String) -> some View {
        HStack {
            Text(k).font(.caption).foregroundStyle(MonitorStyle.detail(scheme))
            Spacer()
            Text(v).font(.caption.monospacedDigit()).multilineTextAlignment(.trailing)
        }
    }
}

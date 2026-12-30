# GaugeHarbor

[简体中文](README.zh-CN.md) · [Project website](https://ok-bunny.github.io/GaugeHarbor/en/) · [Releases](https://github.com/ok-bunny/GaugeHarbor/releases)

GaugeHarbor (仪表港), formerly DiskHealth, is a read-only system monitor for **macOS and Windows 11**. Open the Mac menu bar or Windows system tray panel to check drive health, CPU, memory, swap, uptime and live network speeds. Both versions include a desktop widget and a Simplified Chinese interface.

## Current releases

**[Windows 11 · 1.1.7](https://github.com/ok-bunny/GaugeHarbor/releases/tag/v1.1.7)** fixes an issue where the widget stayed at its compact height after a refresh. It also protects settings when files are locked, retries dashboard cleanup, and improves NVMe health checks and USB drive labels. **[macOS · 1.1.6](https://github.com/ok-bunny/GaugeHarbor/releases/tag/v1.1.6)** is unchanged.

## Install

### Windows 11

Quit the previous version, download the [1.1.7 portable ZIP](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.7/GaugeHarbor-1.1.7-Windows11.zip), extract it and run `GaugeHarbor.exe`. Your settings carry over. Click the gauge in the system tray to reopen the panel. The ZIP includes buildable source and was tested in a Parallels Windows 11 ARM64 virtual machine.

[Windows source ZIP](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.7/GaugeHarbor-1.1.7-Windows11-source.zip) · [Windows checksums](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.7/SHA256SUMS-Windows11.txt) · [Windows guide (简体中文)](windows/README.md)

### macOS 14 or later on Apple silicon

1. Download [GaugeHarbor 1.1.6 for macOS arm64](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.6/GaugeHarbor-1.1.6-macOS-arm64.zip). [Release notes](https://github.com/ok-bunny/GaugeHarbor/releases/tag/v1.1.6) · [SHA-256 checksums](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.6/SHA256SUMS.txt)
2. Quit the previous version if it is running. Unzip the archive, move `GaugeHarbor.app` to Applications and open it. Your existing refresh and widget settings carry over.
3. Click the GaugeHarbor icon in the menu bar. Click **小组件** to show or hide the desktop widget.

The release is ad-hoc signed and has not been notarized by Apple. macOS may ask for approval on first launch. If you trust the release and want to proceed, follow Apple's instructions for the **Open Anyway** option in **System Settings → Privacy & Security**. The app runs as a regular user and needs no third-party tools or drivers. [Apple's guide to opening downloaded apps](https://support.apple.com/en-us/102445)

## What you can monitor

| View | What it shows |
| --- | --- |
| Drive health | SMART status and available readings from NVMe and ATA/SATA drives. Expand a drive to see its model, serial number, firmware and supported counters, such as wear, spare capacity, temperature, power-on hours or sector errors. |
| System resources | System-wide CPU utilization, physical memory in use, and swap usage. On Windows, Swap shows current usage and allocated size across paging files. |
| Network traffic | Download and upload rates in bytes per second, summed across active physical Wi-Fi and Ethernet interfaces. These are changes in the system’s byte counters between samples. |
| Desktop panel | An expanded view of drives and storage usage, or a compact view with CPU, memory and swap rings. Both views show download and upload rates and time since startup, including sleep. Use the arrow to switch views and the pin to keep the panel above other windows. Its position, view and pin settings persist. |

GaugeHarbor takes an initial reading when it starts. Both automatic refresh switches default to off. **磁盘自动刷新** controls SMART and storage readings at intervals of 10 seconds, 30 seconds, 1 minute, 5 minutes or 1 hour. The separate resource switch samples CPU, memory, swap and network rates every 2 seconds. You can also refresh either group once.

SMART coverage depends on the drive, enclosure, driver and permissions. Virtual machines often lack access to the host’s SMART data. A missing reading is shown as a dash, and insufficient evidence for a health rating is shown as **未知** (unknown). macOS reports capacity by APFS container or HFS+ volume. Windows reports local fixed and removable volumes. When GaugeHarbor cannot determine the unit for an ATA transfer counter, it shows the raw value.

## Local data and appearance

Dashboard export is off by default. Open **…** in the panel and select **面板数据导出** to enable it. When enabled, GaugeHarbor saves the latest CPU, memory and network readings, volume names and usage, drive models, temperatures and health ratings locally. Resources and drives update on their own refresh schedules, with separate timestamps. The file excludes drive serial numbers. Turning off export removes the file. On Windows, GaugeHarbor retries if another app has the file open.

- macOS writes to `~/Library/Application Support/GaugeHarbor/Panel/status.json`
- Windows writes to `%LOCALAPPDATA%\GaugeHarbor\Panel\status.json`

On macOS, the app reads SMART and device information through IOKit, CPU and memory counters through Mach, and swap through `vm.swapusage`. Windows uses system APIs and WMI. Network readings use local interface byte counters and do not inspect packet contents. Monitoring and health checks run locally. The app does not send drive identifiers, readings or wallpaper to a server. Refresh settings and widget preferences are saved locally.

The panel can sample the brightness of a thumbnail of the local static wallpaper behind it. If the wallpaper is dynamic or unavailable, the panel follows the system appearance. It uses native Liquid Glass on macOS 26.4 or later and a frosted AppKit material on earlier supported systems. The expand/collapse transition respects Reduce Motion.

## Build from source

### Windows 11

Run `windows\build.cmd` from the repository root to build `dist\windows\GaugeHarbor.exe`. Run `windows\build.cmd test` to build and test. Use the [v1.1.7 source tree](https://github.com/ok-bunny/GaugeHarbor/tree/v1.1.7) or the Windows source ZIP above. Both include the shared artwork at `app/Resources/GaugeHarbor.png`.

### macOS

Use Apple’s Xcode or Command Line Tools with Swift, Clang and the **macOS 26 SDK or newer**. The SDK must include AppKit's `NSGlassEffectView` declaration. The resulting arm64 app targets macOS 14 or later.

```sh
git clone https://github.com/ok-bunny/GaugeHarbor.git
cd GaugeHarbor/app
./build.sh
open build/GaugeHarbor.app
```

The script compiles the Swift app and its C bridge, creates an ad-hoc signature and verifies the bundle. The [probe sources](probe/) are optional standalone diagnostics for NVMe and ATA SMART, with an experimental SAT pass-through probe. The app build uses the [IOKit bridge](app/Sources/smart_bridge.c) directly.

Run `zsh tests/run.sh` from the repository root for the simulated disk, storage and SMART regression tests.

## License

Copyright © 2026 GaugeHarbor contributors. Licensed under the GNU General Public License, version 3 only (`GPL-3.0-only`). [License text](LICENSE)

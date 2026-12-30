# GaugeHarbor · 仪表港

[English](README.md) · [项目官网](https://ok-bunny.github.io/GaugeHarbor/) · [发行版本](https://github.com/ok-bunny/GaugeHarbor/releases)

GaugeHarbor（仪表港，原名 DiskHealth）是一款适用于 **macOS 和 Windows 11** 的只读系统监控工具。点按 Mac 菜单栏或 Windows 系统托盘的仪表图标，可查看磁盘健康、CPU、内存、交换空间、开机时长和实时网速，也能打开常驻桌面的小组件。两个版本均使用简体中文界面。

## 当前版本

**[Windows 11 版 1.1.7](https://github.com/ok-bunny/GaugeHarbor/releases/tag/v1.1.7)** 修复了刷新后小组件无法完全展开的问题。配置被占用时会保留原设置并自动重试。新版还改进了面板导出文件的清理、NVMe 健康判断和 USB 硬盘识别。**[macOS 版保持 1.1.6](https://github.com/ok-bunny/GaugeHarbor/releases/tag/v1.1.6)**。

## 下载安装

### Windows 11

退出旧版，下载 [1.1.7 便携版 ZIP](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.7/GaugeHarbor-1.1.7-Windows11.zip)，解压后双击 `GaugeHarbor.exe`。原有设置会保留。点击任务栏通知区域的仪表图标即可重新打开面板。便携包内含可构建的源码，已在 Parallels Windows 11 ARM64 虚拟机上测试。

[Windows 独立源码包](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.7/GaugeHarbor-1.1.7-Windows11-source.zip) · [Windows 校验值](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.7/SHA256SUMS-Windows11.txt) · [使用与构建说明](windows/README.md)

### macOS 14 及以上（Apple 芯片）

1. 下载 [GaugeHarbor 1.1.6 macOS arm64 压缩包](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.6/GaugeHarbor-1.1.6-macOS-arm64.zip)。[发行说明](https://github.com/ok-bunny/GaugeHarbor/releases/tag/v1.1.6) · [SHA-256 校验值](https://github.com/ok-bunny/GaugeHarbor/releases/download/v1.1.6/SHA256SUMS.txt)
2. 如果旧版正在运行，先退出。解压后，将 `GaugeHarbor.app` 移到「应用程序」文件夹并打开。已有的刷新和小组件设置会自动沿用。
3. 点按菜单栏的 GaugeHarbor 图标。点按「小组件」即可显示或隐藏桌面小组件。

发行包使用临时签名（ad-hoc），未经 Apple 公证。首次打开时，macOS 可能要求确认。如果你信任下载来源并决定继续，可按 Apple 的说明，在「系统设置 → 隐私与安全性」中选择「仍要打开」。日常监控无需 root 权限，也无需安装第三方工具或驱动。[Apple 关于打开下载应用的说明](https://support.apple.com/zh-cn/102445)

## 监控内容

| 视图 | 可查看的内容 |
| --- | --- |
| 磁盘健康 | 读取 NVMe 和 ATA/SATA 磁盘开放的 SMART 数据。展开「详细数据」可查看型号、序列号、固件，以及设备支持的寿命、可用备件、温度、通电时间或扇区错误等指标。 |
| 系统资源 | 显示整机 CPU 占用率、物理内存使用量和 Swap 用量。Windows 版的 Swap 统计实际分页文件的用量与分配总量。 |
| 网络流量 | 按两次采样之间的字节计数差，汇总活动物理 Wi-Fi 与以太网接口的下载、上传速率，单位为字节/秒。 |
| 桌面小组件 | 展开时显示各盘状态及存储用量，收拢时用三个圆环显示 CPU、内存和交换空间。两种视图都显示下载和上传速率，以及包含睡眠时间的开机时长。点箭头切换视图，点图钉可让小组件置顶。位置、收拢状态和置顶设置都会保存。 |

应用启动时先读取一次数据，两个自动刷新开关默认关闭。「磁盘自动刷新」负责 SMART 和存储用量，间隔可选 10 秒、30 秒、1 分钟、5 分钟或 1 小时。系统资源有独立开关，开启后每 2 秒刷新 CPU、内存、交换空间和网络速率。两组数据也可以分别手动刷新。

能读到哪些 SMART 指标取决于磁盘、硬盘盒、驱动及访问权限。虚拟机通常无法读取宿主机硬盘的 SMART 明细。缺失的读数显示为「—」，无法判断健康等级时显示「未知」。macOS 按 APFS 容器或 HFS+ 卷统计用量，Windows 按固定盘和可移动盘的本地卷统计用量。ATA 读写计数的单位无法确认时，会显示原始计数。

## 本地数据与外观

「面板数据导出」默认关闭，可在主面板右上角的「…」菜单中开启。开启后，应用将最新的 CPU、内存、网速、卷名与用量、磁盘型号、温度和健康状态写入本机。资源和磁盘各自刷新时更新相应读数及时间戳。文件只保留最新快照，不含磁盘序列号。关闭导出时会删除文件。Windows 版遇到文件占用时会自动重试。

- macOS 存放在 `~/Library/Application Support/GaugeHarbor/Panel/status.json`
- Windows 存放在 `%LOCALAPPDATA%\GaugeHarbor\Panel\status.json`

macOS 版通过 IOKit 读取磁盘标识和 SMART，通过 Mach 读取 CPU、内存计数，通过 `vm.swapusage` 读取交换空间。Windows 版使用 Windows 系统接口和 WMI。网速仅读取本机接口的字节计数。采样和健康判断都在本机完成，磁盘标识、读数和壁纸均不会上传。刷新设置和小组件偏好保存在本机。

小组件可以从本机静态壁纸生成缩略图，取小组件所在区域的亮度来调整明暗。使用动态壁纸或无法读取壁纸时，会跟随系统外观。macOS 26.4 及以上使用原生 Liquid Glass，较早的受支持版本使用 AppKit 毛玻璃材质。开启系统的「减少动态效果」后，收拢和展开会直接切换。

## 从源码构建

### Windows 11

在仓库根目录运行 `windows\build.cmd`，生成 `dist\windows\GaugeHarbor.exe`。运行 `windows\build.cmd test` 可构建并测试。构建需要 `app/Resources/GaugeHarbor.png`，请使用 [v1.1.7 源码](https://github.com/ok-bunny/GaugeHarbor/tree/v1.1.7) 或上方的 Windows 独立源码包。

### macOS

使用带 Swift、Clang 和 **macOS 26 或更新版本 SDK** 的 Xcode 或 Apple Command Line Tools。SDK 需要包含 AppKit 的 `NSGlassEffectView` 声明。生成的 arm64 应用可在 macOS 14 及以上系统运行。

```sh
git clone https://github.com/ok-bunny/GaugeHarbor.git
cd GaugeHarbor/app
./build.sh
open build/GaugeHarbor.app
```

构建脚本会编译 Swift 应用及 C 桥接层，并对应用包进行临时签名和校验。[probe 目录](probe/) 提供可独立编译的 NVMe 和 ATA SMART 诊断源码，以及实验性的 SAT 透传探针。构建应用时直接使用 [IOKit 桥接层](app/Sources/smart_bridge.c)。

在仓库根目录运行 `zsh tests/run.sh`，可用模拟设备验证磁盘探测、存储容量与 SMART 判定。

## 许可证

版权所有 © 2026 GaugeHarbor contributors。项目采用 GNU 通用公共许可证，仅限第 3 版（`GPL-3.0-only`）。[许可证全文](LICENSE)

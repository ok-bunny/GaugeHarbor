# GaugeHarbor · Windows 11

解压后双击 `GaugeHarbor.exe`。应用使用 Windows 自带的 .NET Framework 和 WPF，以当前用户身份运行。启动时会打开一次主面板。单击任务栏通知区域的仪表图标可再次打开，如果图标被折叠，可在「显示隐藏的图标」里找到。再次双击 EXE 也能唤出正在运行的实例。

## 使用

- 点击「小组件」显示或隐藏桌面面板。可拖动定位，点图钉切换置顶，点箭头在展开列表和三圆环之间切换。外观跟随 Windows 深浅色及桌面背景，支持系统提供的亚克力效果和减少动态效果设置。
- 系统资源启动时先采样一次。「每 2 秒刷新」控制 CPU、内存、Swap 和实时网速。Swap 显示 Windows 分页文件的当前使用量与分配总量。网络速率按活动以太网和 Wi-Fi 接口的收发字节差计算，单位为字节/秒。
- 物理磁盘和存储卷有独立的手动刷新和自动刷新设置。可选 10 秒、30 秒、1 分钟、5 分钟或 1 小时。两组自动刷新默认关闭。
- 点「详细数据」查看设备支持的 SMART 读数。可读取的信息取决于设备、驱动和当前用户权限。信息不足时显示「未知」或「—」。在 Parallels 中，读数来自 Windows 虚拟机。虚拟磁盘通常无法提供 Mac 实体盘的 SMART 明细。
- 通过「…」菜单或右键点击托盘图标可切换「面板数据导出」或退出应用。关闭主面板后，程序仍在通知区域运行。

## 本地数据

设置保存在 `%LOCALAPPDATA%\GaugeHarbor\settings.json`。面板导出默认关闭，启用后将最新的第 1 版 JSON 快照写入 `%LOCALAPPDATA%\GaugeHarbor\Panel\status.json`。快照包含 CPU、内存、上下行速率、卷名和容量、磁盘型号、温度及健康状态，资源与存储各自标出采样时间。文件不含序列号。关闭导出会删除快照。

## 从源码构建

在 Windows 11 的命令提示符中进入包含 `windows` 和 `app` 的源码根目录，然后运行下列命令。随附便携包的源码根目录为 `Source`。

```bat
windows\build.cmd
```

脚本使用系统的 C# 编译器、WPF 和 .NET Framework 4.8 系列类库，复用 `app\Resources\GaugeHarbor.png` 生成图标。产物为 `dist\windows\GaugeHarbor.exe`，采用 AnyCPU 构建。已在 Parallels Windows 11 ARM64 上验证。

运行 `windows\build.cmd test` 可构建并验证系统采样、SMART 解析、两组刷新开关、小组件状态和本地导出。界面测试会短暂打开独立的测试窗口。

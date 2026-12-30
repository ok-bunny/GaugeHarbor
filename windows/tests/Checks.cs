using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GaugeHarbor
{
    internal static class Checks
    {
        private static void Check(bool valid, string context)
        {
            if (!valid) throw new InvalidOperationException(context);
        }

        private static void Wait(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        private static void Capture(Window window, string folder, string name)
        {
            if (string.IsNullOrEmpty(folder)) return;
            var root = (FrameworkElement)window.Content;
            root.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * 2),
                (int)Math.Ceiling(root.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(folder, name + ".png"))) encoder.Save(stream);
        }

        private static void Click(Window w, string name)
        {
            var button = w.Part<Button>(name);
            Check(button.IsEnabled, name + " disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void ToggleDetails(Window panel)
        {
            var card = (Border)panel.Part<StackPanel>("DiskList").Children[0];
            var content = (StackPanel)card.Child;
            var button = content.Children.OfType<Button>().Single();
            var details = (StackPanel)content.Children[content.Children.Count - 1];
            Check(details.Visibility == Visibility.Collapsed, "Details start closed");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(details.Visibility == Visibility.Visible && details.Children.Count >= 3, "Details open");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(details.Visibility == Visibility.Collapsed, "Details close");
        }

        private static void Choose(Dashboard view, string buttonName, string label)
        {
            Click(view.Panel, buttonName);
            Wait(100);
            var menu = view.ActiveMenu;
            Check(menu != null && menu.IsOpen, buttonName + " popup");
            var command = menu.Items.OfType<MenuItem>().Single(m => (string)m.Header == label);
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
        }

        private static void Switch(Window window, string name)
        {
            var item = window.Part<CheckBox>(name);
            item.IsChecked = item.IsChecked != true;
            item.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }

        private static long SampleTime(LocalFiles files, string group)
        {
            if (!File.Exists(files.PanelFile)) return 0;
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(files.PanelFile));
            var data = root[group] as Dictionary<string, object>;
            return data == null ? 0 : Convert.ToInt64(data["sampledAt"]);
        }

        private static void Until(Func<bool> test, string label)
        {
            for (int i = 0; i < 160 && !test(); i++) Wait(100);
            Check(test(), label);
        }

        private static void LiveTest()
        {
            string folder = Path.Combine(Path.GetTempPath(), "GaugeHarbor-live-" + Guid.NewGuid().ToString("N"));
            var files = new LocalFiles(folder);
            try
            {
                using (var app = new MonitorApp(files))
                {
                    app.Start();
                    var view = app.UI;
                    var panel = view.Panel;
                    Until(() => panel.Part<Button>("Scan").IsEnabled && panel.Part<Button>("Sample").IsEnabled,
                          "First measurements");
                    Check(!File.Exists(files.PanelFile), "Unexpected export");
                    if (!panel.IsVisible) app.Open();
                    Switch(panel, "AutoStorage");
                    Choose(view, "Interval", "10 秒");
                    Switch(panel, "AutoResources");
                    Choose(view, "More", "面板数据导出");
                    Until(() => SampleTime(files, "storage") > 0 && SampleTime(files, "resources") > 0,
                          "Export on");
                    long first = SampleTime(files, "resources");
                    long storageTime = SampleTime(files, "storage");
                    Until(() => SampleTime(files, "resources") > first + 1500, "Two-second resource timer");
                    Switch(panel, "AutoResources");
                    Wait(100);
                    long stopped = SampleTime(files, "resources");
                    Until(() => SampleTime(files, "storage") > storageTime, "Independent storage timer");
                    Check(stopped == SampleTime(files, "resources"), "Cancelled sample changed data");
                    Switch(panel, "AutoStorage");
                    Click(panel, "Sample");
                    Until(() => SampleTime(files, "resources") > stopped, "Manual sample");
                    Click(panel, "Scan");
                    Until(() => panel.Part<Button>("Scan").IsEnabled, "Manual disk scan");
                    var saved = files.Load();
                    Check(!saved.AutoStorage && !saved.AutoResources && saved.Interval == 10 && saved.Export, "Saved settings");
                    Choose(view, "More", "面板数据导出");
                    Check(!File.Exists(files.PanelFile), "Export file not removed");
                    panel.Hide();
                    view.ShowMenu(null, false);
                    Wait(100);
                    Check(view.ActiveMenu != null && view.ActiveMenu.IsOpen, "Tray context menu");
                    view.ActiveMenu.IsOpen = false;
                    app.Open();
                    Wait(120);
                    Click(panel, "WidgetButton");
                    Click(view.Widget, "Pin");
                    Click(view.Widget, "Collapse");
                    Wait(350);
                    Console.WriteLine("PASS live UI, tray, both timers, manual refresh and export on/off");
                }
                var final = files.Load();
                Check(final.WidgetVisible && final.Collapsed && final.Pinned, "Exit must preserve widget state");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        private static void CountersTest()
        {
            var before = new Counters { Timestamp = 100, HaveCpu = true };
            var after = new Counters { Timestamp = 100 + 2 * System.Diagnostics.Stopwatch.Frequency,
                HaveCpu = true, Kernel = 80, Idle = 75, User = 20 };
            before.Links[1] = new Counters.Traffic { Received = 40, Sent = 50 };
            after.Links[1] = new Counters.Traffic { Received = 2040, Sent = 350 };
            var r = after.Since(before);
            Check(r.Cpu == 25 && r.Download == 1000 && r.Upload == 150, "CPU and network rates");
            after.Links[1] = new Counters.Traffic { Received = 20, Sent = 1000 };
            Check(!after.Since(before).Download.HasValue, "Counter reset");
            Check(Format.Rate(999.96) == "1 KB/s" && Format.Rate(null) == "—", "Formatting");
            var c = SystemProbe.Capture();
            Thread.Sleep(550);
            var live = SystemProbe.Read(c, SystemProbe.Capture());
            Check(live.Cpu >= 0 && live.Cpu <= 100 && live.Total > 0 && live.Used <= live.Total, "Windows counters");
            var inventory = StorageProbe.Read();
            Console.WriteLine("Windows: CPU and RAM OK, swap={0}, rates={1}, disks={2}, volumes={3}",
                live.SwapTotal.HasValue, live.Download.HasValue && live.Upload.HasValue,
                inventory.Disks.Count, inventory.Volumes.Count);
        }

        private static void DriveTest()
        {
            var drive = new Disk { Index = 17, Model = "Device" };
            drive.Evaluate();
            Check(drive.State == Health.Unknown, "No SMART data");
            var raw = new byte[512];
            raw[0] = 1;
            raw[2] = 197;
            raw[7] = 1;
            StorageProbe.DecodeAta(drive, raw);
            Check(drive.Ata.Count == 0, "Reject bad checksum");
            raw[511] = 57;
            StorageProbe.DecodeAta(drive, raw);
            drive.Evaluate();
            Check(drive.State == Health.Critical, "Pending sector");
            var nvme = new Disk { Model = "Sample" };
            var log = new byte[512];
            log[1] = 53;
            log[2] = 1;
            log[3] = 100;
            log[4] = 10;
            log[5] = 7;
            log[32] = 2;
            NvmeLog.Decode(nvme, log);
            nvme.Evaluate();
            Check(nvme.State == Health.Healthy && nvme.Temperature == 36 && nvme.Nvme.Read == 2, "NVMe log");
            log[0] = 2;
            NvmeLog.Decode(nvme, log);
            nvme.Evaluate();
            Check(nvme.State == Health.Critical, "NVMe critical warning");
        }

        private static Storage ExampleStorage()
        {
            var result = new Storage { SampledAt = SystemProbe.Now };
            for (int i = 0; i < 3; i++)
            {
                var disk = new Disk {
                    Model = new [] { "Studio SSD", "Atlas NVMe", "Archive HDD" }[i],
                    Index = i, Serial = "PRIVATE-EXAMPLE", Firmware = "1.0", Bus = i == 2 ? "USB" : "PCIe",
                    External = i != 0, PredictFailure = false, Size = 1000000000000,
                    Temperature = new [] { 36, 42, 31 }[i]
                };
                if (i < 2)
                {
                    disk.Wear = 7;
                    disk.Spare = 100;
                    disk.Threshold = 10;
                    disk.Nvme = new NvmeLog();
                }
                disk.Evaluate();
                result.Disks.Add(disk);
            }
            result.Volumes.Add(new Volume { Name = "Windows (C:)", Used = 390000000000, Total = 1000000000000, Internal = true });
            result.Volumes.Add(new Volume { Name = "Archive (D:)", Used = 800000000000, Total = 2000000000000 });
            return result;
        }

        private static void Exercise(string output)
        {
            var prefs = new Preferences { AutoResources = true, AutoStorage = true, WidgetVisible = true };
            var resources = new Resources { Cpu = 25, Used = 10737418240, Total = 17179869184, SwapUsed = 805306368,
                SwapTotal = 2147483648, Download = 3200000, Upload = 576000, SampledAt = SystemProbe.Now };
            var drives = ExampleStorage();
            var temp = Path.Combine(Path.GetTempPath(), "GaugeHarbor-check-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var files = new LocalFiles(temp);
                files.Publish(prefs, resources, drives);
                Check(!File.Exists(files.PanelFile), "Export off by default");
                prefs.Export = true;
                files.Publish(prefs, null, null);
                files.Publish(prefs, resources, drives);
                string json = File.ReadAllText(files.PanelFile);
                var snapshot = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                Check((int)snapshot["version"] == 1 && !json.Contains("PRIVATE-EXAMPLE") &&
                    json.Contains("uploadBytesPerSecond") && json.Contains("temperatureC"), "Local panel format");
                prefs.Export = false;
                files.Publish(prefs, resources, drives);
                Check(!File.Exists(files.PanelFile), "Export cleanup");

                var view = new Dashboard(prefs, () => files.Save(prefs));
                view.UpdateStorage(drives, false, false);
                view.UpdateResources(resources, false);
                view.ShowWidget();
                view.ShowPanel(new System.Drawing.Point(570, 700));
                Wait(350);
                Console.WriteLine("Visible panel={0} active={1} widget={2}", view.Panel.IsVisible, view.Panel.IsActive, view.Widget.IsVisible);
                Check(view.Widget.IsVisible, "Widget window");
                ToggleDetails(view.Panel);
                Click(view.Widget, "Pin");
                Check(view.Widget.Topmost && files.Load().Pinned, "Pin");
                Click(view.Widget, "Pin");
                foreach (bool dark in new [] { true, false })
                {
                    string theme = dark ? "dark" : "light";
                    if (!view.Panel.IsVisible) view.ShowPanel(new System.Drawing.Point(570, 700));
                    Palette.Fill(view.Panel.Resources, dark, false, false);
                    Palette.Fill(view.Widget.Resources, dark, true, false);
                    Wait(250);
                    Check(view.Panel.ActualHeight > 300, "Panel measurement");
                    Capture(view.Panel, output, "panel-" + theme);
                    Capture(view.Widget, output, "expanded-" + theme);
                    double fullHeight = view.Widget.ActualHeight;
                    int y = Desktop.Frame(view.Widget).Top;
                    Click(view.Widget, "Collapse");
                    Wait(480);
                    Capture(view.Widget, output, "compact-" + theme);
                    Console.WriteLine("Layout {0}: panel {1} x {2}, widget width {3}, heights {4} -> {5}", theme,
                        view.Panel.ActualWidth, view.Panel.ActualHeight, view.Widget.ActualWidth, fullHeight, view.Widget.ActualHeight);
                    Check(Math.Abs(Desktop.Frame(view.Widget).Top - y) <= 1, "Expansion anchor");
                    Check(view.Widget.ActualHeight < fullHeight && files.Load().Collapsed, "Collapsed size");
                    Click(view.Widget, "Collapse");
                    Wait(480);
                    Check(!files.Load().Collapsed && Math.Abs(view.Widget.ActualHeight - fullHeight) <= 1, "Expanded size");
                }
                Click(view.Panel, "WidgetButton");
                Check(!view.Widget.IsVisible && !files.Load().WidgetVisible, "Visibility off");
                Click(view.Panel, "WidgetButton");
                Check(view.Widget.IsVisible && files.Load().WidgetVisible, "Visibility on");
                for (int i = 3; i < 85; i++)
                    drives.Disks.Add(new Disk { Index = i, Model = "Test disk", State = Health.Healthy });
                view.UpdateStorage(drives, false, false);
                Wait(400);
                var widgetScroll = view.Widget.Part<ScrollViewer>("Scroll");
                Check(widgetScroll.ScrollableHeight > 0, "Long widget must scroll");
                widgetScroll.ScrollToBottom();
                Wait(160);
                Check(widgetScroll.VerticalOffset > 0, "Widget scrolling");
                Click(view.Widget, "Collapse");
                Wait(400);
                Check(widgetScroll.VerticalOffset < 1, "Reset scroll after collapse");
                var area = System.Windows.Forms.Screen.FromHandle(Desktop.Handle(view.Widget)).WorkingArea;
                Desktop.Place(view.Widget, area.Left + 40, area.Bottom - 1, area, view.Widget.Height);
                view.UpdateStorage(ExampleStorage(), false, false);
                Click(view.Widget, "Collapse");
                Wait(500);
                Check(Desktop.Frame(view.Widget).Bottom <= area.Bottom + 1, "Expansion beyond working area");
                view.Close();
            }
            finally { Directory.Delete(temp, true); }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                CountersTest();
                DriveTest();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources = (ResourceDictionary)UI.Load("Styles.xaml");
                Exercise(args.Length > 0 ? args[0] : "");
                LiveTest();
                app.Shutdown();
                Console.WriteLine("PASS samples, SMART, export and WPF");
                return 0;
            }
            catch (Exception error)
            {
                Console.WriteLine(error);
                return 1;
            }
        }
    }
}

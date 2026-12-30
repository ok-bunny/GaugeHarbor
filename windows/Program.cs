using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("GaugeHarbor")]
[assembly: AssemblyDescription("GaugeHarbor · 仪表港")]
[assembly: AssemblyCompany("GaugeHarbor contributors")]
[assembly: AssemblyProduct("GaugeHarbor")]
[assembly: AssemblyVersion("1.1.7.16")]
[assembly: AssemblyFileVersion("1.1.7.16")]
[assembly: AssemblyInformationalVersion("1.1.7")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace GaugeHarbor
{
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\GaugeHarbor.Windows", out first))
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GaugeHarbor.Show"))
            {
                if (!first) { activate.Set(); return; }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources = (ResourceDictionary)UI.Load("Styles.xaml");
                var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GaugeHarbor");
                using (var monitor = new MonitorApp(new LocalFiles(directory)))
                {
                    var wait = ThreadPool.RegisterWaitForSingleObject(activate, (state, timeout) => {
                        if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(monitor.Open));
                    }, null, Timeout.Infinite, false);
                    app.Startup += delegate { monitor.Start(); };
                    app.SessionEnding += delegate { monitor.Dispose(); };
                    app.Run();
                    wait.Unregister(null);
                }
            }
        }
    }

    internal sealed class MonitorApp : IDisposable
    {
        private readonly LocalFiles files;
        private Preferences prefs;
        internal Dashboard UI { get; private set; }
        private readonly DispatcherTimer resourcesTimer = new DispatcherTimer();
        private readonly DispatcherTimer disksTimer = new DispatcherTimer();
        private readonly DispatcherTimer retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        private readonly CancellationTokenSource stopping = new CancellationTokenSource();
        private Resources current;
        private Counters previous;
        private Storage drives;
        private bool checkingDrives, failedScan, quitting, exportFailed, saveFailed;
        private readonly Action<string> notify;
        private int generation;
        private Health trayHealth = Health.Unknown;
        private bool trayDark;

        public MonitorApp(LocalFiles local, Action<string> showWarning = null)
        {
            // The initial sample may start before the first WPF message loop. Always resume
            // UI work on this dispatcher's thread, including calls from the tray icon.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            files = local;
            notify = showWarning ?? (message => tray.ShowBalloonTip(4000, "GaugeHarbor", message, Forms.ToolTipIcon.Warning));
            retry.Tick += delegate {
                if (UI == null) { Start(); return; }
                if (saveFailed) Save();
                if (exportFailed) Publish(true);
                if (!saveFailed && !exportFailed) retry.Stop();
            };
            resourcesTimer.Tick += delegate { Sample(generation); };
            disksTimer.Tick += delegate { RefreshDisks(); };
            tray.MouseClick += (sender, e) => {
                if (UI == null || quitting) return;
                if (e.Button == Forms.MouseButtons.Left) UI.TogglePanel(Forms.Cursor.Position);
                if (e.Button == Forms.MouseButtons.Right) UI.ShowMenu(null, false);
            };
            RefreshTray(Health.Unknown);
            tray.Visible = true;
        }

        private void Quit()
        {
            Dispose();
            Application.Current.Shutdown();
        }

        public void Start()
        {
            if (quitting || UI != null) return;
            prefs = files.Load();
            if (prefs == null)
            {
                if (!retry.IsEnabled)
                {
                    tray.ContextMenu = new Forms.ContextMenu();
                    tray.ContextMenu.MenuItems.Add("退出 GaugeHarbor", delegate { Quit(); });
                    notify("暂时无法读取设置，将自动重试。已有配置和面板文件保持不变。");
                    retry.Start();
                }
                return;
            }
            retry.Stop();
            if (tray.ContextMenu != null)
            {
                tray.ContextMenu.Dispose();
                tray.ContextMenu = null;
            }
            UI = new Dashboard(prefs, Save);
            UI.Sample += RestartSample;
            UI.Scan += RefreshDisks;
            UI.StorageRefreshChanged += delegate { ScheduleDisks(); Publish(); };
            UI.ResourceRefreshChanged += delegate {
                if (prefs.AutoResources) RestartSample();
                else
                {
                    generation++;
                    resourcesTimer.Stop();
                    previous = null;
                    UI.UpdateResources(current, false);
                }
            };
            UI.ExportChanged += ToggleExport;
            UI.Quit += Quit;
            UI.StatusChanged += RefreshTray;
            if (!prefs.Export) Publish(true);
            if (prefs.WidgetVisible) UI.ShowWidget();
            Open();
            RestartSample();
            RefreshDisks();
        }
        public void Open()
        {
            if (quitting || UI == null) return;
            var rect = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            UI.ShowPanel(new System.Drawing.Point(rect.Right - 10, rect.Bottom - 4));
        }

        private void RestartSample()
        {
            previous = null;
            ++generation;
            UI.UpdateResources(current, true);
            Sample(generation);
        }

        private async void Sample(int version)
        {
            resourcesTimer.Stop();
            var started = new Stopwatch();
            var token = stopping.Token;
            var baseline = previous;
            try
            {
                if (baseline == null)
                {
                    baseline = await Task.Run(() => SystemProbe.Capture(), token);
                    await Task.Delay(500, token);
                }
                if (quitting || generation != version) return;
                started.Start();
                var counters = await Task.Run(() => SystemProbe.Capture(), token);
                var next = await Task.Run(() => SystemProbe.Read(baseline, counters), token);
                if (quitting || generation != version) return;
                previous = counters;
                current = next;
                Publish();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                if (quitting || generation != version) return;
                Trace.TraceWarning("Resource sample failed: " + ex.GetType().Name);
                previous = null;
                current = null;
            }
            if (quitting || generation != version) return;
            UI.UpdateResources(current, false);
            if (prefs.AutoResources)
            {
                resourcesTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(100, 2000 - started.ElapsedMilliseconds));
                resourcesTimer.Start();
            }
        }

        private async void RefreshDisks()
        {
            if (checkingDrives || quitting) return;
            checkingDrives = true;
            disksTimer.Stop();
            UI.UpdateStorage(drives, failedScan, true);
            try
            {
                var result = await Task.Run(() => StorageProbe.Read(), stopping.Token);
                if (quitting) return;
                drives = result;
                failedScan = false;
                Publish();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Trace.TraceWarning("Disk scan failed: " + ex.GetType().Name);
                failedScan = true;
            }
            finally
            {
                checkingDrives = false;
                if (!quitting)
                {
                    UI.UpdateStorage(drives, failedScan, false);
                    ScheduleDisks();
                }
            }
        }

        private void ScheduleDisks()
        {
            disksTimer.Stop();
            if (!prefs.AutoStorage || checkingDrives) return;
            disksTimer.Interval = TimeSpan.FromSeconds(prefs.Interval);
            disksTimer.Start();
        }

        private void ToggleExport()
        {
            bool enabling = !prefs.Export;
            prefs.Export = enabling;
            Save();
            if (saveFailed && enabling)
            {
                prefs.Export = false;
                notify("设置未保存，面板数据导出仍然关闭。");
            }
            else if (saveFailed && !TryWrite(files.BlockExport))
                notify("已停止本次导出，但无法记录关闭选择。请检查目录权限，程序将自动重试。");
            Publish(true);
        }

        private bool TryWrite(Action write)
        {
            try { write(); return true; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!quitting) retry.Start();
            return false;
        }

        private void Save()
        {
            bool wasPending = saveFailed;
            saveFailed = !TryWrite(() => files.Save(prefs));
            if (saveFailed && !wasPending) notify("暂时无法保存设置，将自动重试。");
        }

        private void Publish(bool cleanWhenDisabled = false)
        {
            if (!prefs.Export && !cleanWhenDisabled) return;
            bool wasPending = exportFailed;
            exportFailed = !TryWrite(() => files.Publish(prefs, current, drives));
            if (exportFailed && !wasPending)
                notify(prefs.Export ? "面板文件更新失败，将自动重试。" : "面板文件暂时无法删除，将自动重试。");
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
        private void RefreshTray(Health health)
        {
            bool dark = Palette.Dark(true);
            if (tray.Icon != null && health == trayHealth && dark == trayDark) return;
            trayDark = dark;
            trayHealth = health;
            tray.Text = "GaugeHarbor · 磁盘健康" + Format.Label(health);
            using (var image = new Bitmap(48, 48))
            using (var g = Graphics.FromImage(image))
            using (var pen = new Pen(dark ? Color.WhiteSmoke : Color.FromArgb(29, 36, 40), 5))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawArc(pen, 5, 9, 38, 38, 168, 204);
                g.DrawLine(pen, 23, 33, 31, 19);
                if (health >= Health.Warning)
                    g.FillEllipse(health == Health.Critical ? Brushes.OrangeRed : Brushes.Orange, 32, 29, 15, 15);
                IntPtr handle = image.GetHicon();
                try
                {
                    var previousIcon = tray.Icon;
                    tray.Icon = (Icon)Icon.FromHandle(handle).Clone();
                    if (previousIcon != null) previousIcon.Dispose();
                }
                finally { DestroyIcon(handle); }
            }
        }

        public void Dispose()
        {
            if (quitting) return;
            quitting = true;
            retry.Stop();
            if (saveFailed) Save();
            if (exportFailed && !prefs.Export) Publish(true);
            stopping.Cancel();
            resourcesTimer.Stop();
            disksTimer.Stop();
            stopping.Dispose();
            tray.Visible = false;
            var icon = tray.Icon;
            if (tray.ContextMenu != null) tray.ContextMenu.Dispose();
            tray.Dispose();
            if (icon != null) icon.Dispose();
            if (UI != null) UI.Close();
        }
    }
}

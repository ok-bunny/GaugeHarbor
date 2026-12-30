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
[assembly: AssemblyVersion("1.1.6.15")]
[assembly: AssemblyFileVersion("1.1.6.15")]
[assembly: AssemblyInformationalVersion("1.1.6")]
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
        private readonly Preferences prefs;
        internal readonly Dashboard UI;
        private readonly DispatcherTimer resourcesTimer = new DispatcherTimer();
        private readonly DispatcherTimer disksTimer = new DispatcherTimer();
        private readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
        private readonly CancellationTokenSource stopping = new CancellationTokenSource();
        private Resources current;
        private Counters previous;
        private Storage drives;
        private bool checkingDrives, failedScan, quitting, exportFailed;
        private int generation;
        private Health trayHealth = Health.Unknown;
        private bool trayDark;

        public MonitorApp(LocalFiles local)
        {
            // The initial sample may start before the first WPF message loop. Always resume
            // UI work on this dispatcher's thread, including calls from the tray icon.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            files = local;
            prefs = files.Load();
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
            UI.ExportChanged += delegate { Publish(true); };
            UI.Quit += delegate {
                Dispose();
                Application.Current.Shutdown();
            };
            UI.StatusChanged += RefreshTray;
            resourcesTimer.Tick += delegate { Sample(generation); };
            disksTimer.Tick += delegate { RefreshDisks(); };
            tray.MouseClick += (sender, e) => {
                if (e.Button == Forms.MouseButtons.Left) UI.TogglePanel(Forms.Cursor.Position);
                if (e.Button == Forms.MouseButtons.Right) UI.ShowMenu(null, false);
            };
            RefreshTray(Health.Unknown);
            tray.Visible = true;
        }

        public void Start()
        {
            Publish(true);
            if (prefs.WidgetVisible) UI.ShowWidget();
            Open();
            RestartSample();
            RefreshDisks();
        }
        public void Open()
        {
            if (quitting) return;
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
            RefreshTray(trayHealth);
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

        private void Save()
        {
            try { files.Save(prefs); }
            catch (IOException) { Notify("无法保存设置，请检查本地应用数据目录。"); }
            catch (UnauthorizedAccessException) { Notify("没有保存配置的权限。"); }
        }
        private void Publish(bool cleanWhenDisabled = false)
        {
            if (!prefs.Export && !cleanWhenDisabled && !exportFailed) return;
            try
            {
                files.Publish(prefs, current, drives);
                exportFailed = false;
                return;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!exportFailed) Notify("面板文件更新失败，请检查本地应用数据目录。");
            exportFailed = true;
        }
        private void Notify(string message)
        {
            tray.ShowBalloonTip(4000, "GaugeHarbor", message, Forms.ToolTipIcon.Warning);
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
            stopping.Cancel();
            resourcesTimer.Stop();
            disksTimer.Stop();
            stopping.Dispose();
            tray.Visible = false;
            var icon = tray.Icon;
            tray.Dispose();
            if (icon != null) icon.Dispose();
            UI.Close();
        }
    }
}

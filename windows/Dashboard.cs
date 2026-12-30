using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;
using Screen = System.Windows.Forms.Screen;

namespace GaugeHarbor
{
    internal sealed class Dashboard
    {
        public readonly Window Panel = (Window)UI.Load("Main.xaml");
        public readonly Window Widget = (Window)UI.Load("Widget.xaml");
        private readonly Preferences prefs;
        private readonly Action save;
        private readonly Readouts tiles, bars, rings;
        private Resources latest;
        private Reading[] readings;
        private DoubleAnimation heightAnimation;
        private Health health = Health.Unknown;
        private Dictionary<string, DiskViews> diskViews = new Dictionary<string, DiskViews>();
        private readonly Wallpaper wallpaper = new Wallpaper();
        private readonly Viewbox chevron;
        private readonly Button widgetButton;
        private readonly CheckBox autoResources, autoStorage;
        private readonly Button sampleButton, scanButton, intervalButton;
        private bool? panelDark, widgetDark;
        private bool arranged, closing;
        internal ContextMenu ActiveMenu { get; private set; }
        private readonly System.Diagnostics.Stopwatch hidden = new System.Diagnostics.Stopwatch();
        private Point anchor;
        private Rectangle panelArea;
        private readonly DispatcherTimer themeTimer = new DispatcherTimer();

        public event Action Sample, Scan, ResourceRefreshChanged, StorageRefreshChanged, ExportChanged, Quit;
        public event Action<Health> StatusChanged;

        public Dashboard(Preferences preferences, Action savePreferences)
        {
            prefs = preferences;
            save = savePreferences;
            widgetButton = Panel.Part<Button>("WidgetButton");
            autoResources = Panel.Part<CheckBox>("AutoResources");
            autoStorage = Panel.Part<CheckBox>("AutoStorage");
            sampleButton = Panel.Part<Button>("Sample");
            scanButton = Panel.Part<Button>("Scan");
            intervalButton = Panel.Part<Button>("Interval");
            autoResources.IsChecked = prefs.AutoResources;
            autoStorage.IsChecked = prefs.AutoStorage;
            autoResources.Click += delegate {
                prefs.AutoResources = autoResources.IsChecked == true;
                save();
                ResourceRefreshChanged();
            };
            autoStorage.Click += delegate {
                prefs.AutoStorage = autoStorage.IsChecked == true;
                UpdateInterval();
                save();
                StorageRefreshChanged();
            };
            UpdateInterval();
            sampleButton.Content = UI.Icon("refresh", 14, "Ink");
            scanButton.Content = UI.Icon("refresh", 14, "Ink");
            Panel.Part<ContentControl>("Arrows").Content = UI.Icon("arrows", 12, "Detail");
            Panel.Part<ContentControl>("DiskIcon").Content = UI.Icon("drive", 15, "Ink");
            var more = Panel.Part<Button>("More");
            more.Content = UI.Icon("more", 16, "Detail");
            more.Click += delegate { ShowMenu(more, false); };
            sampleButton.Click += delegate { Sample(); };
            scanButton.Click += delegate { Scan(); };
            intervalButton.Click += delegate { ShowMenu(intervalButton, true); };
            widgetButton.Click += delegate { ToggleWidget(); };
            using (var input = typeof(Dashboard).Assembly.GetManifestResourceStream("logo.png"))
                Panel.Part<Image>("Logo").Source = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

            var pinButton = Widget.Part<Button>("Pin");
            var arrowButton = Widget.Part<Button>("Collapse");
            arrowButton.Content = chevron = UI.Icon("up", 14, "Detail");
            pinButton.Click += delegate { prefs.Pinned = !prefs.Pinned; UpdatePin(true); save(); };
            arrowButton.Click += delegate { prefs.Collapsed = !prefs.Collapsed; UpdateMode(true); save(); };
            Widget.MouseLeftButtonDown += Drag;
            Widget.PreviewMouseRightButtonUp += delegate { ShowMenu(Widget, false); };
            Widget.SizeChanged += delegate { if (arranged && Widget.IsVisible) FitWidget(); };
            Panel.SizeChanged += delegate { if (Panel.IsVisible) PlacePanel(); };
            Panel.Deactivated += delegate {
                if (ActiveMenu == null || !ActiveMenu.IsOpen) HidePanel();
            };
            Panel.PreviewKeyDown += (sender, e) => {
                if (e.Key == Key.Escape && (ActiveMenu == null || !ActiveMenu.IsOpen)) HidePanel();
            };

            foreach (var window in new [] { Panel, Widget })
            {
                window.Part<ContentControl>("Pulse").Content = UI.Icon("pulse", window == Panel ? 14 : 12, "Ink");
                window.Part<ContentControl>("Clock").Content = UI.Icon("clock", 11, "Detail");
                window.Closing += (sender, args) => {
                    if (closing) return;
                    args.Cancel = true;
                    if (sender == Panel) HidePanel();
                    else if (prefs.WidgetVisible) ToggleWidget();
                };
            }
            tiles = new Readouts(Panel, "Tiles", "tile", "Rates");
            bars = new Readouts(Widget, "Bars", "bar", "ExpandedRates");
            rings = new Readouts(Widget, "Rings", "ring", "CompactRates");
            UpdateToggle();
            UpdatePin(false);
            UpdateMode(false);
            UpdateResources(null, true);
            UpdateStorage(null, false, true);
            RefreshAppearance();
            themeTimer.Interval = TimeSpan.FromSeconds(15);
            themeTimer.Tick += delegate {
                RefreshAppearance();
                if (StatusChanged != null) StatusChanged(health);
                if (Widget.IsVisible) ResizeWidget(false);
            };
            themeTimer.Start();
        }

        private void RefreshAppearance()
        {
            bool dark = Palette.Dark(false);
            if (panelDark != dark)
            {
                panelDark = dark;
                Desktop.ThemeWindow(Panel, dark, false);
            }
            bool onDark = dark || (Widget.IsVisible && wallpaper.IsDark(Widget));
            if (widgetDark != onDark)
            {
                widgetDark = onDark;
                Desktop.ThemeWindow(Widget, onDark, true);
            }
            string uptime = Format.Uptime(SystemProbe.GetTickCount64());
            Panel.Part<TextBlock>("Uptime").Text = uptime;
            Widget.Part<TextBlock>("Uptime").Text = uptime;
        }

        public void ShowPanel(Point point)
        {
            anchor = point;
            panelArea = Screen.FromPoint(point).WorkingArea;
            RefreshAppearance();
            Render(tiles);
            Panel.MaxHeight = Math.Min(590, panelArea.Height / Desktop.Scale(Panel) - 8);
            Panel.Topmost = true;
            Panel.Show();
            Panel.UpdateLayout();
            PlacePanel();
            Desktop.Foreground(Panel);
        }
        public void TogglePanel(Point point)
        {
            if (Panel.IsVisible) HidePanel();
            else if (!hidden.IsRunning || hidden.ElapsedMilliseconds > 220) ShowPanel(point);
        }
        private void PlacePanel()
        {
            if (panelArea.IsEmpty || Panel.ActualHeight <= 0) return;
            double scale = Desktop.Scale(Panel);
            int x = anchor.X - (int)(Panel.Width * scale / 2);
            int y = anchor.Y > panelArea.Top + panelArea.Height / 2 ?
                anchor.Y - (int)(Panel.ActualHeight * scale) - 8 : anchor.Y + 8;
            Desktop.Place(Panel, x, y, Rectangle.Inflate(panelArea, -4, -4), Panel.ActualHeight);
        }
        private void HidePanel()
        {
            if (!Panel.IsVisible) return;
            hidden.Restart();
            Panel.Hide();
        }

        private static string IntervalText(int seconds)
        {
            if (seconds < 60) return seconds + " 秒";
            if (seconds < 3600) return seconds / 60 + " 分钟";
            return seconds / 3600 + " 小时";
        }
        private void UpdateInterval()
        {
            intervalButton.IsEnabled = prefs.AutoStorage;
            Panel.Part<TextBlock>("IntervalText").Text = IntervalText(prefs.Interval);
        }
        private MenuItem MenuCommand(string title, bool? selected, Action click)
        {
            var item = new MenuItem {
                Header = title, IsCheckable = selected.HasValue, IsChecked = selected == true,
                Style = (Style)Application.Current.FindResource("PopupRow")
            };
            item.Click += delegate { click(); };
            return item;
        }

        public void ShowMenu(UIElement target, bool intervals)
        {
            bool fromTray = target == null;
            bool dark = target == Widget ? widgetDark == true : panelDark == true;
            var menu = new ContextMenu {
                Style = (Style)Application.Current.FindResource("PopupStyle"),
                PlacementTarget = target ?? Panel,
                Placement = fromTray || target == Widget ? PlacementMode.MousePoint : PlacementMode.Bottom,
                FontFamily = Panel.FontFamily, FontSize = 12
            };
            Palette.Fill(menu.Resources, dark, false, false);
            menu.Background = (Brush)menu.Resources["Menu"];
            menu.Foreground = (Brush)menu.Resources["Ink"];
            if (intervals)
            {
                foreach (int seconds in Preferences.Intervals)
                {
                    menu.Items.Add(MenuCommand(IntervalText(seconds), seconds == prefs.Interval, delegate {
                        prefs.Interval = seconds;
                        UpdateInterval();
                        save();
                        StorageRefreshChanged();
                    }));
                }
            }
            else
            {
                if (fromTray || target == Widget)
                {
                    menu.Items.Add(MenuCommand("打开 GaugeHarbor", null, delegate {
                        Panel.Dispatcher.BeginInvoke(new Action(() => ShowPanel(System.Windows.Forms.Cursor.Position)));
                    }));
                    menu.Items.Add(MenuCommand("桌面小组件", prefs.WidgetVisible, ToggleWidget));
                    menu.Items.Add(new Separator());
                }
                var export = MenuCommand("面板数据导出", prefs.Export, ExportChanged);
                export.ToolTip = "将最新读数写入本机 GaugeHarbor/Panel/status.json，关闭时删除文件";
                menu.Items.Add(export);
                menu.Items.Add(new Separator());
                menu.Items.Add(MenuCommand("退出 GaugeHarbor", null, delegate { Quit(); }));
            }
            ActiveMenu = menu;
            menu.Closed += delegate {
                if (ActiveMenu == menu) ActiveMenu = null;
                if (Panel.IsVisible && !Panel.IsActive) HidePanel();
            };
            menu.IsOpen = true;
        }

        public void ToggleWidget()
        {
            prefs.WidgetVisible = !prefs.WidgetVisible;
            UpdateToggle();
            if (prefs.WidgetVisible) ShowWidget();
            else Widget.Hide();
            save();
        }
        private void UpdateToggle()
        {
            bool on = prefs.WidgetVisible;
            widgetButton.SetResourceReference(Control.ForegroundProperty, on ? "Selected" : "Detail");
            widgetButton.SetResourceReference(Control.BackgroundProperty, on ? "SelectedFill" : "ControlFill");
            widgetButton.ToolTip = on ? "隐藏桌面小组件" : "显示桌面小组件";
            AutomationProperties.SetName(widgetButton, (string)widgetButton.ToolTip);
            Panel.Part<ContentControl>("WidgetIcon").Content = UI.Icon("windows", 14, on ? "Selected" : "Detail", on);
        }
        private void UpdatePin(bool animate)
        {
            Widget.Topmost = prefs.Pinned;
            var button = Widget.Part<Button>("Pin");
            button.ToolTip = prefs.Pinned ? "取消小组件置顶" : "将小组件置顶";
            AutomationProperties.SetName(button, (string)button.ToolTip);
            var pin = UI.Icon("pin", 14, prefs.Pinned ? "Accent" : "Detail", prefs.Pinned);
            button.Content = pin;
            UI.Angle(pin, prefs.Pinned ? -20 : 0, false);
            UI.Angle(pin, prefs.Pinned ? 0 : -20, animate);
        }

        public void ShowWidget()
        {
            arranged = false;
            Render(prefs.Collapsed ? rings : bars);
            Widget.Show();
            var area = Screen.PrimaryScreen.WorkingArea;
            int left = prefs.Left ?? (area.Right - (int)(Widget.Width * Desktop.Scale(Widget)) - 24);
            int top = prefs.Top ?? area.Top + 24;
            area = Screen.FromPoint(new Point(left, top)).WorkingArea;
            Desktop.Place(Widget, left, top, area, Widget.Height);
            arranged = true;
            RefreshAppearance();
            ResizeWidget(false);
        }
        private void Drag(object sender, MouseButtonEventArgs e)
        {
            if (e.Handled || Mouse.LeftButton != MouseButtonState.Pressed) return;
            Widget.DragMove();
            ResizeWidget(false);
            var frame = Desktop.Frame(Widget);
            prefs.Left = frame.X;
            prefs.Top = frame.Y;
            RefreshAppearance();
            save();
        }
        private void FitWidget()
        {
            var rect = Desktop.Frame(Widget);
            var area = Screen.FromHandle(Desktop.Handle(Widget)).WorkingArea;
            if (!area.Contains(rect)) Desktop.Place(Widget, rect.X, rect.Y, area, Widget.Height);
        }
        private void UpdateMode(bool animate)
        {
            var compact = Widget.Part<StackPanel>("Compact");
            var expandedView = Widget.Part<StackPanel>("Expanded");
            var shown = prefs.Collapsed ? compact : expandedView;
            var hidden = prefs.Collapsed ? expandedView : compact;
            hidden.Visibility = Visibility.Collapsed;
            shown.Visibility = Visibility.Visible;
            if (Widget.IsVisible) Render(prefs.Collapsed ? rings : bars);
            if (animate && SystemParameters.ClientAreaAnimation)
                shown.BeginAnimation(UIElement.OpacityProperty, UI.Transition(0.15, 1, 240));
            var button = Widget.Part<Button>("Collapse");
            button.ToolTip = prefs.Collapsed ? "展开小组件" : "收拢小组件";
            AutomationProperties.SetName(button, (string)button.ToolTip);
            UI.Angle(chevron, prefs.Collapsed ? 180 : 0, animate);
            Widget.Part<ScrollViewer>("Scroll").ScrollToTop();
            ResizeWidget(animate);
        }

        private void ResizeWidget(bool animate)
        {
            if (!Widget.IsVisible || !arranged) return;
            // Flush the ScrollViewer's pending visibility changes before measuring unconstrained.
            Widget.UpdateLayout();
            var root = (FrameworkElement)Widget.Content;
            root.Measure(new Size(Widget.Width, double.PositiveInfinity));
            var bounds = Screen.FromHandle(Desktop.Handle(Widget)).WorkingArea;
            double limit = Math.Floor(bounds.Height / Desktop.Scale(Widget));
            double target = Math.Min(limit, Math.Ceiling(root.DesiredSize.Height) + 1);
            if (heightAnimation != null && heightAnimation.To == target) return;
            double from = Widget.Height;
            if (heightAnimation != null)
            {
                heightAnimation = null;
                Widget.BeginAnimation(Window.HeightProperty, null);
            }
            if (Widget.Height != target) Widget.Height = target;
            if (animate && SystemParameters.ClientAreaAnimation && Math.Abs(from - target) > 1)
            {
                var transition = heightAnimation = UI.Transition(from, target, 300);
                transition.Completed += delegate {
                    if (closing || heightAnimation != transition) return;
                    heightAnimation = null;
                    Widget.BeginAnimation(Window.HeightProperty, null);
                    Widget.Height = target;
                };
                Widget.BeginAnimation(Window.HeightProperty, transition);
            }
            FitWidget();
        }

        private void Render(Readouts view)
        {
            if (readings == null) readings = Reading.From(latest);
            view.Update(latest, readings);
        }

        public void UpdateResources(Resources data, bool busy)
        {
            latest = data;
            readings = null;
            if (Panel.IsVisible) Render(tiles);
            if (Widget.IsVisible) Render(prefs.Collapsed ? rings : bars);
            sampleButton.IsEnabled = !busy;
            string caption = busy ? "采样中…" : data == null ? "暂无采样" :
                (prefs.AutoResources ? "采样 " : "已暂停 · ") + Format.Time(data.SampledAt, true);
            Panel.Part<TextBlock>("SampleTime").Text = Widget.Part<TextBlock>("SampleTime").Text = caption;
            if (!busy && prefs.Collapsed) ResizeWidget(false);
        }

        public void UpdateStorage(Storage data, bool failed, bool busy)
        {
            scanButton.IsEnabled = !busy;
            var menuList = Panel.Part<StackPanel>("DiskList");
            var widgetList = Widget.Part<StackPanel>("DiskList");
            foreach (Window window in new [] { Panel, Widget })
            {
                DiskViews.Summary(window, data, failed, window == Widget);
                string time = data == null ? "" : Format.Time(data.SampledAt, false);
                window.Part<TextBlock>("DiskTime").Text = busy ? "刷新中…" : time;
            }
            if (busy && data != null) return;
            if (data == null || data.Disks.Count == 0)
            {
                diskViews.Clear();
                menuList.Children.Clear();
                widgetList.Children.Clear();
                string empty = busy ? "正在检测磁盘…" : failed ? "读取失败，请重试" : "未发现物理磁盘";
                menuList.Children.Add(UI.Text(empty, 12, false, "Detail"));
                widgetList.Children.Add(UI.Text(empty, 10, false, "Detail"));
            }
            else
            {
                var next = new Dictionary<string, DiskViews>();
                foreach (var disk in data.Disks)
                {
                    DiskViews view;
                    if (!diskViews.TryGetValue(disk.Key, out view)) view = new DiskViews();
                    view.Update(disk, Panel.UpdateLayout);
                    DiskViews.Put(menuList, next.Count, view.Card, 8);
                    DiskViews.Put(widgetList, next.Count, view.Row, 5);
                    next[disk.Key] = view;
                }
                diskViews = next;
                foreach (var list in new [] { menuList, widgetList })
                    if (list.Children.Count > next.Count) list.Children.RemoveRange(next.Count, list.Children.Count - next.Count);
            }
            if (data != null) DiskViews.Volumes(Widget.Part<StackPanel>("Volumes"), data.Volumes);
            health = data == null || (failed && data.Overall == Health.Healthy) ? Health.Unknown : data.Overall;
            if (StatusChanged != null) StatusChanged(health);
            ResizeWidget(false);
        }

        public void Close()
        {
            if (closing) return;
            closing = true;
            themeTimer.Stop();
            if (ActiveMenu != null) ActiveMenu.IsOpen = false;
            Widget.Close();
            Panel.Close();
        }
    }
}

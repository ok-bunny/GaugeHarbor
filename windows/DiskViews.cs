using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GaugeHarbor
{
    internal sealed class DiskViews
    {
        private Disk current;
        private bool expanded;
        private StackPanel details;
        private readonly Dictionary<string, TextBlock> detailValues = new Dictionary<string, TextBlock>();
        public Border Card { get; private set; }
        public FrameworkElement Row { get; private set; }

        public void Update(Disk disk, Action reflow)
        {
            var old = current;
            current = disk;
            bool rowChanged = old == null || old.State != disk.State || old.Temperature != disk.Temperature;
            if (rowChanged) Row = WidgetRow(disk);
            if (rowChanged || old.Connection != disk.Connection || old.Bus != disk.Bus || old.Size != disk.Size ||
                old.Spare != disk.Spare || old.Threshold != disk.Threshold || old.Wear != disk.Wear ||
                !old.Reasons.SequenceEqual(disk.Reasons))
                Card = BuildCard(disk, reflow);
            if (expanded) RefreshDetails();
        }

        public static void Put(Panel list, int index, FrameworkElement view, double gap)
        {
            if (index < list.Children.Count && list.Children[index] == view) return;
            if (view.Parent == list) list.Children.Remove(view);
            view.Margin = new Thickness(0, index == 0 ? 0 : gap, 0, 0);
            list.Children.Insert(index, view);
        }

        public static void Summary(Window window, Storage storage, bool failed, bool widget)
        {
            Health state = failed || storage == null ? Health.Unknown : storage.Overall;
            string title = failed ? "磁盘清单读取不完整" : storage == null ? "正在检测磁盘…" : storage.Summary();
            var label = UI.Text(title, widget ? 11.5 : 10.5, true, "Ink");
            label.TextWrapping = TextWrapping.Wrap;
            label.MaxHeight = widget ? 46 : 58;
            var icon = UI.Icon(state.ToString(), widget ? 13 : 11, UI.Ink(state));
            icon.Margin = new Thickness(0, 0, 5, 0);
            var row = new DockPanel { ToolTip = failed ? "请刷新重试，当前显示上次完整读数" : title };
            row.Children.Add(icon);
            row.Children.Add(label);
            window.Part<ContentControl>("Summary").Content = row;
        }

        private static TextBlock Temperature(Disk disk, double font)
        {
            return UI.Text(disk.Temperature + "°C", font, true,
                disk.Temperature >= 70 ? "Critical" : disk.Temperature >= 60 ? "Warning" : "Ink");
        }
        private static void Metric(Panel card, string title, int percent, string caption, bool warning)
        {
            var left = UI.Text(title, 10.5, false, "Detail");
            left.Width = 54;
            var right = UI.Text(caption, 10.5, true, "Detail");
            right.Width = 110;
            right.TextAlignment = TextAlignment.Right;
            var meter = new Meter(warning ? "Warning" : "Accent", false) { Height = 3 };
            meter.Update(percent / 100.0);
            var row = new DockPanel();
            row.Children.Add(left);
            row.Children.Add(UI.Pair(meter, right));
            UI.Add(card, row, 6);
        }

        private Border BuildCard(Disk disk, Action reflow)
        {
            string ink = UI.Ink(disk.State);
            var stack = new StackPanel();
            var heading = new DockPanel();
            var chip = UI.Box(UI.Text(Format.Label(disk.State), 10.5, true, ink), ink + "Fill", 10, new Thickness(7, 3, 7, 3));
            chip.Margin = new Thickness(8, 0, 0, 0);
            chip.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(chip, Dock.Right);
            heading.Children.Add(chip);
            if (disk.Temperature.HasValue)
            {
                var temperature = Temperature(disk, 15);
                DockPanel.SetDock(temperature, Dock.Right);
                heading.Children.Add(temperature);
            }
            var symbol = UI.Box(UI.Icon("drive", 19, ink), ink + "Fill", 8, new Thickness(6));
            symbol.VerticalAlignment = VerticalAlignment.Center;
            symbol.Margin = new Thickness(0, 0, 8, 0);
            heading.Children.Add(symbol);
            var description = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            var model = UI.Text(disk.Name, 13.5, true, "Ink");
            model.ToolTip = disk.Name;
            description.Children.Add(model);
            var info = new List<string> { disk.Id };
            if (disk.Connection != null) info.Add(disk.Connection);
            if (!string.IsNullOrWhiteSpace(disk.Bus)) info.Add(disk.Bus);
            if (disk.Size.HasValue) info.Add(Format.Size(disk.Size, false));
            var subtitle = UI.Text(string.Join(" · ", info), 10.5, false, "Detail");
            subtitle.ToolTip = subtitle.Text;
            UI.Add(description, subtitle, 2);
            heading.Children.Add(description);
            stack.Children.Add(heading);
            if (disk.Wear.HasValue) Metric(stack, "已用寿命", disk.Wear.Value, disk.Wear + "%", disk.Wear >= 80);
            if (disk.Spare.HasValue)
            {
                string text = disk.Spare + "%" + (disk.Threshold.HasValue ? " / 阈值 " + disk.Threshold + "%" : "");
                Metric(stack, "可用备件", disk.Spare.Value, text, disk.Spare < disk.Threshold);
            }
            foreach (var reason in disk.Reasons)
            {
                var label = UI.Text(reason, 11, false, ink);
                label.TextWrapping = TextWrapping.Wrap;
                UI.Add(stack, label, 7);
            }

            detailValues.Clear();
            details = new StackPanel { Visibility = expanded ? Visibility.Visible : Visibility.Collapsed };
            var arrow = UI.Icon("right", 11, "Detail");
            arrow.Margin = new Thickness(0, 0, 5, 0);
            UI.Angle(arrow, expanded ? 90 : 0, false);
            var button = new Button {
                Content = UI.Horizontal(arrow, UI.Text("详细数据", 11, true, "Ink")),
                Style = (Style)Application.Current.FindResource("Bare"), Padding = new Thickness(1,3,5,3),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            System.Windows.Automation.AutomationProperties.SetName(button, disk.Id + " 详细数据");
            button.Click += delegate {
                expanded = !expanded;
                if (expanded) RefreshDetails();
                details.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
                UI.Angle(arrow, expanded ? 90 : 0, true);
                reflow();
            };
            UI.Add(stack, button, 6);
            stack.Children.Add(details);
            var card = UI.Box(stack, "Surface", 11, new Thickness(11));
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BorderBrushProperty, disk.State >= Health.Warning ? ink : "Outline");
            return card;
        }

        private void RefreshDetails()
        {
            var fields = current.Details();
            if (detailValues.Keys.SequenceEqual(fields.Keys))
            {
                foreach (var pair in fields) detailValues[pair.Key].Text = pair.Value;
                return;
            }
            detailValues.Clear();
            details.Children.Clear();
            foreach (var pair in fields)
            {
                var left = UI.Text(pair.Key, 10.5, false, "Detail");
                var right = UI.Text(pair.Value, 10.5, false, "Ink");
                right.MaxWidth = 222;
                right.TextWrapping = TextWrapping.Wrap;
                right.TextAlignment = TextAlignment.Right;
                UI.Add(details, UI.Pair(left, right), 4);
                detailValues[pair.Key] = right;
            }
        }

        private static FrameworkElement WidgetRow(Disk disk)
        {
            var icon = UI.Icon(disk.State.ToString(), 11, UI.Ink(disk.State));
            icon.Margin = new Thickness(0, 0, 5, 0);
            var row = new DockPanel { ToolTip = disk.Id + " · " + disk.Name + " · " + Format.Label(disk.State) };
            row.Children.Add(icon);
            var label = UI.Text(disk.Name, 10.5, false, "Ink");
            if (disk.Temperature.HasValue) row.Children.Add(UI.Pair(label, Temperature(disk, 11)));
            else row.Children.Add(label);
            return row;
        }

        public static void Volumes(Panel list, IList<Volume> volumes)
        {
            list.Children.Clear();
            if (volumes.Count == 0) return;
            UI.Add(list, new Border { Style = (Style)Application.Current.FindResource("Divider") }, 7);
            UI.Add(list, UI.Text("存储卷", 10.5, true, "Detail"), 7);
            foreach (var volume in volumes)
            {
                double ratio = (double)volume.Used / volume.Total;
                string color = ratio >= 0.95 ? "Critical" : ratio >= 0.8 ? "Warning" : "Accent";
                var percent = UI.Text(Math.Floor(ratio * 100) + "%", 10.5, true, ratio < .8 ? "Ink" : color);
                var name = UI.Text(volume.Name + (volume.Connection == null ? "" : "  " + volume.Connection), 10.5, true, "Ink");
                name.ToolTip = volume.Name;
                UI.Add(list, UI.Pair(name, percent), 6);
                var meter = new Meter(color, false);
                meter.Update(ratio);
                UI.Add(list, meter, 4);
                UI.Add(list, UI.Text(Format.Size(volume.Used, false) + " / " + Format.Size(volume.Total, false), 10, false, "Detail"), 3);
            }
        }
    }
}

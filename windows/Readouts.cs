using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GaugeHarbor
{
    internal sealed class Reading
    {
        public string Name, Icon, Ink, Detail, Percent;
        public double? Fraction;

        private static Reading Memory(string name, string icon, string ink, long? used, long? total, bool swap)
        {
            double? value = total > 0 && used.HasValue ? (double?)used.Value / total.Value : null;
            string detail = Format.Missing;
            if (value.HasValue)
                detail = Format.Size(used, true) + " / " + Format.Size(total, true);
            else if (swap && total == 0) detail = "尚未分配";
            return new Reading {
                Name = name, Icon = icon, Ink = ink, Detail = detail, Fraction = value,
                Percent = Percentage(value, swap)
            };
        }
        private static string Percentage(double? fraction, bool precise)
        {
            if (!fraction.HasValue) return Format.Missing;
            if (precise && fraction > 0 && fraction < 0.001) return "<0.1%";
            return Math.Round(fraction.Value * 100, precise ? 1 : 0)
                .ToString(precise ? "0.#" : "0", CultureInfo.InvariantCulture) + "%";
        }
        public static Reading[] From(Resources data)
        {
            data = data ?? new Resources();
            return new [] {
                new Reading { Name = "CPU", Icon = "cpu", Ink = "Accent",
                    Fraction = data.Cpu / 100, Percent = Percentage(data.Cpu / 100, false),
                    Detail = Environment.ProcessorCount + " 核心" },
                Memory("内存", "memory", "Memory", data.Used, data.Total, false),
                Memory("Swap", "swap", "Swap", data.SwapUsed, data.SwapTotal, true)
            };
        }
    }

    internal sealed class ResourceView
    {
        private readonly TextBlock value, detail;
        private readonly Meter meter;

        public ResourceView(Reading reading, Panel container, string layout)
        {
            bool compact = layout == "ring", bar = layout == "bar";
            var content = new StackPanel();
            meter = new Meter(reading.Ink, compact);
            value = UI.Text("", compact ? 12 : bar ? 10.5 : 24, true, "Ink");
            value.FontWeight = FontWeights.Bold;
            detail = UI.Text("", compact ? 9 : 10, false, "Detail");
            var name = UI.Text(reading.Name, bar ? 10.5 : 11.5, true, "Ink");
            if (compact)
            {
                var grid = new Grid { Width = 50, Height = 50 };
                grid.Children.Add(meter);
                grid.Children.Add(new Viewbox {
                    Child = value, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(4)
                });
                content.Children.Add(grid);
                name.TextAlignment = detail.TextAlignment = TextAlignment.Center;
                detail.TextWrapping = TextWrapping.Wrap;
                UI.Add(content, name, 3);
                UI.Add(content, detail, 2);
            }
            else if (bar)
            {
                DockPanel.SetDock(name, Dock.Left);
                name.Margin = new Thickness(0, 0, 6, 0);
                var row = new DockPanel();
                row.Children.Add(name);
                row.Children.Add(UI.Pair(detail, value));
                content.Children.Add(row);
                UI.Add(content, meter, 4);
                content.Margin = new Thickness(0, 0, 0, 8);
                container.Children.Add(content);
                return;
            }
            else
            {
                var icon = UI.Icon(reading.Icon, 13, reading.Ink);
                icon.Margin = new Thickness(0, 0, 6, 0);
                content.Children.Add(UI.Horizontal(icon, name));
                var stretch = new Viewbox {
                    Child = value, Height = 32, HorizontalAlignment = HorizontalAlignment.Left,
                    StretchDirection = StretchDirection.DownOnly
                };
                UI.Add(content, stretch, 5);
                UI.Add(content, meter, 5);
                UI.Add(content, new Viewbox {
                    Child = detail, Height = 14, HorizontalAlignment = HorizontalAlignment.Left,
                    StretchDirection = StretchDirection.DownOnly
                }, 5);
            }
            var card = UI.Box(content, reading.Ink + "Fill", 8, compact ? new Thickness(2, 5, 2, 5) : new Thickness(8));
            card.Margin = compact ? new Thickness(2, 0, 2, 0) : new Thickness(4, 0, 4, 0);
            if (reading.Name == "Swap") card.ToolTip = "Swap 已用容量 / Windows 当前分配的分页文件容量";
            container.Children.Add(card);
        }

        public void Update(Reading reading)
        {
            value.Text = reading.Percent;
            detail.Text = reading.Detail;
            detail.ToolTip = reading.Detail;
            meter.Update(reading.Fraction);
        }
    }

    internal sealed class NetworkView
    {
        private readonly TextBlock down, up;
        public NetworkView(ContentControl host, bool compact)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            down = AddChannel(grid, compact, true);
            var line = new Border { Width = 1, Height = compact ? 21 : 25 };
            line.SetResourceReference(Border.BackgroundProperty, "Outline");
            Grid.SetColumn(line, 1);
            grid.Children.Add(line);
            up = AddChannel(grid, compact, false);
            host.Content = UI.Box(grid, "ControlFill", 8, new Thickness(0, compact ? 5 : 7, 0, compact ? 5 : 7));
            host.ToolTip = "下载和上传速率，单位为字节/秒";
        }

        private static TextBlock AddChannel(Grid grid, bool compact, bool download)
        {
            var value = UI.Text(Format.Missing, compact ? 11.5 : 14, true, "Ink");
            var column = new StackPanel();
            column.Children.Add(UI.Text(download ? "下载" : "上传", compact ? 9.5 : 10.5, true, "Detail"));
            column.Children.Add(new Viewbox {
                Child = value, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                Height = compact ? 16 : 20
            });
            var arrow = UI.Icon(download ? "downrate" : "uprate", compact ? 12 : 15, "Accent");
            arrow.Margin = new Thickness(0, 0, compact ? 4 : 7, 0);
            var dock = new DockPanel { Margin = new Thickness(compact ? 6 : 11, 0, 3, 0) };
            dock.Children.Add(arrow);
            dock.Children.Add(column);
            Grid.SetColumn(dock, download ? 0 : 2);
            grid.Children.Add(dock);
            return value;
        }

        public void Update(Resources data)
        {
            down.Text = Format.Rate(data == null ? null : data.Download);
            up.Text = Format.Rate(data == null ? null : data.Upload);
        }
    }

    internal sealed class Readouts
    {
        private readonly ResourceView[] readings = new ResourceView[3];
        private readonly NetworkView network;
        public Readouts(Window window, string container, string layout, string networkName)
        {
            var defaults = Reading.From(null);
            for (int i = 0; i < readings.Length; i++)
                readings[i] = new ResourceView(defaults[i], window.Part<Panel>(container), layout);
            network = new NetworkView(window.Part<ContentControl>(networkName), layout != "tile");
        }
        public void Update(Resources current, Reading[] values)
        {
            for (int i = 0; i < readings.Length; ++i) readings[i].Update(values[i]);
            network.Update(current);
        }
    }
}

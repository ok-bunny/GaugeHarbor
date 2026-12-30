using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace GaugeHarbor
{
    internal static class UI
    {
        public static object Load(string resource)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
                return XamlReader.Load(stream);
        }

        public static T Part<T>(this Window window, string name) where T : FrameworkElement
        {
            return (T)window.FindName(name);
        }

        public static TextBlock Text(string value, double size, bool bold, string ink)
        {
            var text = new TextBlock {
                Text = value, VerticalAlignment = VerticalAlignment.Center, FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, ink);
            return text;
        }

        public static Border Box(UIElement element, string background, double radius, Thickness padding)
        {
            var box = new Border { Child = element, CornerRadius = new CornerRadius(radius), Padding = padding };
            box.SetResourceReference(Border.BackgroundProperty, background);
            return box;
        }

        public static DockPanel Pair(FrameworkElement left, FrameworkElement right)
        {
            var row = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            row.Children.Add(left);
            return row;
        }

        public static StackPanel Horizontal(params UIElement[] items)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var item in items) panel.Children.Add(item);
            return panel;
        }

        public static void Add(Panel parent, FrameworkElement item, double top)
        {
            item.Margin = new Thickness(0, top, 0, 0);
            parent.Children.Add(item);
        }

        public static string Ink(Health state)
        {
            switch (state)
            {
                case Health.Critical: return "Critical";
                case Health.Warning: return "Warning";
                case Health.Healthy: return "Accent";
                default: return "Detail";
            }
        }

        private static readonly Dictionary<string, string> Symbols = new Dictionary<string, string> {
            { "cpu", "M4,4 H16 V16 H4 Z M7,7 H13 V13 H7 Z M7,1 V4 M10,1 V4 M13,1 V4 M7,16 V19 M10,16 V19 M13,16 V19 M1,7 H4 M1,10 H4 M1,13 H4 M16,7 H19 M16,10 H19 M16,13 H19" },
            { "memory", "M2,5 H18 V15 H2 Z M5,3 V5 M8,3 V5 M11,3 V5 M14,3 V5 M5,15 V17 M8,15 V17 M11,15 V17 M14,15 V17" },
            { "swap", "M2,6 H17 M6,2 L2,6 6,10 M18,14 H3 M14,10 L18,14 14,18" },
            { "pulse", "M1,11 H5 L8,2 11,18 14,6 16,11 H19" },
            { "clock", "M10,1 A9,9 0 1 1 9.99,1 M10,5 V10 H5" },
            { "drive", "M1.5,12 L4.6,4 Q5,3 6,3 H14 Q15,3 15.4,4 L18.5,12 M4,11 H16 A3,3 0 0 1 16,17 H4 A3,3 0 0 1 4,11 Z M13,14 H13.1 M16,14 H16.1" },
            { "windows", "M4,13 H2 V3 H14 V5 H4 Z M6,7 H18 V17 H6 Z" },
            { "more", "M10,1 A9,9 0 1 1 9.99,1 M5.5,10 H5.65 M10,10 H10.15 M14.4,10 H14.55" },
            { "refresh", "M16,7 A7,7 0 1 0 17,12 M16,7 H10 M16,7 V1.5" },
            { "arrows", "M5,7 L10,2 15,7 M5,13 L10,18 15,13" },
            { "pin", "M4,3 H16 L14,5 V10 L17,13 H3 L6,10 V5 Z M10,13 V19" },
            { "up", "M3,13 L10,6 17,13" },
            { "right", "M7,3 L14,10 7,17" },
            { "downrate", "M17,3 L3,17 M3,6 V17 H14" },
            { "uprate", "M3,17 L17,3 M6,3 H17 V14" },
            { "Healthy", "M10,1 A9,9 0 1 1 9.99,1 M5.5,10 L9,13.5 15,6" },
            { "Unknown", "M10,1 A9,9 0 1 1 9.99,1 M7,7 C8,3 15,5 12,9 L10,11 V11.5 M10,15 H10.1" },
            { "Warning", "M10,1 L19,17 H1 Z M10,7 V11 M10,14 V14.1" },
            { "Critical", "M6,1 H14 L19,6 V14 L14,19 H6 L1,14 V6 Z M10,5 V11 M10,15 V15.1" }
        };

        public static Viewbox Icon(string name, double size, string brush, bool filled = false)
        {
            var path = new System.Windows.Shapes.Path {
                Data = Geometry.Parse(Symbols[name]), StrokeThickness = name == "more" ? 2.1 : 1.75,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            path.SetResourceReference(Shape.StrokeProperty, brush);
            if (filled) path.SetResourceReference(Shape.FillProperty, brush);
            var drawing = new Canvas { Width = 20, Height = 20 };
            drawing.Children.Add(path);
            return new Viewbox { Width = size, Height = size, Child = drawing, VerticalAlignment = VerticalAlignment.Center };
        }

        public static void Angle(FrameworkElement icon, double angle, bool animate)
        {
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            var rotation = icon.RenderTransform as RotateTransform;
            if (rotation == null) icon.RenderTransform = rotation = new RotateTransform();
            double start = rotation.Angle;
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            rotation.Angle = angle;
            if (animate && SystemParameters.ClientAreaAnimation)
                rotation.BeginAnimation(RotateTransform.AngleProperty, Transition(start, angle, 240));
        }

        public static DoubleAnimation Transition(double start, double end, int ms)
        {
            return new DoubleAnimation(start, end, TimeSpan.FromMilliseconds(ms)) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop
            };
        }
    }

    internal sealed class Meter : FrameworkElement
    {
        public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
            "Fraction", typeof(double), typeof(Meter), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
            "Color", typeof(Brush), typeof(Meter), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
            "Track", typeof(Brush), typeof(Meter), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        private readonly bool ring;
        public Meter(string brush, bool circular)
        {
            ring = circular;
            Height = ring ? 50 : 4;
            if (ring) Width = 50;
            SetResourceReference(ColorProperty, brush);
            SetResourceReference(TrackProperty, "Track");
        }
        public void Update(double? fraction)
        {
            double value = Math.Max(0, Math.Min(1, fraction ?? 0));
            double previous = (double)GetValue(FractionProperty);
            BeginAnimation(FractionProperty, null);
            SetValue(FractionProperty, value);
            if (IsVisible && fraction.HasValue && SystemParameters.ClientAreaAnimation && Math.Abs(previous-value) > 0.001)
                BeginAnimation(FractionProperty, UI.Transition(previous, value, 220));
        }
        protected override void OnRender(DrawingContext context)
        {
            double value = (double)GetValue(FractionProperty);
            var fill = (Brush)GetValue(ColorProperty);
            var track = (Brush)GetValue(TrackProperty);
            if (!ring)
            {
                context.DrawRoundedRectangle(track, null, new Rect(0, 0, ActualWidth, ActualHeight), 2, 2);
                if (value > 0) context.DrawRoundedRectangle(fill, null, new Rect(0, 0, ActualWidth * value, ActualHeight), 2, 2);
                return;
            }
            var pen = new Pen(fill, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var center = new Point(25, 25);
            context.DrawEllipse(null, new Pen(track, 4), center, 23, 23);
            if (value <= 0) return;
            if (value >= 1) { context.DrawEllipse(null, pen, center, 23, 23); return; }
            var arc = new StreamGeometry();
            double angle = value * Math.PI * 2;
            using (var g = arc.Open())
            {
                g.BeginFigure(new Point(25, 2), false, false);
                g.ArcTo(new Point(25 + Math.Sin(angle) * 23, 25 - Math.Cos(angle) * 23),
                    new Size(23, 23), 0, value > 0.5, SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            context.DrawGeometry(null, pen, arc);
        }
    }
}

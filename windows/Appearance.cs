using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Screen = System.Windows.Forms.Screen;
using Rectangle = System.Drawing.Rectangle;

namespace GaugeHarbor
{
    internal static class Desktop
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Margins { public int Left, Right, Top, Bottom; }
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out Bounds rect);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int length);
        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
        public static IntPtr Handle(Window w) { return new WindowInteropHelper(w).EnsureHandle(); }

        public static void Foreground(Window w)
        {
            SetForegroundWindow(Handle(w));
            w.Activate();
        }
        public static Rectangle Frame(Window w)
        {
            Bounds rect;
            GetWindowRect(Handle(w), out rect);
            return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }
        public static double Scale(Window w)
        {
            return HwndSource.FromHwnd(Handle(w)).CompositionTarget.TransformToDevice.M11;
        }
        public static void Place(Window w, int x, int y, Rectangle area, double height)
        {
            double scale = Scale(w);
            int xMax = area.Right - (int)Math.Ceiling(w.Width * scale);
            int yMax = area.Bottom - (int)Math.Ceiling(height * scale);
            x = Math.Max(area.Left, Math.Min(x, xMax));
            y = Math.Max(area.Top, Math.Min(y, yMax));
            SetWindowPos(Handle(w), IntPtr.Zero, x, y, 0, 0, 0x0015); // keep size, z-order and focus
        }
        public static void ThemeWindow(Window w, bool dark, bool widget)
        {
            var handle = Handle(w);
            int mode = dark ? 1 : 0, rounded = 2, acrylic = 3;
            DwmSetWindowAttribute(handle, 20, ref mode, 4);
            DwmSetWindowAttribute(handle, 33, ref rounded, 4);
            var margins = new Margins { Left = -1, Top = -1, Right = -1, Bottom = -1 };
            bool glass = !SystemParameters.HighContrast &&
                DwmExtendFrameIntoClientArea(handle, ref margins) == 0 &&
                DwmSetWindowAttribute(handle, 38, ref acrylic, 4) == 0;
            HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = glass ? Colors.Transparent :
                (dark ? Color.FromRgb(29, 34, 38) : Color.FromRgb(246, 248, 250));
            Palette.Fill(w.Resources, dark, widget, glass);
        }
    }

    internal static class Palette
    {
        private const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        public static bool Dark(bool taskbar, string path = ThemeKey)
        {
            string key = taskbar ? "SystemUsesLightTheme" : "AppsUseLightTheme";
            try { return (Registry.GetValue(path, key, null) as int?) == 0; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            return false;
        }
        public static SolidColorBrush Brush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        public static void Fill(ResourceDictionary r, bool dark, bool widget, bool glass)
        {
            string background = dark ? (widget ? "#293136" : "#1B2025") : "#F7F9FB";
            r["Shell"] = Brush(glass ? (dark ? (widget ? "#C3222A30" : "#CF191F24") : "#CFF8FAFC") : background);
            r["Ink"] = Brush(dark ? "#F7F7F8" : "#1A2126");
            r["Detail"] = Brush(dark ? "#D1D6D9" : "#404A4F");
            r["Surface"] = Brush(dark ? "#354C575C" : "#70FFFFFF");
            r["Outline"] = Brush(dark ? "#29FFFFFF" : "#1C000000");
            r["ControlFill"] = Brush(dark ? "#17E8F0F4" : "#102F474F");
            r["Track"] = Brush(dark ? "#707274" : "#CCD6D6");
            r["Accent"] = Brush(dark ? "#A6EBD9" : "#086359");
            r["Memory"] = Brush(dark ? "#D9CCF7" : "#635494");
            r["Swap"] = Brush(dark ? "#BDDCE8" : "#45697A");
            r["Warning"] = Brush(dark ? "#FFB150" : "#965000");
            r["Critical"] = Brush(dark ? "#FF877D" : "#B8292B");
            r["Selected"] = Brush(dark ? "#ABD4FA" : "#1F578A");
            r["SwitchOn"] = Brush(dark ? "#368579" : "#238276");
            r["SwitchOff"] = Brush(dark ? "#5C6267" : "#9CA6AC");
            r["Menu"] = Brush(dark ? "#31383C" : "#F2F5F8");
            foreach (string key in new [] { "Accent", "Memory", "Swap", "Warning", "Critical", "Detail", "Selected" })
            {
                var color = ((SolidColorBrush)r[key]).Color;
                color.A = (byte)(key == "Selected" ? 33 : dark ? 24 : 17);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                r[key + "Fill"] = brush;
            }
        }
    }

    // Decode a small local thumbnail, never the desktop surface or other windows.
    internal sealed class Wallpaper
    {
        private string cachedPath;
        private DateTime modified;
        private BitmapSource thumbnail;
        private bool dark;
        private BitmapSource ReadThumbnail()
        {
            string path = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "Wallpaper", null) as string;
            if (string.IsNullOrEmpty(path) || path.StartsWith(@"\\") || !Path.IsPathRooted(path)) return null;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (cachedPath == path && modified == stamp) return thumbnail;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.StreamSource = stream;
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.DecodePixelWidth = 128;
                img.EndInit();
                thumbnail = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
                thumbnail.Freeze();
            }
            cachedPath = path;
            modified = stamp;
            return thumbnail;
        }

        public bool IsDark(Window widget)
        {
            try
            {
                var source = ReadThumbnail();
                if (source == null) return false;
                var area = Screen.FromHandle(Desktop.Handle(widget)).Bounds;
                var rect = Desktop.Frame(widget);
                double scale = Math.Max(area.Width / (double)source.PixelWidth, area.Height / (double)source.PixelHeight);
                int size = source.PixelWidth * source.PixelHeight * 4;
                byte[] pixels = new byte[size];
                source.CopyPixels(pixels, source.PixelWidth * 4, 0);
                double sum = 0;
                for (int row = 0; row < 10; row++)
                for (int col = 0; col < 10; col++)
                {
                    double x = rect.Left + rect.Width * (col + .5) / 10 - area.Left - area.Width / 2.0;
                    double y = rect.Top + rect.Height * (row + .5) / 10 - area.Top - area.Height / 2.0;
                    int px = Math.Max(0, Math.Min(source.PixelWidth - 1, (int)(source.PixelWidth / 2.0 + x / scale)));
                    int py = Math.Max(0, Math.Min(source.PixelHeight - 1, (int)(source.PixelHeight / 2.0 + y / scale)));
                    int at = (py * source.PixelWidth + px) * 4;
                    sum += 0.213 * pixels[at + 2] + 0.715 * pixels[at + 1] + 0.072 * pixels[at];
                }
                dark = sum / 100 < (dark ? 126 : 108);
                return dark;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            catch (NotSupportedException) { }
            catch (ArgumentException) { }
            catch (FormatException) { }
            catch (COMException) { }
            return false;
        }
    }
}

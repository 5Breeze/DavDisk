using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace DavDisk
{
    internal static class GlassBackdrop
    {
        private static readonly DependencyProperty RegionSizeProperty = DependencyProperty.RegisterAttached("RegionSize", typeof(Size), typeof(GlassBackdrop), new PropertyMetadata(new Size(0, 0)));
        [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct WindowRect { public int Left, Top, Right, Bottom; }
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out WindowRect rectangle);
        [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        internal static bool Apply(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            try
            {
                int light = 0, rounded = 1, noBorder = -2, acrylic = 3;
                DwmSetWindowAttribute(hwnd, 20, ref light, 4);
                DwmSetWindowAttribute(hwnd, 33, ref rounded, 4);
                DwmSetWindowAttribute(hwnd, 34, ref noBorder, 4);
                int result = DwmSetWindowAttribute(hwnd, 38, ref acrylic, 4);
                if (result < 0) return false;
                Margins margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                if (DwmExtendFrameIntoClientArea(hwnd, ref margins) < 0) return false;
                HwndSource source = HwndSource.FromHwnd(hwnd);
                if (source != null && source.CompositionTarget != null) source.CompositionTarget.BackgroundColor = Colors.Transparent;
                return true;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }
        internal static bool UpdateRegion(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle; if (hwnd == IntPtr.Zero) return false;
            WindowRect bounds; if (!GetWindowRect(hwnd, out bounds)) return false;
            Size size = new Size(bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
            if ((Size)window.GetValue(RegionSizeProperty) == size) return true;
            HwndSource source = HwndSource.FromHwnd(hwnd);
            double scale = source == null || source.CompositionTarget == null ? 1 : source.CompositionTarget.TransformToDevice.M11;
            int radius = Math.Max(1, (int)Math.Round(3 * scale));
            IntPtr region = CreateRoundRectRgn(0, 0, bounds.Right - bounds.Left + 1, bounds.Bottom - bounds.Top + 1, radius * 2, radius * 2);
            if (region == IntPtr.Zero) return false;
            if (SetWindowRgn(hwnd, region, true) != 0) { window.SetValue(RegionSizeProperty, size); return true; } // Windows now owns this HRGN.
            DeleteObject(region); return false;
        }
        internal static void ConfigureFrame(Window window)
        {
            WindowChrome.SetWindowChrome(window, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(-1), CornerRadius = new CornerRadius(3), UseAeroCaptionButtons = false });
        }
    }
}

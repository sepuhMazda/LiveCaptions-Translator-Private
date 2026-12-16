using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

using LiveCaptionsTranslator.apis;

namespace LiveCaptionsTranslator.utils
{
    public sealed class MonitorInfoModel
    {
        public string DeviceName { get; init; } = string.Empty;
        public string FriendlyName { get; init; } = string.Empty;
        public RECT BoundsPx { get; init; }
        public RECT WorkAreaPx { get; init; }
        public uint DpiX { get; init; } = 96;
        public uint DpiY { get; init; } = 96;
        public bool IsPrimary { get; init; }

        public int WidthPx => BoundsPx.Right - BoundsPx.Left;
        public int HeightPx => BoundsPx.Bottom - BoundsPx.Top;
        public double WidthDip => WidthPx / (DpiX / 96.0);
        public double HeightDip => HeightPx / (DpiY / 96.0);
    }

    public static class MonitorManager
    {
        public static List<MonitorInfoModel> GetMonitors()
        {
            var monitors = new List<MonitorInfoModel>();
            int index = 0;

            WindowsAPI.EnumDisplayMonitors(0, 0, (nint hMonitor, nint _, ref RECT _, nint _) =>
            {
                var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (!WindowsAPI.GetMonitorInfoW(hMonitor, ref info))
                    return true;

                uint dpiX = 96;
                uint dpiY = 96;
                try
                {
                    if (WindowsAPI.GetDpiForMonitor(hMonitor, WindowsAPI.MDT_EFFECTIVE_DPI, out uint x, out uint y) == 0 && x > 0 && y > 0)
                    {
                        dpiX = x;
                        dpiY = y;
                    }
                }
                catch
                {
                    // Fallback to standard 96 DPI on systems without Shcore.dll.
                }

                index++;
                bool isPrimary = (info.dwFlags & WindowsAPI.MONITORINFOF_PRIMARY) != 0;
                int w = info.rcMonitor.Right - info.rcMonitor.Left;
                int h = info.rcMonitor.Bottom - info.rcMonitor.Top;
                string displayWord = AppError.Localize("Loc.Monitor.Display", "Display");
                string primaryTag = isPrimary
                    ? $" ({AppError.Localize("Loc.Monitor.Primary", "Primary")})"
                    : string.Empty;

                monitors.Add(new MonitorInfoModel
                {
                    DeviceName = info.szDevice ?? $"DISPLAY{index}",
                    FriendlyName = $"{displayWord} {index}{primaryTag} - {w}x{h}",
                    BoundsPx = info.rcMonitor,
                    WorkAreaPx = info.rcWork,
                    DpiX = dpiX,
                    DpiY = dpiY,
                    IsPrimary = isPrimary
                });

                return true;
            }, 0);

            return monitors;
        }

        public static MonitorInfoModel? ResolveTargetMonitor(string? targetDeviceName)
        {
            var monitors = GetMonitors();
            if (monitors.Count == 0)
                return null;

            if (!string.IsNullOrWhiteSpace(targetDeviceName))
            {
                var exact = monitors.FirstOrDefault(m =>
                    string.Equals(m.DeviceName, targetDeviceName, StringComparison.OrdinalIgnoreCase));
                if (exact != null)
                    return exact;
            }

            // Default to external TV/monitor when available; otherwise use primary screen.
            return monitors.FirstOrDefault(m => !m.IsPrimary) ?? monitors[0];
        }

        public static MonitorInfoModel? MoveWindowToMonitorFullscreen(Window window, string? targetDeviceName)
        {
            var target = ResolveTargetMonitor(targetDeviceName);
            if (target == null)
                return null;

            void ApplyPlacement()
            {
                nint hWnd = new WindowInteropHelper(window).Handle;
                if (hWnd == 0)
                    return;

                window.WindowState = WindowState.Normal;
                WindowsAPI.MoveWindow(hWnd, target.BoundsPx.Left, target.BoundsPx.Top,
                    target.WidthPx, target.HeightPx, true);
                window.WindowState = WindowState.Maximized;
            }

            if (new WindowInteropHelper(window).Handle != 0)
                ApplyPlacement();
            else
                window.SourceInitialized += (_, _) => ApplyPlacement();

            return target;
        }
    }
}

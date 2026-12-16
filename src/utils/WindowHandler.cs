using System.Windows;

using LiveCaptionsTranslator.models;

namespace LiveCaptionsTranslator.utils
{
    public static class WindowHandler
    {
        public static Rect SaveState(Window? window, Setting? setting)
        {
            if (window == null || setting == null)
                return Rect.Empty;

            Rect b = window.RestoreBounds;
            if (b.IsEmpty || !double.IsFinite(b.Left) || !double.IsFinite(b.Top))
                return b;

            string windowName = window.GetType().Name;
            string serialized = FormattableString.Invariant($"{b.Left:0.#},{b.Top:0.#},{b.Width:0.#},{b.Height:0.#}");
            if (!setting.WindowBounds.TryGetValue(windowName, out string? prev) || prev != serialized)
            {
                setting.WindowBounds[windowName] = serialized;
                setting.RequestSave();
            }
            return b;
        }

        public static Rect LoadState(Window? window, Setting? setting)
        {
            if (window == null || setting == null)
                return Rect.Empty;
            string windowName = window.GetType().Name;
            return setting.WindowBounds.TryGetValue(windowName, out string? raw) && !string.IsNullOrWhiteSpace(raw)
                ? Rect.Parse(raw)
                : Rect.Empty;
        }

        public static bool IsWithinVirtualScreen(Rect bound) =>
            IsWithinVirtualScreen(
                bound,
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);

        public static bool IsWithinVirtualScreen(
            Rect bound, double virtualLeft, double virtualTop, double virtualWidth, double virtualHeight)
        {
            if (bound.IsEmpty || !double.IsFinite(bound.Left) || !double.IsFinite(bound.Top) ||
                virtualWidth <= 0 || virtualHeight <= 0)
                return false;

            double width = bound.Width > 0 && double.IsFinite(bound.Width) ? bound.Width : 100;
            double height = bound.Height > 0 && double.IsFinite(bound.Height) ? bound.Height : 60;
            const double minVisiblePx = 48;

            return bound.Left + width >= virtualLeft + minVisiblePx &&
                   bound.Left <= virtualLeft + virtualWidth - minVisiblePx &&
                   bound.Top >= virtualTop - 16 &&
                   bound.Top <= virtualTop + virtualHeight - minVisiblePx;
        }

        public static void RestoreState(Window? window, Rect bound)
        {
            if (window == null || bound.IsEmpty)
                return;
            window.Top = bound.Top;
            window.Left = bound.Left;

            // Restore the size only for a manually sized
            if (window.SizeToContent == SizeToContent.Manual)
            {
                window.Width = bound.Width;
                window.Height = bound.Height;
            }
        }
    }
}

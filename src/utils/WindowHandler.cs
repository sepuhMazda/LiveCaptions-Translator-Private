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

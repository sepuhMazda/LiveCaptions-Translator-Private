using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.utils
{
    public static class ThemeManager
    {
        public static void ApplyTheme(AppThemeMode mode)
        {
            var app = Application.Current;
            if (app == null)
                return;

            if (mode == AppThemeMode.System)
            {
                ApplicationThemeManager.ApplySystemTheme();
                foreach (Window w in app.Windows)
                {
                    if (w is FluentWindow && w.IsLoaded)
                        SystemThemeWatcher.Watch(w, WindowBackdropType.Mica, true);
                }
                return;
            }

            foreach (Window w in app.Windows)
            {
                if (w is FluentWindow && w.IsLoaded)
                {
                    try
                    {
                        SystemThemeWatcher.UnWatch(w);
                    }
                    catch
                    {
                        // Ignore windows that were never registered with SystemThemeWatcher.
                    }
                }
            }

            var target = mode == AppThemeMode.Light
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark;
            ApplicationThemeManager.Apply(target, WindowBackdropType.Mica, updateAccent: true);
        }

        public static void AttachWindow(FluentWindow window, AppThemeMode mode)
        {
            if (mode == AppThemeMode.System)
            {
                SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, true);
            }
            else
            {
                try
                {
                    SystemThemeWatcher.UnWatch(window);
                }
                catch
                {
                }
            }

            ApplyTheme(mode);
        }

        public static bool IsDarkActive() =>
            ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;
    }
}

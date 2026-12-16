using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.utils
{
    public static class ThemeManager
    {
        private static bool _hooked;
        private static bool _applying;
        private static bool _useSystemAccent = true;

        // Intentional Studio Teal brand accents when UseSystemAccent is turned off.
        private static readonly System.Windows.Media.Color LightBrandAccent = System.Windows.Media.Color.FromRgb(0x0F, 0x76, 0x6E);
        private static readonly System.Windows.Media.Color DarkBrandAccent = System.Windows.Media.Color.FromRgb(0x1F, 0x9D, 0x91);

        public static void ApplyTheme(AppThemeMode mode, bool useSystemAccent = true)
        {
            var app = Application.Current;
            if (app == null || _applying)
                return;

            EnsureHook();
            _useSystemAccent = useSystemAccent;
            _applying = true;
            try
            {
                if (mode == AppThemeMode.System)
                {
                    ApplicationThemeManager.ApplySystemTheme();
                    foreach (Window w in app.Windows)
                    {
                        if (w is FluentWindow && w.IsLoaded)
                            SystemThemeWatcher.Watch(w, WindowBackdropType.Mica, useSystemAccent);
                    }
                    ApplyBrandPalette(IsDarkActive(), useSystemAccent);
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

                bool isDark = mode == AppThemeMode.Dark;
                var target = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
                ApplicationThemeManager.Apply(target, WindowBackdropType.Mica, updateAccent: useSystemAccent);
                ApplyBrandPalette(isDark, useSystemAccent);
            }
            finally
            {
                _applying = false;
            }
        }

        public static void AttachWindow(FluentWindow window, AppThemeMode mode, bool useSystemAccent = true)
        {
            if (mode == AppThemeMode.System)
            {
                SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, useSystemAccent);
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

            ApplyTheme(mode, useSystemAccent);
        }

        public static bool IsDarkActive() =>
            ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

        private static void EnsureHook()
        {
            if (_hooked)
                return;

            _hooked = true;
            ApplicationThemeManager.Changed += (theme, _) =>
            {
                if (_applying)
                    return;
                Application.Current?.Dispatcher.InvokeAsync(() =>
                    ApplyBrandPalette(theme == ApplicationTheme.Dark, _useSystemAccent));
            };
        }

        private static void ApplyBrandPalette(bool isDark, bool useSystemAccent)
        {
            var app = Application.Current;
            if (app == null)
                return;

            var targetTheme = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
            System.Windows.Media.Color accent;
            if (useSystemAccent)
            {
                ApplicationAccentColorManager.ApplySystemAccent();
                accent = ApplicationAccentColorManager.SystemAccent;
                if (accent.A == 0)
                    accent = isDark ? DarkBrandAccent : LightBrandAccent;
            }
            else
            {
                accent = isDark ? DarkBrandAccent : LightBrandAccent;
                ApplicationAccentColorManager.Apply(accent, targetTheme, false);
            }

            var res = app.Resources;
            if (isDark)
            {
                res["App.CardBg"] = Frozen(0x25, 0x28, 0x2C);
                res["App.CardBorder"] = Frozen(0x34, 0x39, 0x40);
                res["App.ActiveCardBg"] = useSystemAccent
                    ? FrozenBlend(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20), accent, 0.18)
                    : Frozen(0x1A, 0x2E, 0x2E);
                res["App.ActiveCardBorder"] = useSystemAccent
                    ? Frozen(accent)
                    : Frozen(0x2A, 0x8C, 0x84);
                res["App.DividerBrush"] = Frozen(0x32, 0x37, 0x3E);
                res["App.StatusListening"] = Frozen(0x34, 0xA8, 0x53);
                res["App.StatusTranslating"] = useSystemAccent ? Frozen(accent) : Frozen(0x2C, 0xB5, 0xA8);
                res["App.StatusStandby"] = Frozen(0x8B, 0x94, 0x9E);
                res["App.StatusPaused"] = Frozen(0xD9, 0x9B, 0x26);
                res["App.StatusError"] = Frozen(0xEB, 0x70, 0x70);
                res["App.AlertBg"] = Frozen(0x2E, 0x18, 0x1A);
                res["App.AlertBorder"] = Frozen(0x5C, 0x2A, 0x2E);
                res["App.SpeakerABadgeBg"] = useSystemAccent
                    ? FrozenBlend(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20), accent, 0.24)
                    : Frozen(0x16, 0x35, 0x33);
                // Lighten dark Windows system accents (e.g. deep purple/blue) so Speaker A badge text stays WCAG-readable.
                res["App.SpeakerABadgeFg"] = useSystemAccent
                    ? FrozenBlend(accent, Colors.White, 0.54)
                    : Frozen(0x5E, 0xEA, 0xD4);
                res["App.SpeakerABadgeBorder"] = useSystemAccent
                    ? FrozenBlend(accent, Colors.White, 0.28)
                    : Frozen(0x2A, 0x8C, 0x84);
                res["App.SpeakerBActiveBg"] = Frozen(0x2F, 0x24, 0x15);
                res["App.SpeakerBActiveBorder"] = Frozen(0xD9, 0x77, 0x06);
                res["App.SpeakerBBadgeBg"] = Frozen(0x36, 0x26, 0x12);
                res["App.SpeakerBBadgeFg"] = Frozen(0xFB, 0xBF, 0x24);
                res["App.SpeakerBBadgeBorder"] = Frozen(0xB4, 0x53, 0x09);
            }
            else
            {
                res["App.CardBg"] = Frozen(0xFA, 0xFB, 0xFC);
                res["App.CardBorder"] = Frozen(0xDC, 0xE1, 0xE7);
                res["App.ActiveCardBg"] = useSystemAccent
                    ? FrozenBlend(System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF), accent, 0.10)
                    : Frozen(0xED, 0xF7, 0xF6);
                res["App.ActiveCardBorder"] = useSystemAccent
                    ? Frozen(accent)
                    : Frozen(0x0F, 0x76, 0x6E);
                res["App.DividerBrush"] = Frozen(0xE2, 0xE6, 0xEC);
                res["App.StatusListening"] = Frozen(0x15, 0x80, 0x3D);
                res["App.StatusTranslating"] = useSystemAccent ? Frozen(accent) : Frozen(0x0F, 0x76, 0x6E);
                res["App.StatusStandby"] = Frozen(0x64, 0x74, 0x8B);
                res["App.StatusPaused"] = Frozen(0xB4, 0x53, 0x09);
                res["App.StatusError"] = Frozen(0xB9, 0x1C, 0x1C);
                res["App.AlertBg"] = Frozen(0xFE, 0xF2, 0xF2);
                res["App.AlertBorder"] = Frozen(0xFE, 0xCA, 0xCA);
                res["App.SpeakerABadgeBg"] = useSystemAccent
                    ? FrozenBlend(System.Windows.Media.Color.FromRgb(0xFF, 0xFF, 0xFF), accent, 0.14)
                    : Frozen(0xE6, 0xF4, 0xF2);
                res["App.SpeakerABadgeFg"] = useSystemAccent ? Frozen(accent) : Frozen(0x0F, 0x76, 0x6E);
                res["App.SpeakerABadgeBorder"] = useSystemAccent ? Frozen(accent) : Frozen(0x0F, 0x76, 0x6E);
                res["App.SpeakerBActiveBg"] = Frozen(0xFF, 0xF7, 0xED);
                res["App.SpeakerBActiveBorder"] = Frozen(0xD9, 0x77, 0x06);
                res["App.SpeakerBBadgeBg"] = Frozen(0xFE, 0xF3, 0xC7);
                res["App.SpeakerBBadgeFg"] = Frozen(0xB4, 0x53, 0x09);
                res["App.SpeakerBBadgeBorder"] = Frozen(0xD9, 0x77, 0x06);
            }
        }

        private static SolidColorBrush Frozen(byte r, byte g, byte b) =>
            Frozen(System.Windows.Media.Color.FromRgb(r, g, b));

        private static SolidColorBrush Frozen(System.Windows.Media.Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static SolidColorBrush FrozenBlend(
            System.Windows.Media.Color baseColor, System.Windows.Media.Color tint, double weight)
        {
            byte Mix(byte a, byte b) => (byte)Math.Clamp((int)Math.Round(a * (1 - weight) + b * weight), 0, 255);
            return Frozen(Mix(baseColor.R, tint.R), Mix(baseColor.G, tint.G), Mix(baseColor.B, tint.B));
        }
    }
}

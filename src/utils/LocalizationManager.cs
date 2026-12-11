using System.Windows;

namespace LiveCaptionsTranslator.utils
{
    public static class LocalizationManager
    {
        public static readonly Dictionary<string, string> SupportedUILanguages = new()
        {
            { "en-US", "English (US)" },
            { "id-ID", "Bahasa Indonesia" },
            { "zh-CN", "简体中文" },
            { "zh-TW", "繁體中文" },
        };

        private const string DictionaryPrefix = "pack://application:,,,/LiveCaptionsTranslator;component/src/resources/localization/Strings.";

        public static string NormalizeLanguage(string? culture) =>
            !string.IsNullOrWhiteSpace(culture) && SupportedUILanguages.ContainsKey(culture)
                ? culture
                : "en-US";

        public static void ApplyLanguage(string? culture)
        {
            var app = Application.Current;
            if (app == null)
                return;

            string normalized = NormalizeLanguage(culture);
            var uri = new Uri($"{DictionaryPrefix}{normalized}.xaml", UriKind.Absolute);
            var newDict = new ResourceDictionary { Source = uri };

            var merged = app.Resources.MergedDictionaries;
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                if (merged[i].Source?.OriginalString.Contains("/src/resources/localization/Strings.", StringComparison.OrdinalIgnoreCase) == true)
                    merged.RemoveAt(i);
            }
            merged.Add(newDict);
        }
    }
}

using System.Globalization;
using System.Windows;

namespace LiveCaptionsTranslator.utils
{
    public static class LocalizationManager
    {
        public static readonly string[] PriorityLanguages = ["id-ID", "en-US", "zh-CN", "zh-TW"];

        public static readonly Dictionary<string, string> SupportedUILanguages = new()
        {
            { "en-US", "English (US)" },
            { "id-ID", "Bahasa Indonesia" },
            { "zh-CN", "简体中文" },
            { "zh-TW", "繁體中文" },
        };

        public static string FormatLanguageLabel(string tag)
        {
            if (string.Equals(tag, "id-ID", StringComparison.OrdinalIgnoreCase))
                return "Bahasa Indonesia — id-ID";
            if (string.Equals(tag, "en-US", StringComparison.OrdinalIgnoreCase))
                return "English (US) — en-US";
            if (string.Equals(tag, "zh-CN", StringComparison.OrdinalIgnoreCase))
                return "中文 (简体) — zh-CN";
            if (string.Equals(tag, "zh-TW", StringComparison.OrdinalIgnoreCase))
                return "中文 (繁體) — zh-TW";

            try
            {
                var culture = CultureInfo.GetCultureInfo(tag);
                if (!string.IsNullOrWhiteSpace(culture.NativeName) &&
                    !string.Equals(culture.NativeName, tag, StringComparison.OrdinalIgnoreCase))
                {
                    return $"{culture.NativeName} — {tag}";
                }
            }
            catch (CultureNotFoundException)
            {
            }

            return tag;
        }

        public static List<CaptionLanguageOption> BuildOrderedLanguageOptions(
            IEnumerable<string> candidateTags,
            string? ensureSelectedTag = null,
            Func<string, string>? formatLabel = null)
        {
            var pool = new List<string>();
            var poolSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in candidateTags)
            {
                string trimmed = (raw ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(trimmed) && poolSet.Add(trimmed))
                    pool.Add(trimmed);
            }

            var ordered = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(string tag)
            {
                if (seen.Add(tag))
                    ordered.Add(tag);
            }

            string selected = (ensureSelectedTag ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(selected) && !poolSet.Contains(selected))
                Add(selected);
            foreach (string p in PriorityLanguages)
            {
                string? match = pool.FirstOrDefault(t => string.Equals(t, p, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    Add(match);
            }
            foreach (string t in pool)
                Add(t);

            var formatter = formatLabel ?? FormatLanguageLabel;
            return ordered.Select(t => new CaptionLanguageOption(t, formatter(t))).ToList();
        }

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

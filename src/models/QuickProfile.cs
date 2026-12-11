using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.models
{
    public class QuickProfile
    {
        public string Name { get; set; } = string.Empty;
        public ConversationViewMode ViewMode { get; set; } = ConversationViewMode.Feed;
        public bool ContextAware { get; set; } = false;
        public bool Topmost { get; set; } = true;
        public bool CaptionLogEnabled { get; set; } = false;
        public int OriginalFontSize { get; set; } = 15;
        public int TranslatedFontSize { get; set; } = 18;
        public TvTheme TvTheme { get; set; } = TvTheme.PureBlack;
        public int TvFontSize { get; set; } = 64;
        public bool TvAutoScale4K { get; set; } = true;
        public bool TvShowSourceText { get; set; } = true;
        public bool OpenTvWindow { get; set; } = false;
        public bool OpenOverlayWindow { get; set; } = false;

        public static List<QuickProfile> CreateDefaults() =>
        [
            new QuickProfile
            {
                Name = "Seminar / TV 75+",
                ViewMode = ConversationViewMode.Feed,
                ContextAware = true,
                Topmost = false,
                OriginalFontSize = 15,
                TranslatedFontSize = 20,
                TvTheme = TvTheme.PureBlack,
                TvFontSize = 72,
                TvAutoScale4K = true,
                TvShowSourceText = true,
                OpenTvWindow = true,
                OpenOverlayWindow = false
            },
            new QuickProfile
            {
                Name = "Meeting Harian",
                ViewMode = ConversationViewMode.Feed,
                ContextAware = false,
                Topmost = true,
                OriginalFontSize = 14,
                TranslatedFontSize = 18,
                OpenTvWindow = false,
                OpenOverlayWindow = false
            },
            new QuickProfile
            {
                Name = "Nonton / Overlay",
                ViewMode = ConversationViewMode.Compact,
                ContextAware = false,
                Topmost = true,
                CaptionLogEnabled = false,
                OriginalFontSize = 14,
                TranslatedFontSize = 17,
                OpenTvWindow = false,
                OpenOverlayWindow = true
            }
        ];
    }
}

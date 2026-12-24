namespace LiveCaptionsTranslator.Utils
{
    public enum FontBold
    {
        None = 0,
        TranslationOnly = 1,
        SubtitleOnly = 2,
        Both = 3
    }

    public enum CaptionVisible
    {
        Both = 0,
        TranslationOnly = 1,
        SubtitleOnly = 2
    }

    public enum CaptionLocation
    {
        TranslationTop = 0,
        SubtitleTop = 1
    }

    public enum Color
    {
        White = 1,
        Yellow = 2,
        LimeGreen = 3,
        Aqua = 4,
        Blue = 5,
        DeepPink = 6,
        Red = 7,
        Black = 8
    }

    public enum ConversationViewMode
    {
        Feed = 0,
        Split = 1,
        Compact = 2
    }

    public enum TranslatorStatus
    {
        Listening = 0,
        Translating = 1,
        Standby = 2,
        Paused = 3,
        Reconnecting = 4,
        Speaking = 5
    }

    public enum TvTheme
    {
        PureBlack = 0,
        DeepNavy = 1,
        HighContrastGold = 2
    }

    public enum AppThemeMode
    {
        System = 0,
        Light = 1,
        Dark = 2
    }

    public enum DisplayProfile
    {
        Desktop = 0,
        InteractiveTv = 1
    }

    public enum AudioInputTopology
    {
        SingleMicAutoDetect = 0,
        OnlineLoopbackAndMic = 1
    }

    /// <summary>Values 1-3 match the Windows LiveCaptions "AudioCaptureMode" registry value (PC audio = 1, microphone = 2).</summary>
    [Flags]
    public enum LiveCaptionsAudioSource
    {
        WindowsDefault = 0,
        SystemAudio = 1,
        Microphone = 2,
        Both = 3
    }

    public enum LiveCaptionsIssue
    {
        None = 0,
        Consent = 1,
        SpeechPack = 2,
        AudioSource = 3,
        Launch = 4
    }

    public enum TwoWayEngineProvider
    {
        LocalWhisper = 0,
        GeminiAudio = 1,
        OpenAiCompatibleStt = 2
    }

    public enum TwoWayLayoutMode
    {
        ChatBubbles = 0,
        FeedWithBadges = 1,
        DualColumn = 2,
        Compact = 3
    }

    public enum TvTwoWayLayoutMode
    {
        UnifiedTwoColor = 0,
        SplitBilingual5050 = 1
    }

    public enum SpeakerSide
    {
        None = 0,
        SpeakerA = 1,
        SpeakerB = 2
    }

    public enum TranslationDirectionMode
    {
        OneWayForward = 0,
        OneWayReversed = 1,
        TwoWay = 2
    }

    public static class StyleConsts
    {
        public const int MAX_FONT_SIZE = 140;
        public const int MAX_MAIN_FONT_SIZE = 48;
        public const int MAX_TV_FONT_SIZE = 140;
        public const int MIN_FONT_SIZE = 8;
        public const int DELTA_FONT_SIZE = 1;

        public const int MAX_OPACITY = 251;
        public const int MIN_OPACITY = 1;
        public const int DELTA_OPACITY = 25;

        public const double MAX_STROKE = 7.5;
        public const double MIN_STROKE = 0.0;
        public const double DELTA_STROKE = 1.5;

        public const int DELTA_OVERLAY_HEIGHT = 40;
    }
}

using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.Utils;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    public sealed class LanguagePairRouterTests
    {
        private static TwoWaySetting ZhIdSetting() => new()
        {
            LanguageA = "zh-CN",
            LanguageB = "id-ID"
        };

        [Fact]
        public void Resolve_RoutesMandarinAndIndonesian_IncludingMalayAffinity()
        {
            var setting = ZhIdSetting();

            var zh = LanguagePairRouter.Resolve("你好，你叫什么名字？", "zh", SpeakerSide.None, setting);
            Assert.Equal(SpeakerSide.SpeakerA, zh.SpeakerSide);
            Assert.Equal("zh-CN", zh.SourceLanguage);
            Assert.Equal("id-ID", zh.TargetLanguage);

            var id = LanguagePairRouter.Resolve("Nama saya Hanif", "id", SpeakerSide.None, setting, zh.SpeakerSide);
            Assert.Equal(SpeakerSide.SpeakerB, id.SpeakerSide);
            Assert.Equal("id-ID", id.SourceLanguage);
            Assert.Equal("zh-CN", id.TargetLanguage);

            // Whisper often labels Indonesian as Malay ("ms"); affinity must still route to id-ID.
            var ms = LanguagePairRouter.Resolve("Selamat pagi semuanya", "ms", SpeakerSide.None, setting);
            Assert.Equal(SpeakerSide.SpeakerB, ms.SpeakerSide);
            Assert.Equal("id-ID", ms.SourceLanguage);
            Assert.Equal("zh-CN", ms.TargetLanguage);
        }

        [Fact]
        public void Resolve_AlternatesSpeaker_OnAmbiguousShortProperNoun()
        {
            var setting = new TwoWaySetting { LanguageA = "en-US", LanguageB = "id-ID" };

            var afterA = LanguagePairRouter.Resolve("Hanif", null, SpeakerSide.None, setting, SpeakerSide.SpeakerA);
            Assert.Equal(SpeakerSide.SpeakerB, afterA.SpeakerSide);
            Assert.Equal("id-ID", afterA.SourceLanguage);
            Assert.Equal("en-US", afterA.TargetLanguage);

            var afterB = LanguagePairRouter.Resolve("Hanif", null, SpeakerSide.None, setting, SpeakerSide.SpeakerB);
            Assert.Equal(SpeakerSide.SpeakerA, afterB.SpeakerSide);
            Assert.Equal("en-US", afterB.SourceLanguage);
            Assert.Equal("id-ID", afterB.TargetLanguage);
        }

        [Fact]
        public void Resolve_RespectsForcedOnlineChannelHints()
        {
            var setting = ZhIdSetting();

            var forcedA = LanguagePairRouter.Resolve("Halo", "id", SpeakerSide.SpeakerA, setting);
            Assert.Equal(SpeakerSide.SpeakerA, forcedA.SpeakerSide);
            Assert.Equal("zh-CN", forcedA.SourceLanguage);
            Assert.Equal("id-ID", forcedA.TargetLanguage);

            var forcedB = LanguagePairRouter.Resolve("你好", "zh", SpeakerSide.SpeakerB, setting);
            Assert.Equal(SpeakerSide.SpeakerB, forcedB.SpeakerSide);
            Assert.Equal("id-ID", forcedB.SourceLanguage);
            Assert.Equal("zh-CN", forcedB.TargetLanguage);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("...")]
        [InlineData("[BLANK_AUDIO]")]
        [InlineData("(music)")]
        [InlineData("♪♫")]
        public void IsIgnorableTranscript_FiltersHallucinationArtifacts(string text)
        {
            Assert.True(LanguagePairRouter.IsIgnorableTranscript(text));
        }

        [Fact]
        public void IsIgnorableTranscript_AllowsRealUtterances()
        {
            Assert.False(LanguagePairRouter.IsIgnorableTranscript("你好"));
            Assert.False(LanguagePairRouter.IsIgnorableTranscript("Nama saya Hanif"));
        }

        [Fact]
        public void IsOutOfPairHallucination_RejectsForeignScripts_OnlyWhenOutsideActivePair()
        {
            var idEn = new TwoWaySetting { LanguageA = "id-ID", LanguageB = "en-US" };
            var zhId = new TwoWaySetting { LanguageA = "zh-CN", LanguageB = "id-ID" };

            Assert.True(LanguagePairRouter.IsOutOfPairHallucination("一下就", idEn));
            Assert.True(LanguagePairRouter.IsOutOfPairHallucination("안녕하세요", idEn));
            Assert.False(LanguagePairRouter.IsOutOfPairHallucination("Tolong cepat sedikit", idEn));
            Assert.False(LanguagePairRouter.IsOutOfPairHallucination("一下就", zhId));

            // Latin-script 3rd languages (Tagalog/Italian/Spanish) detected outside EN <-> ID must be rejected.
            Assert.True(LanguagePairRouter.IsOutOfPairHallucination("Iyan asi yung lang yung pala mo.", "tagalog", idEn));
            Assert.True(LanguagePairRouter.IsOutOfPairHallucination("e dice le itte", "italian", idEn));
            Assert.True(LanguagePairRouter.IsOutOfPairHallucination("O sea que el mes", "spanish", idEn));
            Assert.False(LanguagePairRouter.IsOutOfPairHallucination("and so, yeah.", "english", idEn));
            Assert.False(LanguagePairRouter.IsOutOfPairHallucination("Selamat pagi", "malay", idEn));
        }

        [Fact]
        public void SelectBestPairLanguage_PicksWinningPairMember_FromWhisperProbabilities()
        {
            var enId = new TwoWaySetting { LanguageA = "en-US", LanguageB = "id-ID" };
            var probs = new Dictionary<string, double>
            {
                ["it"] = 0.42,
                ["es"] = 0.25,
                ["en"] = 0.05,
                ["id"] = 0.09,
                ["ms"] = 0.07
            };

            Assert.False(LanguagePairRouter.IsLanguageInPair("italian", enId));
            Assert.False(LanguagePairRouter.IsLanguageInPair("tagalog", enId));
            Assert.True(LanguagePairRouter.IsLanguageInPair("english", enId));
            Assert.True(LanguagePairRouter.IsLanguageInPair("indonesian", enId));

            string? winner = LanguagePairRouter.SelectBestPairLanguage(probs, enId, out double pairSum);
            Assert.Equal("id", winner);
            Assert.Equal(0.21, pairSum, 3);
        }
    }
}

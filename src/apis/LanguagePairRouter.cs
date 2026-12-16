using System.Text.RegularExpressions;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.apis
{
    public readonly record struct LanguageRouteResult(
        SpeakerSide SpeakerSide,
        string SourceLanguage,
        string TargetLanguage);

    public static class LanguagePairRouter
    {
        private static readonly Regex HallucinationArtifactRegex = new(
            @"^[\s\.\,\!\?\-\—\…\(\)\[\]\{\}♪♫\*]+$|^(\[|\()?(blank[_\s]?audio|silence|music|applause|laughter|inaudible|no speech)(\]|\))?\.?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly HashSet<string> IndonesianAffinity = new(StringComparer.OrdinalIgnoreCase)
        {
            "id", "ind", "indonesian", "ms", "msa", "malay", "jv", "jw", "su"
        };

        private static readonly HashSet<string> ChineseAffinity = new(StringComparer.OrdinalIgnoreCase)
        {
            "zh", "zho", "cmn", "yue", "wuu", "chinese", "mandarin", "cantonese"
        };

        // whisper-server.exe verbose_json emits full English language names ("english", "italian", "tagalog").
        private static readonly Dictionary<string, string> FullLanguageNameToIso = new(StringComparer.OrdinalIgnoreCase)
        {
            ["english"] = "en",
            ["indonesian"] = "id",
            ["malay"] = "ms",
            ["chinese"] = "zh",
            ["mandarin"] = "zh",
            ["cantonese"] = "yue",
            ["japanese"] = "ja",
            ["korean"] = "ko",
            ["french"] = "fr",
            ["german"] = "de",
            ["spanish"] = "es",
            ["italian"] = "it",
            ["portuguese"] = "pt",
            ["russian"] = "ru",
            ["arabic"] = "ar",
            ["thai"] = "th",
            ["vietnamese"] = "vi",
            ["turkish"] = "tr",
            ["dutch"] = "nl",
            ["polish"] = "pl",
            ["tagalog"] = "tl",
            ["filipino"] = "tl",
            ["javanese"] = "jv",
            ["sundanese"] = "su",
            ["hindi"] = "hi",
            ["nynorsk"] = "nn",
            ["norwegian"] = "no",
            ["swedish"] = "sv",
            ["finnish"] = "fi",
            ["welsh"] = "cy",
            ["latin"] = "la"
        };

        public static bool IsIgnorableTranscript(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return true;

            string trimmed = text.Trim();
            if (trimmed.Length == 0)
                return true;

            return HallucinationArtifactRegex.IsMatch(trimmed);
        }

        public static bool IsLanguageInPair(string? detectedLanguage, TwoWaySetting setting)
        {
            string detected = ExtractPrimarySubtag(detectedLanguage) ?? string.Empty;
            if (string.IsNullOrEmpty(detected))
                return true;

            string primaryA = ExtractPrimarySubtag(setting.LanguageA) ?? string.Empty;
            string primaryB = ExtractPrimarySubtag(setting.LanguageB) ?? string.Empty;
            return MatchesLanguagePrimary(detected, primaryA) || MatchesLanguagePrimary(detected, primaryB);
        }

        public static string? SelectBestPairLanguage(
            IReadOnlyDictionary<string, double>? probabilities,
            TwoWaySetting setting,
            out double pairProbSum)
        {
            pairProbSum = 0.0;
            if (probabilities == null || probabilities.Count == 0)
                return null;

            string primaryA = ExtractPrimarySubtag(setting.LanguageA) ?? string.Empty;
            string primaryB = ExtractPrimarySubtag(setting.LanguageB) ?? string.Empty;
            if (string.IsNullOrEmpty(primaryA) || string.IsNullOrEmpty(primaryB))
                return null;

            double probA = SumMatchingLanguageProbability(probabilities, primaryA);
            double probB = SumMatchingLanguageProbability(probabilities, primaryB);
            pairProbSum = probA + probB;
            if (pairProbSum <= 0.0)
                return null;

            return probA >= probB ? primaryA : primaryB;
        }

        public static bool IsOutOfPairHallucination(string? transcript, TwoWaySetting setting) =>
            IsOutOfPairHallucination(transcript, null, setting);

        public static bool IsOutOfPairHallucination(string? transcript, string? detectedLanguage, TwoWaySetting setting)
        {
            if (string.IsNullOrWhiteSpace(transcript))
                return true;

            if (!string.IsNullOrWhiteSpace(detectedLanguage) && !IsLanguageInPair(detectedLanguage, setting))
                return true;

            string primaryA = ExtractPrimarySubtag(setting.LanguageA) ?? string.Empty;
            string primaryB = ExtractPrimarySubtag(setting.LanguageB) ?? string.Empty;
            var (cjk, kana, hangul, arabic, cyrillic, latin) = CountScripts(transcript);
            int total = cjk + kana + hangul + arabic + cyrillic + latin;
            if (total == 0)
                return true;

            bool pairAllowsCjk = primaryA is "zh" or "ja" || primaryB is "zh" or "ja";
            if (!pairAllowsCjk && (double)(cjk + kana) / total >= 0.5)
                return true;

            bool pairAllowsHangul = primaryA == "ko" || primaryB == "ko";
            if (!pairAllowsHangul && (double)hangul / total >= 0.5)
                return true;

            bool pairAllowsArabic = primaryA == "ar" || primaryB == "ar";
            if (!pairAllowsArabic && (double)arabic / total >= 0.5)
                return true;

            bool pairAllowsCyrillic = primaryA == "ru" || primaryB == "ru";
            if (!pairAllowsCyrillic && (double)cyrillic / total >= 0.5)
                return true;

            return false;
        }

        private static bool MatchesLanguagePrimary(string detectedPrimary, string targetPrimary)
        {
            if (string.IsNullOrEmpty(detectedPrimary) || string.IsNullOrEmpty(targetPrimary))
                return false;
            if (detectedPrimary.Equals(targetPrimary, StringComparison.OrdinalIgnoreCase))
                return true;
            if (targetPrimary == "zh" && ChineseAffinity.Contains(detectedPrimary))
                return true;
            if (targetPrimary == "id" && IndonesianAffinity.Contains(detectedPrimary))
                return true;
            return false;
        }

        private static double SumMatchingLanguageProbability(
            IReadOnlyDictionary<string, double> probabilities, string targetPrimary)
        {
            double sum = 0.0;
            foreach (var kv in probabilities)
            {
                string keyPrimary = ExtractPrimarySubtag(kv.Key) ?? string.Empty;
                if (MatchesLanguagePrimary(keyPrimary, targetPrimary))
                    sum += Math.Max(0.0, kv.Value);
            }
            return sum;
        }

        public static string? GetForcedSttLanguage(SpeakerSide channelHint, TwoWaySetting setting)
        {
            string? tag = channelHint switch
            {
                SpeakerSide.SpeakerA => setting.LanguageA,
                SpeakerSide.SpeakerB => setting.LanguageB,
                _ => null
            };
            return ExtractPrimarySubtag(tag);
        }

        public static LanguageRouteResult Resolve(
            string transcript,
            string? detectedLanguage,
            SpeakerSide channelHint,
            TwoWaySetting setting,
            SpeakerSide lastSpeakerSide = SpeakerSide.None)
        {
            string langA = string.IsNullOrWhiteSpace(setting.LanguageA)
                ? TwoWaySetting.DefaultLanguageA
                : setting.LanguageA.Trim();
            string langB = string.IsNullOrWhiteSpace(setting.LanguageB)
                ? TwoWaySetting.DefaultLanguageB
                : setting.LanguageB.Trim();

            // Online meeting topology locks direction deterministically by audio channel.
            if (channelHint == SpeakerSide.SpeakerA)
                return new LanguageRouteResult(SpeakerSide.SpeakerA, langA, langB);
            if (channelHint == SpeakerSide.SpeakerB)
                return new LanguageRouteResult(SpeakerSide.SpeakerB, langB, langA);

            int scoreA = ScoreLanguageMatch(transcript, detectedLanguage, langA);
            int scoreB = ScoreLanguageMatch(transcript, detectedLanguage, langB);

            if (scoreA > scoreB)
                return new LanguageRouteResult(SpeakerSide.SpeakerA, langA, langB);
            if (scoreB > scoreA)
                return new LanguageRouteResult(SpeakerSide.SpeakerB, langB, langA);

            // Tie-breaker for ambiguous short replies (e.g. a proper name like "Hanif"):
            // alternate from the previous speaker so back-and-forth dialogue stays natural.
            if (lastSpeakerSide == SpeakerSide.SpeakerA)
                return new LanguageRouteResult(SpeakerSide.SpeakerB, langB, langA);
            if (lastSpeakerSide == SpeakerSide.SpeakerB)
                return new LanguageRouteResult(SpeakerSide.SpeakerA, langA, langB);

            return new LanguageRouteResult(SpeakerSide.SpeakerA, langA, langB);
        }

        public static string? ExtractPrimarySubtag(string? bcp47Tag)
        {
            if (string.IsNullOrWhiteSpace(bcp47Tag))
                return null;

            string trimmed = bcp47Tag.Trim();
            if (FullLanguageNameToIso.TryGetValue(trimmed, out string? mapped))
                return mapped;

            int sep = trimmed.IndexOfAny(['-', '_']);
            string primary = (sep > 0 ? trimmed.Substring(0, sep) : trimmed).ToLowerInvariant();
            return FullLanguageNameToIso.TryGetValue(primary, out string? mappedPrimary)
                ? mappedPrimary
                : primary;
        }

        private static int ScoreLanguageMatch(string transcript, string? detectedLanguage, string candidateTag)
        {
            int score = 0;
            string candidatePrimary = ExtractPrimarySubtag(candidateTag) ?? string.Empty;
            string detectedTrim = (detectedLanguage ?? string.Empty).Trim();
            string detectedPrimary = ExtractPrimarySubtag(detectedTrim) ?? string.Empty;

            if (!string.IsNullOrEmpty(detectedTrim))
            {
                if (detectedTrim.Equals(candidateTag, StringComparison.OrdinalIgnoreCase))
                    score += 100;
                else if (detectedPrimary.Equals(candidatePrimary, StringComparison.OrdinalIgnoreCase))
                    score += 80;
                else if (candidatePrimary == "zh" && ChineseAffinity.Contains(detectedPrimary))
                    score += 75;
                else if (candidatePrimary == "id" && IndonesianAffinity.Contains(detectedPrimary))
                    score += 65;
            }

            // Script-based evidence strongly disambiguates pairs like zh-CN <-> id-ID / en-US.
            var (cjkCount, kanaCount, hangulCount, arabicCount, cyrillicCount, latinCount) = CountScripts(transcript);
            int totalLetters = cjkCount + kanaCount + hangulCount + arabicCount + cyrillicCount + latinCount;
            if (totalLetters > 0)
            {
                double cjkRatio = (double)cjkCount / totalLetters;
                double latinRatio = (double)latinCount / totalLetters;

                if (candidatePrimary == "zh")
                {
                    if (cjkCount > 0 && kanaCount == 0)
                        score += cjkRatio >= 0.3 ? 120 : 60;
                    else if (latinRatio >= 0.85)
                        score -= 40;
                }
                else if (candidatePrimary == "ja")
                {
                    if (kanaCount > 0)
                        score += 120;
                    else if (cjkCount > 0)
                        score += 40;
                }
                else if (candidatePrimary == "ko" && hangulCount > 0)
                    score += 120;
                else if (candidatePrimary == "ar" && arabicCount > 0)
                    score += 120;
                else if (candidatePrimary == "ru" && cyrillicCount > 0)
                    score += 120;
                else if (IsLatinScriptLanguage(candidatePrimary))
                {
                    if (latinRatio >= 0.6)
                        score += 55;
                    else if (cjkRatio >= 0.5)
                        score -= 40;
                }
            }

            return score;
        }

        private static bool IsLatinScriptLanguage(string primary) =>
            primary is "id" or "en" or "es" or "fr" or "de" or "pt" or "tr" or "ms" or "vi" or "nl" or "it";

        private static (int Cjk, int Kana, int Hangul, int Arabic, int Cyrillic, int Latin) CountScripts(string text)
        {
            int cjk = 0, kana = 0, hangul = 0, arabic = 0, cyrillic = 0, latin = 0;
            foreach (char ch in text)
            {
                if (ch is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF')
                    cjk++;
                else if (ch is >= '\u3040' and <= '\u30FF')
                    kana++;
                else if (ch is >= '\uAC00' and <= '\uD7AF')
                    hangul++;
                else if (ch is >= '\u0600' and <= '\u06FF')
                    arabic++;
                else if (ch is >= '\u0400' and <= '\u04FF')
                    cyrillic++;
                else if (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '\u00C0' and <= '\u024F')
                    latin++;
            }
            return (cjk, kana, hangul, arabic, cyrillic, latin);
        }
    }
}

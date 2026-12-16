using System.IO;
using System.Text.Json;
using LiveCaptionsTranslator.apis;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using LiveCaptionsTranslator.Utils;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
    [Collection("SQLiteSequential")]
    public sealed class SettingAndSecretTests
    {
        [Fact]
        public void SecretProtector_RoundTripsPlaintext_AndHandlesCorruptedCiphertext()
        {
            const string raw = "sk-test-secret-key-9876543210";

            string encrypted = SecretProtector.Protect(raw);
            Assert.StartsWith("dpapi:", encrypted, StringComparison.Ordinal);
            Assert.DoesNotContain(raw, encrypted, StringComparison.Ordinal);
            Assert.Equal(raw, SecretProtector.Unprotect(encrypted));

            // Already-protected values must remain idempotent.
            Assert.Equal(encrypted, SecretProtector.Protect(encrypted));

            // Plaintext legacy values read back as-is.
            Assert.Equal(raw, SecretProtector.Unprotect(raw));

            // Invalid/foreign DPAPI ciphertext degrades safely to empty string without throwing.
            Assert.Equal(string.Empty, SecretProtector.Unprotect("dpapi:not-valid-base64!!!"));
            Assert.Equal(string.Empty, SecretProtector.Unprotect("dpapi:" + Convert.ToBase64String([1, 2, 3, 4])));
            Assert.Equal(string.Empty, SecretProtector.Protect(string.Empty));
            Assert.Equal(string.Empty, SecretProtector.Unprotect(null));
        }

        [Fact]
        public void Setting_EncryptsApiKeysOnDisk_AndMigratesLegacySettingJson()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_setting_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string legacyPath = Path.Combine(tempDir, "legacy.json");
                string legacyJson = """
                    {
                      "ApiName": "Google",
                      "TargetLanguage": "id-ID",
                      "Configs": {
                        "Google": [{}],
                        "Google2": [{}],
                        "OpenAI": [{ "ApiKey": "sk-legacy-plain-123", "ApiUrl": "https://api.example.test/v1/chat/completions" }],
                        "OpenRouter": [{ "ApiKey": "sk-or-legacy-456" }]
                      }
                    }
                    """;
                File.WriteAllText(legacyPath, legacyJson);

                Setting loaded = Setting.Load(legacyPath);

                // Legacy Google2 {} gets safe default ApiUrl & ApiKey; OpenRouter gets default ApiUrl.
                var google2 = Assert.IsType<Google2Config>(loaded.Configs["Google2"][0]);
                Assert.Equal(Google2Config.DefaultApiUrl, google2.ApiUrl);
                Assert.Equal(Google2Config.DefaultApiKey, google2.ApiKey);

                var openRouter = Assert.IsType<OpenRouterConfig>(loaded.Configs["OpenRouter"][0]);
                Assert.Equal(OpenRouterConfig.DefaultApiUrl, openRouter.ApiUrl);
                Assert.Equal("sk-or-legacy-456", openRouter.ApiKey);

                var openAi = Assert.IsType<OpenAIConfig>(loaded.Configs["OpenAI"][0]);
                Assert.Equal("sk-legacy-plain-123", openAi.ApiKey);

                // TwoWay secrets also encrypt on save and decrypt transparently on reload.
                loaded.TwoWay.GeminiApiKey = "AIza-fake-gemini-key";
                loaded.TwoWay.SttApiKey = "gsk_fake_groq_key";

                string savedPath = Path.Combine(tempDir, "saved.json");
                loaded.Save(savedPath);

                Assert.False(File.Exists(savedPath + ".tmp"));
                string diskJson = File.ReadAllText(savedPath);
                Assert.DoesNotContain("sk-legacy-plain-123", diskJson, StringComparison.Ordinal);
                Assert.DoesNotContain("AIza-fake-gemini-key", diskJson, StringComparison.Ordinal);
                Assert.DoesNotContain("gsk_fake_groq_key", diskJson, StringComparison.Ordinal);
                Assert.Contains("dpapi:", diskJson, StringComparison.Ordinal);

                Setting reloaded = Setting.Load(savedPath);
                Assert.Equal("sk-legacy-plain-123", Assert.IsType<OpenAIConfig>(reloaded.Configs["OpenAI"][0]).ApiKey);
                Assert.Equal("AIza-fake-gemini-key", reloaded.TwoWay.GeminiApiKey);
                Assert.Equal("gsk_fake_groq_key", reloaded.TwoWay.SttApiKey);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void TwoWaySetting_ClampsParameters_AndMigratesLegacyWhisperUrl()
        {
            var tw = new TwoWaySetting
            {
                VadSensitivity = 5.0,
                SilencePauseMs = 10,
                MinUtteranceMs = 9999,
                MaxUtteranceSeconds = 1,
                PreRollMs = -100,
                ContextTurns = 99,
                LocalWhisperThreads = 99,
                LocalWhisperStartupTimeoutSeconds = 9999,
                LocalWhisperServerUrl = "https://github.com/ggml-org/whisper.cpp/releases/latest/download/whisper-bin-x64.zip"
            };
            tw.NormalizeDefaults();

            Assert.InRange(tw.VadSensitivity, 0.001, 0.5);
            Assert.InRange(tw.SilencePauseMs, 200, 3000);
            Assert.InRange(tw.MinUtteranceMs, 100, 2000);
            Assert.InRange(tw.MaxUtteranceSeconds, 3, 60);
            Assert.InRange(tw.PreRollMs, 0, 1000);
            Assert.InRange(tw.ContextTurns, 0, 20);
            Assert.Equal(32, tw.LocalWhisperThreads);
            Assert.Equal(600, tw.LocalWhisperStartupTimeoutSeconds);
            tw.LocalWhisperThreads = 0;
            Assert.InRange(tw.ResolveLocalWhisperThreads(), 4, 12);
            Assert.Equal(TwoWaySetting.DefaultLocalWhisperServerUrl, tw.LocalWhisperServerUrl);
        }

        [Fact]
        public void TranslateAPIConfig_SupportsIndonesianInAllSixDictionaries()
        {
            Assert.True(TranslateAPIConfig.SupportedLanguages.ContainsKey("id-ID"));
            Assert.Equal("ID", DeepLConfig.SupportedLanguages["id-ID"]);
            Assert.Equal("id", YoudaoConfig.SupportedLanguages["id-ID"]);
            Assert.Equal("id", MTranServerConfig.SupportedLanguages["id-ID"]);
            Assert.Equal("id", BaiduConfig.SupportedLanguages["id-ID"]);
            Assert.Equal("id", LibreTranslateConfig.SupportedLanguages["id-ID"]);

            Assert.Equal("id-ID", TranslateAPIConfig.GetSupportedLanguages(new TranslateAPIConfig())["id-ID"]);
            Assert.Equal("ID", TranslateAPIConfig.GetSupportedLanguages(new DeepLConfig())["id-ID"]);
            Assert.Equal("id", TranslateAPIConfig.GetSupportedLanguages(new YoudaoConfig())["id-ID"]);
            Assert.True(TranslateAPIConfig.GetSupportedLanguages(null).ContainsKey("id-ID"));
        }

        [Fact]
        public void ProtectedSecretConverter_HandlesJsonRoundTrip()
        {
            var payload = new SecretHolder { ApiKey = "secret-value-42" };
            string json = JsonSerializer.Serialize(payload);
            Assert.DoesNotContain("secret-value-42", json, StringComparison.Ordinal);

            var parsed = JsonSerializer.Deserialize<SecretHolder>(json);
            Assert.NotNull(parsed);
            Assert.Equal("secret-value-42", parsed!.ApiKey);
        }

        [Fact]
        public void Setting_Load_RecoversWithBackup_WhenJsonIsCorrupted()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_corrupt_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string badPath = Path.Combine(tempDir, "setting.json");
                File.WriteAllText(badPath, "{ \"ApiName\": \"Google\", BROKEN JSON <<<");

                Setting recovered = Setting.Load(badPath);
                Assert.NotNull(recovered);
                Assert.NotNull(recovered.TwoWay);
                Assert.True(recovered.Configs.ContainsKey("Google"));
                Assert.NotEmpty(Directory.GetFiles(tempDir, "setting.json.corrupt.*.bak"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void AppError_FormatUserMessage_TranslatesAudioAndNetworkErrors()
        {
            var unplugged = new System.Runtime.InteropServices.COMException("device gone", unchecked((int)0x88890004));
            Assert.Contains("disconnected", AppError.FormatUserMessage(unplugged), StringComparison.OrdinalIgnoreCase);

            var timeout = new TimeoutException("15s elapsed");
            Assert.Contains("timed out", AppError.FormatUserMessage(timeout), StringComparison.OrdinalIgnoreCase);

            var http = new System.Net.Http.HttpRequestException("rate limited", null, System.Net.HttpStatusCode.TooManyRequests);
            Assert.Contains("HTTP 429", AppError.FormatUserMessage(http), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SyncTwoWayLanguagesFromOneWay_InheritsPair_AndPreventsIdenticalLanguages()
        {
            var setting = new Setting { TargetLanguage = "id-ID" };
            Translator.SyncTwoWayLanguagesFromOneWay(setting, "en-US");
            Assert.Equal("en-US", setting.TwoWay.LanguageA);
            Assert.Equal("id-ID", setting.TwoWay.LanguageB);

            // Identical 1-Way source & target must not create an A <-> A pair.
            setting.TargetLanguage = "en-US";
            setting.TwoWay.LanguageB = "en-US";
            Translator.SyncTwoWayLanguagesFromOneWay(setting, "en-US");
            Assert.Equal("en-US", setting.TwoWay.LanguageA);
            Assert.NotEqual(setting.TwoWay.LanguageA, setting.TwoWay.LanguageB);
        }

        [Fact]
        public void DirectionCycle_SlotAutoSwap_AndSpeechPackFallbackDetection_WorkConsistently()
        {
            // Direct click cycle: A -> B  ==>  A <- B  ==>  A <-> B  ==>  A -> B.
            Assert.Equal(Utils.TranslationDirectionMode.OneWayReversed,
                Translator.NextDirectionMode(Utils.TranslationDirectionMode.OneWayForward));
            Assert.Equal(Utils.TranslationDirectionMode.TwoWay,
                Translator.NextDirectionMode(Utils.TranslationDirectionMode.OneWayReversed));
            Assert.Equal(Utils.TranslationDirectionMode.OneWayForward,
                Translator.NextDirectionMode(Utils.TranslationDirectionMode.TwoWay));

            // Slot update auto-swaps instead of creating an identical A <-> A pair.
            var tw = new TwoWaySetting { LanguageA = "en-US", LanguageB = "id-ID" };
            var swappedLeft = Translator.ResolveSlotUpdate(tw, isLeftA: true, "id-ID");
            Assert.Equal(("id-ID", "en-US"), swappedLeft);

            var swappedRight = Translator.ResolveSlotUpdate(tw, isLeftA: false, "en-US");
            Assert.Equal(("id-ID", "en-US"), swappedRight);

            var normalRight = Translator.ResolveSlotUpdate(tw, isLeftA: false, "zh-CN");
            Assert.Equal(("en-US", "zh-CN"), normalRight);

            // Speech pack fallback detection for 1-Way spoken language.
            string[] installed = ["en-US", "zh-CN"];
            Assert.False(Translator.NeedsSttFallbackForSpokenLanguage("en-US", installed));
            Assert.False(Translator.NeedsSttFallbackForSpokenLanguage("zh-CN", installed));
            Assert.True(Translator.NeedsSttFallbackForSpokenLanguage("id-ID", installed));
            Assert.True(Translator.NeedsSttFallbackForSpokenLanguage("ja-JP", installed));
        }

        [Fact]
        public void AppError_AppendToLogPath_RotatesToPrevLogWhenSizeLimitReached()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_log_rot_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string logPath = Path.Combine(tempDir, "error.log");
                string prevPath = Path.Combine(tempDir, "error.prev.log");

                AppError.AppendToLogPath(logPath, new string('A', 60) + "\n", maxBytes: 50);
                Assert.True(File.Exists(logPath));
                Assert.False(File.Exists(prevPath));

                // Next write triggers rotation because current file length (61) >= 50.
                AppError.AppendToLogPath(logPath, "SECOND_ENTRY\n", maxBytes: 50);
                Assert.True(File.Exists(prevPath));
                Assert.Contains("AAAA", File.ReadAllText(prevPath), StringComparison.Ordinal);
                Assert.Equal("SECOND_ENTRY\n", File.ReadAllText(logPath));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public async Task Caption_Contexts_AreThreadSafeUnderConcurrentWritesClearsAndReads()
        {
            var caption = Caption.GetInstance();
            caption.ClearContexts();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            Task writer = Task.Run(() =>
            {
                for (int i = 0; i < 400 && !cts.IsCancellationRequested; i++)
                {
                    caption.AddContext(new TranslationHistoryEntry
                    {
                        Timestamp = "12:00",
                        TimestampFull = "2026-12-16 12:00:00",
                        SourceText = $"Hello {i}.",
                        TranslatedText = $"Halo {i}.",
                        TargetLanguage = "id-ID",
                        ApiUsed = "Google"
                    });
                    if (i % 25 == 0)
                        caption.ClearContexts();
                }
            });

            Task reader = Task.Run(() =>
            {
                for (int i = 0; i < 400 && !cts.IsCancellationRequested; i++)
                {
                    var list = caption.GetPreviousContexts(5).ToList();
                    _ = caption.GetPreviousText(3, TextType.Caption);
                    Assert.True(list.Count <= Caption.MAX_CONTEXTS);
                }
            });

            await Task.WhenAll(writer, reader);
            caption.ClearContexts();
        }

        [Fact]
        public void TwoWayCloudClient_ParseGeminiTurnResponse_StripsCodeFences_HandlesSilenceAndChannelHints()
        {
            var twoWay = new TwoWaySetting { LanguageA = "zh-CN", LanguageB = "id-ID" };

            string fencedApiJson = """
                {
                  "candidates": [{
                    "content": {
                      "parts": [{
                        "text": "```json\n{\"lang\":\"zh-CN\",\"source\":\"你好，你叫什么名字？\",\"translation\":\"Halo, siapa namamu?\"}\n```"
                      }]
                    }
                  }]
                }
                """;

            var turn = TwoWayCloudClient.ParseGeminiTurnResponse(
                fencedApiJson, SpeakerSide.None, twoWay, SpeakerSide.None);
            Assert.NotNull(turn);
            Assert.Equal(SpeakerSide.SpeakerA, turn!.SpeakerSide);
            Assert.Equal("zh-CN", turn.SourceLanguage);
            Assert.Equal("id-ID", turn.TargetLanguage);
            Assert.Equal("Halo, siapa namamu?", turn.TranslatedText);

            // Online channel hint overrides detection deterministically.
            var forcedB = TwoWayCloudClient.ParseGeminiTurnResponse(
                fencedApiJson, SpeakerSide.SpeakerB, twoWay, SpeakerSide.SpeakerA);
            Assert.NotNull(forcedB);
            Assert.Equal(SpeakerSide.SpeakerB, forcedB!.SpeakerSide);
            Assert.Equal("id-ID", forcedB.SourceLanguage);
            Assert.Equal("zh-CN", forcedB.TargetLanguage);

            // Empty/silence payload returns null cleanly.
            string silenceJson = """
                {
                  "candidates": [{
                    "content": { "parts": [{ "text": "{\"lang\":\"\",\"source\":\"\",\"translation\":\"\"}" }] }
                  }]
                }
                """;
            Assert.Null(TwoWayCloudClient.ParseGeminiTurnResponse(silenceJson, SpeakerSide.None, twoWay, SpeakerSide.None));

            // Malformed inner JSON throws JsonException clearly.
            string badInnerJson = """
                {
                  "candidates": [{
                    "content": { "parts": [{ "text": "NOT VALID JSON {{" }] }
                  }]
                }
                """;
            Assert.ThrowsAny<JsonException>(() =>
                TwoWayCloudClient.ParseGeminiTurnResponse(badInnerJson, SpeakerSide.None, twoWay, SpeakerSide.None));
        }

        [Fact]
        public void Caption_SessionFeed_PreviewToFinal_ErrorIsolation_AndDiscardWorkCleanly()
        {
            var caption = Caption.GetInstance();
            caption.ClearSessionFeed();

            // 1. Interim preview ("…") enters SessionFeed as interim without polluting dialogue context.
            caption.UpsertSessionEntry("Hello", "…", isOverwrite: false, isFinal: false,
                SpeakerSide.SpeakerA, "en-US", "id-ID");
            Assert.Single(caption.SessionFeed);
            Assert.True(caption.SessionFeed[0].IsInterim);
            Assert.Equal(string.Empty, caption.LatestSessionTranslation);
            Assert.Equal(string.Empty, caption.GetBidirectionalContextSummary(4));

            // 2. Final overwrite replaces interim cleanly and populates dialogue context.
            caption.UpsertSessionEntry("Hello", "[120 ms] Halo", isOverwrite: true, isFinal: true,
                SpeakerSide.SpeakerA, "en-US", "id-ID");
            Assert.Single(caption.SessionFeed);
            Assert.False(caption.SessionFeed[0].IsInterim);
            Assert.Equal("Halo", caption.SessionFeed[0].TranslatedText);
            Assert.Equal("Halo", caption.LatestSessionTranslation);
            Assert.Contains("Halo", caption.GetBidirectionalContextSummary(4), StringComparison.Ordinal);

            // 3. Technical errors never enter SessionFeed; they route strictly to OperatorAlertMessage.
            caption.UpsertSessionEntry("Hi", "[ERROR] HTTP 429", isOverwrite: false, isFinal: true);
            Assert.Single(caption.SessionFeed);
            Assert.Equal("[ERROR] HTTP 429", caption.OperatorAlertMessage);

            // 4. Failed interim preview is discarded cleanly and previous entry becomes active again.
            caption.UpsertSessionEntry("Next", "…", isOverwrite: false, isFinal: false,
                SpeakerSide.SpeakerB, "id-ID", "en-US");
            Assert.Equal(2, caption.SessionFeed.Count);
            Assert.False(caption.SessionFeed[0].IsActive);
            caption.DiscardLastInterimEntry();
            Assert.Single(caption.SessionFeed);
            Assert.True(caption.SessionFeed[0].IsActive);

            caption.ClearSessionFeed();
        }

        [Fact]
        public void TextUtil_ReplaceNewlines_HandlesConsecutiveNewlines_AndShortenDisplaySentenceTruncatesCleanly()
        {
            // Consecutive and leading/trailing newlines must never throw IndexOutOfRangeException.
            Assert.Equal("Hello—World", TextUtil.ReplaceNewlines("\nHello\n\nWorld\n", TextUtil.MEDIUM_THRESHOLD));
            Assert.Equal("Single line", TextUtil.ReplaceNewlines("Single line", TextUtil.MEDIUM_THRESHOLD));

            string longSentence = "First clause is quite long, second clause continues here. Final short part.";
            string shortened = TextUtil.ShortenDisplaySentence(longSentence, 45);
            Assert.True(System.Text.Encoding.UTF8.GetByteCount(shortened) < 45);
            Assert.EndsWith("Final short part.", shortened, StringComparison.Ordinal);
        }

        [Fact]
        public void TranslateAPI_BuildChatMessages_PreservesChronologicalContextOrder()
        {
            var setting = Translator.Setting!;
            var caption = Caption.GetInstance();
            bool prevContextAware = setting.ContextAware;
            int prevNumContexts = setting.NumContexts;

            try
            {
                caption.ClearContexts();
                setting.ContextAware = true;
                setting.NumContexts = 3;

                caption.AddContext(new TranslationHistoryEntry
                {
                    Timestamp = "12:01",
                    TimestampFull = "2026-12-16 12:01:00",
                    SourceText = "First sentence",
                    TranslatedText = "[ 120 ms] Kalimat pertama",
                    TargetLanguage = "id-ID",
                    ApiUsed = "OpenAI"
                });
                caption.AddContext(new TranslationHistoryEntry
                {
                    Timestamp = "12:02",
                    TimestampFull = "2026-12-16 12:02:00",
                    SourceText = "Second sentence",
                    TranslatedText = "Kalimat kedua",
                    TargetLanguage = "id-ID",
                    ApiUsed = "OpenAI"
                });

                var messages = TranslateAPI.BuildChatMessages("Third sentence", "id-ID");
                Assert.Equal(6, messages.Count);
                Assert.Equal("system", messages[0].role);
                Assert.Equal("🔤 First sentence 🔤", messages[1].content);
                Assert.Equal("Kalimat pertama", messages[2].content);
                Assert.Equal("🔤 Second sentence 🔤", messages[3].content);
                Assert.Equal("Kalimat kedua", messages[4].content);
                Assert.Equal("🔤 Third sentence 🔤", messages[5].content);
            }
            finally
            {
                setting.ContextAware = prevContextAware;
                setting.NumContexts = prevNumContexts;
                caption.ClearContexts();
            }
        }

        [Fact]
        public void Translator_SetPaused_AndClearContexts_KeepOneWayAndTwoWayConsistent()
        {
            var caption = Caption.GetInstance();
            try
            {
                caption.ClearSessionFeed();
                caption.UpsertSessionEntry("你好", "Halo", isOverwrite: false, isFinal: true,
                    SpeakerSide.SpeakerA, "zh-CN", "id-ID");
                Assert.NotEmpty(caption.GetBidirectionalContextSummary(4));

                Translator.SetPaused(true);
                Assert.True(Translator.LogOnlyFlag);
                Assert.Equal(TranslatorStatus.Paused, caption.CurrentStatus);
                Assert.Equal("[Paused]", caption.DisplayTranslatedCaption);
                // Pausing resets both 1-Way and 2-Way dialogue context cleanly.
                Assert.Equal(string.Empty, caption.GetBidirectionalContextSummary(4));

                Translator.SetPaused(false);
                Assert.False(Translator.LogOnlyFlag);
                // Stay-Active invariant: resuming restores the last session translation instead of leaving "[Paused]".
                Assert.Equal("Halo", caption.DisplayTranslatedCaption);
            }
            finally
            {
                Translator.SetPaused(false);
                caption.ClearSessionFeed();
            }
        }

        [Fact]
        public void Setting_Load_ProtectsOriginalFile_WhenLockedDuringRead()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"lct_lock_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string configPath = Path.Combine(tempDir, "setting.json");
                string originalContent = """
                    {
                      "ApiName": "OpenAI",
                      "Prompt": "CUSTOM_POWER_USER_PROMPT_DO_NOT_LOSE"
                    }
                    """;
                File.WriteAllText(configPath, originalContent);

                Setting fallback;
                using (var exclusiveLock = new FileStream(configPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    fallback = Setting.Load(configPath);
                    Assert.True(fallback.HasUnbackedUpLoadFailure);
                }

                // Even after the external lock is released, saving the fallback session must NOT overwrite user's config.
                fallback.Save(configPath);
                string afterSave = File.ReadAllText(configPath);
                Assert.Contains("CUSTOM_POWER_USER_PROMPT_DO_NOT_LOSE", afterSave, StringComparison.Ordinal);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void RegexPatterns_NoticePrefix_DoesNotEatInnerBrackets()
        {
            const string sample = "[ 120 ms] Dia bilang [tertawa] lalu pergi";
            Assert.Equal("Dia bilang [tertawa] lalu pergi", RegexPatterns.NoticePrefix().Replace(sample, string.Empty));

            var match = RegexPatterns.NoticePrefixAndTranslation().Match(sample);
            Assert.True(match.Success);
            Assert.Equal("[ 120 ms]", match.Groups[1].Value.Trim());
            Assert.Equal("Dia bilang [tertawa] lalu pergi", match.Groups[2].Value.Trim());

            const string multiline = "[  85 ms] Baris satu [catatan]\nBaris dua";
            var multiMatch = RegexPatterns.NoticePrefixAndTranslation().Match(multiline);
            Assert.True(multiMatch.Success);
            Assert.Equal("Baris satu [catatan]\nBaris dua", multiMatch.Groups[2].Value.Trim());
        }

        [Fact]
        public void WindowHandler_IsWithinVirtualScreen_SupportsSecondaryAndNegativeMonitors()
        {
            // Dual-monitor virtual desktop spanning [-1920..3840] x [0..2160]
            Assert.True(WindowHandler.IsWithinVirtualScreen(new System.Windows.Rect(0, 0, 680, 480), -1920, 0, 5760, 2160));
            Assert.True(WindowHandler.IsWithinVirtualScreen(new System.Windows.Rect(-7, 0, 680, 480), 0, 0, 1920, 1080));
            Assert.True(WindowHandler.IsWithinVirtualScreen(new System.Windows.Rect(-1600, 120, 680, 480), -1920, 0, 5760, 2160));
            Assert.True(WindowHandler.IsWithinVirtualScreen(new System.Windows.Rect(2200, 200, 680, 480), -1920, 0, 5760, 2160));

            // Unplugged secondary monitor or hidden off-screen sentinel (-32000) must return false.
            Assert.False(WindowHandler.IsWithinVirtualScreen(new System.Windows.Rect(2200, 200, 680, 480), 0, 0, 1920, 1080));
            Assert.False(WindowHandler.IsWithinVirtualScreen(new System.Windows.Rect(-32000, -32000, 680, 480), -1920, 0, 5760, 2160));
            Assert.False(WindowHandler.IsWithinVirtualScreen(System.Windows.Rect.Empty, 0, 0, 1920, 1080));
        }

        private sealed class SecretHolder
        {
            [System.Text.Json.Serialization.JsonConverter(typeof(ProtectedSecretConverter))]
            public string ApiKey { get; set; } = string.Empty;
        }
    }
}

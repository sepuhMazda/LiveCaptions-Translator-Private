using System.IO;
using System.Text.Json;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;
using Xunit;

namespace LiveCaptionsTranslator.Tests
{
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
        public void ResolveOneWayLanguagesFromTwoWay_AlignsWithInstalledLiveCaptionsPacks()
        {
            string[] installed = ["en-US", "zh-CN"];

            // Case 1: LanguageA is installed -> Source = LanguageA, Target = LanguageB.
            var pair1 = new TwoWaySetting { LanguageA = "zh-CN", LanguageB = "id-ID" };
            var res1 = Translator.ResolveOneWayLanguagesFromTwoWay(pair1, installed, "en-US");
            Assert.Equal("zh-CN", res1.SourceToApply);
            Assert.Equal("id-ID", res1.TargetToApply);

            // Case 2: LanguageA (id-ID) is not installed, LanguageB (zh-CN) is -> flips cleanly.
            var pair2 = new TwoWaySetting { LanguageA = "id-ID", LanguageB = "zh-CN" };
            var res2 = Translator.ResolveOneWayLanguagesFromTwoWay(pair2, installed, "en-US");
            Assert.Equal("zh-CN", res2.SourceToApply);
            Assert.Equal("id-ID", res2.TargetToApply);

            // Case 3: Primary-subtag match ("en" -> "en-US") and zh-TW <-> zh-CN avoiding same-language pair.
            var pair3 = new TwoWaySetting { LanguageA = "en", LanguageB = "id-ID" };
            var res3 = Translator.ResolveOneWayLanguagesFromTwoWay(pair3, installed, "zh-CN");
            Assert.Equal("en-US", res3.SourceToApply);
            Assert.Equal("id-ID", res3.TargetToApply);

            var pairZh = new TwoWaySetting { LanguageA = "zh-TW", LanguageB = "zh-CN" };
            var resZh = Translator.ResolveOneWayLanguagesFromTwoWay(pairZh, installed, "en-US");
            Assert.Equal("zh-CN", resZh.SourceToApply);
            Assert.Equal("zh-TW", resZh.TargetToApply);

            // Case 4: Neither language installed -> keep OS source untouched (null), sync target cleanly.
            var pair4 = new TwoWaySetting { LanguageA = "ja-JP", LanguageB = "id-ID" };
            var res4 = Translator.ResolveOneWayLanguagesFromTwoWay(pair4, installed, "en-US");
            Assert.Null(res4.SourceToApply);
            Assert.Equal("id-ID", res4.TargetToApply);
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

        private sealed class SecretHolder
        {
            [System.Text.Json.Serialization.JsonConverter(typeof(ProtectedSecretConverter))]
            public string ApiKey { get; set; } = string.Empty;
        }
    }
}

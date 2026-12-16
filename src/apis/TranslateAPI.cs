using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;

using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.utils;

namespace LiveCaptionsTranslator.apis
{
    public static class TranslateAPI
    {
        /*
         * The key of this field is used as the content for `translateAPIBox` in the `SettingPage`.
         * If you'd like to add a new API, please insert the key-value pair here.
         */
        public static readonly Dictionary<string, Func<string, CancellationToken, Task<string>>>
            TRANSLATE_FUNCTIONS = new()
        {
            { "Google", Google },
            { "Google2", Google2 },
            { "Ollama", Ollama },
            { "OpenAI", OpenAI },
            { "LMStudio", LMStudio },
            { "DeepL", DeepL },
            { "OpenRouter", OpenRouter },
            { "Youdao", Youdao },
            { "MTranServer", MTranServer },
            { "Baidu", Baidu },
            { "LibreTranslate", LibreTranslate },
        };
        public static readonly List<string> LLM_BASED_APIS = new()
        {
            "Ollama", "OpenAI", "OpenRouter", "LMStudio"
        };
        public static readonly List<string> NO_CONFIG_APIS = new()
        {
            "Google", "Google2"
        };

        public static Func<string, CancellationToken, Task<string>> TranslateFunction =>
            TRANSLATE_FUNCTIONS.TryGetValue(Translator.Setting.ApiName, out var fn)
                ? fn
                : (_, _) => Task.FromResult(
                    $"[ERROR] Unsupported translation API: '{Translator.Setting.ApiName}'. Please select a valid API in Settings.");
        public static bool IsLLMBased => LLM_BASED_APIS.Contains(Translator.Setting.ApiName);
        public static string Prompt => Translator.Setting.Prompt;

        private static readonly HttpClient client = new HttpClient()
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        private static int openai_fallback_index = 0;

        private sealed record TranslateOverride(string TargetLanguage, string? SourceLanguage, string? DialogueContext);
        private static readonly AsyncLocal<TranslateOverride?> _requestOverride = new();

        public static async Task<string> TranslateWithTargetAsync(
            string text,
            string targetLanguage,
            string? sourceLanguage = null,
            string? dialogueContext = null,
            CancellationToken token = default)
        {
            var previous = _requestOverride.Value;
            _requestOverride.Value = new TranslateOverride(targetLanguage, sourceLanguage, dialogueContext);
            try
            {
                return await TranslateFunction(text, token);
            }
            finally
            {
                _requestOverride.Value = previous;
            }
        }

        internal static string ResolveTargetLanguage(Dictionary<string, string>? supportedMap = null)
        {
            string raw = !string.IsNullOrWhiteSpace(_requestOverride.Value?.TargetLanguage)
                ? _requestOverride.Value.TargetLanguage
                : Translator.Setting?.TargetLanguage ?? string.Empty;

            if (supportedMap != null && supportedMap.TryGetValue(raw, out var mapped))
                return mapped;
            return raw;
        }

        internal static string ResolveSourceLanguage(string fallback, Dictionary<string, string>? supportedMap = null)
        {
            string? raw = _requestOverride.Value?.SourceLanguage;
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;

            if (supportedMap != null && supportedMap.TryGetValue(raw, out var mapped))
                return mapped;
            return raw;
        }

        internal static bool ShouldUseLegacyContexts() =>
            Translator.Setting != null &&
            Translator.Setting.ContextAware &&
            string.IsNullOrWhiteSpace(_requestOverride.Value?.DialogueContext);

        internal static string BuildSystemPrompt(string resolvedTargetLanguage)
        {
            var ov = _requestOverride.Value;
            if (ov != null && (!string.IsNullOrWhiteSpace(ov.DialogueContext) || !string.IsNullOrWhiteSpace(ov.SourceLanguage)))
            {
                string? template = Translator.Setting?.TwoWay?.BidirectionalPrompt;
                if (string.IsNullOrWhiteSpace(template))
                    template = TwoWaySetting.DefaultBidirectionalPrompt;

                string src = string.IsNullOrWhiteSpace(ov.SourceLanguage) ? "the speaker's language" : ov.SourceLanguage;
                string ctx = string.IsNullOrWhiteSpace(ov.DialogueContext) ? "(none)" : ov.DialogueContext;
                return template
                    .Replace("{0}", resolvedTargetLanguage, StringComparison.Ordinal)
                    .Replace("{1}", src, StringComparison.Ordinal)
                    .Replace("{2}", ctx, StringComparison.Ordinal);
            }

            try
            {
                return string.Format(Prompt, resolvedTargetLanguage);
            }
            catch (FormatException)
            {
                return Prompt;
            }
        }

        private const string TimeoutErrorMessage =
            "[ERROR] Translation Failed: The request was canceled due to timeout (> 8 seconds), " +
            "please use a faster API or check network connection.";

        // Per-request HttpRequestMessage avoids racing on shared HttpClient.DefaultRequestHeaders.
        private static async Task<HttpResponseMessage> PostAsync(
            string url, HttpContent content, CancellationToken token, string? authHeader = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
            if (!string.IsNullOrEmpty(authHeader))
                request.Headers.TryAddWithoutValidation("Authorization", authHeader);
            return await client.SendAsync(request, token);
        }

        private static async Task<string> ExecuteRequestAsync(
            Func<CancellationToken, Task<HttpResponseMessage>> sendAsync,
            Func<string, string> parseBody,
            CancellationToken token,
            bool includeErrorBody = false)
        {
            HttpResponseMessage response;
            try
            {
                response = await sendAsync(token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return TimeoutErrorMessage;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return $"[ERROR] Translation Failed: {ex.Message}";
            }

            using (response)
            {
                string body = await response.Content.ReadAsStringAsync(token);
                if (!response.IsSuccessStatusCode)
                {
                    return includeErrorBody && !string.IsNullOrWhiteSpace(body)
                        ? $"[ERROR] Translation Failed: HTTP Error - {response.StatusCode}: {body}"
                        : $"[ERROR] Translation Failed: HTTP Error - {response.StatusCode}";
                }

                try
                {
                    return parseBody(body);
                }
                catch (Exception ex)
                {
                    return $"[ERROR] Translation Failed: {ex.Message}";
                }
            }
        }

        internal static List<BaseLLMConfig.Message> BuildChatMessages(string text, string resolvedTargetLanguage)
        {
            var messages = new List<BaseLLMConfig.Message>(8)
            {
                new() { role = "system", content = BuildSystemPrompt(resolvedTargetLanguage) }
            };

            if (ShouldUseLegacyContexts() && Translator.Caption != null)
            {
                foreach (var entry in Translator.Caption.AwareContexts)
                {
                    string translatedText = entry.TranslatedText;
                    if (translatedText.Contains("[ERROR]") || translatedText.Contains("[WARNING]"))
                        continue;
                    translatedText = RegexPatterns.NoticePrefix().Replace(translatedText, string.Empty);
                    messages.Add(new BaseLLMConfig.Message { role = "user", content = $"🔤 {entry.SourceText} 🔤" });
                    messages.Add(new BaseLLMConfig.Message { role = "assistant", content = translatedText });
                }
            }

            messages.Add(new BaseLLMConfig.Message { role = "user", content = $"🔤 {text} 🔤" });
            return messages;
        }

        private static string ExtractChatChoicesContent(string responseJson)
        {
            using var doc = JsonDocument.Parse(responseJson);
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var contentProp) &&
                contentProp.ValueKind == JsonValueKind.String)
            {
                return RegexPatterns.ModelThinking().Replace(contentProp.GetString() ?? string.Empty, string.Empty);
            }
            return "[ERROR] Translation Failed: Unexpected LLM response format";
        }

        public static Task<string> OpenAI(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["OpenAI"] as OpenAIConfig ?? new OpenAIConfig();
            string language = ResolveTargetLanguage(OpenAIConfig.SupportedLanguages);
            var messages = BuildChatMessages(text, language);
            string authHeader = $"Bearer {config.ApiKey}";
            string apiUrl = TextUtil.NormalizeUrl(config.ApiUrl);

            return ExecuteRequestAsync(
                async ct =>
                {
                    while (true)
                    {
                        var requestData = LLMRequestDataFactory.Create(
                            openai_fallback_index, config.ModelName, messages, config.Temperature);
                        string jsonContent = JsonSerializer.Serialize(requestData, requestData.GetType());
                        using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                        var response = await PostAsync(apiUrl, content, ct, authHeader);
                        if (response.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity))
                            return response;

                        openai_fallback_index++;
                        if (openai_fallback_index >= LLMRequestDataFactory.FallbackCount)
                        {
                            openai_fallback_index = 0;
                            return response;
                        }

                        response.Dispose();
                        await Task.Delay(15, ct);
                    }
                },
                ExtractChatChoicesContent,
                token);
        }

        public static Task<string> Ollama(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["Ollama"] as OllamaConfig ?? new OllamaConfig();
            string language = ResolveTargetLanguage(OllamaConfig.SupportedLanguages);
            string apiUrl = TextUtil.NormalizeUrl(config.ApiUrl + "/api/chat");
            var messages = BuildChatMessages(text, language);

            var requestData = new OllamaRequestData(config.ModelName, messages, config.Temperature)
            {
                keep_alive = config.keep_alive
            };
            string jsonContent = JsonSerializer.Serialize(requestData);

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                    return await PostAsync(apiUrl, content, ct);
                },
                body =>
                {
                    var responseObj = JsonSerializer.Deserialize<OllamaConfig.Response>(body);
                    string? output = responseObj?.message?.content;
                    return output != null
                        ? RegexPatterns.ModelThinking().Replace(output, string.Empty)
                        : "[ERROR] Translation Failed: Unexpected Ollama response format";
                },
                token);
        }

        public static Task<string> LMStudio(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["LMStudio"] as LMStudioConfig ?? new LMStudioConfig();
            string language = ResolveTargetLanguage(LMStudioConfig.SupportedLanguages);
            string apiUrl = TextUtil.NormalizeUrl(config.ApiUrl) + "/chat";
            string systemPrompt = BuildSystemPrompt(language);

            string input = $"🔤 {text} 🔤";
            if (ShouldUseLegacyContexts() && Translator.Caption != null)
            {
                var contextLines = new List<string>();
                foreach (var entry in Translator.Caption.AwareContexts)
                {
                    string translatedText = entry.TranslatedText;
                    if (translatedText.Contains("[ERROR]") || translatedText.Contains("[WARNING]"))
                        continue;
                    translatedText = RegexPatterns.NoticePrefix().Replace(translatedText, string.Empty);
                    contextLines.Add($"🔤 {entry.SourceText} 🔤 → {translatedText}");
                }
                if (contextLines.Count > 0)
                    input = string.Join("\n", contextLines) + "\n" + input;
            }

            string jsonContent = JsonSerializer.Serialize(new
            {
                model = config.ModelName,
                system_prompt = systemPrompt,
                input = input,
                temperature = config.Temperature
            });

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                    return await PostAsync(apiUrl, content, ct);
                },
                body =>
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("output", out var outputArray) &&
                        outputArray.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in outputArray.EnumerateArray())
                        {
                            if (item.TryGetProperty("type", out var typeProp) &&
                                typeProp.GetString() == "message" &&
                                item.TryGetProperty("content", out var contentProp))
                            {
                                return RegexPatterns.ModelThinking().Replace(contentProp.GetString() ?? string.Empty, string.Empty);
                            }
                        }
                    }
                    return "[ERROR] Translation Failed: Unexpected response format";
                },
                token,
                includeErrorBody: true);
        }

        public static Task<string> OpenRouter(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["OpenRouter"] as OpenRouterConfig;
            string language = ResolveTargetLanguage(OpenRouterConfig.SupportedLanguages);
            string apiUrl = TextUtil.NormalizeUrl(string.IsNullOrWhiteSpace(config?.ApiUrl)
                ? OpenRouterConfig.DefaultApiUrl
                : config.ApiUrl);
            var messages = BuildChatMessages(text, language);
            var requestData = new OpenRouterRequestData(config?.ModelName ?? string.Empty, messages, config?.Temperature ?? 1.0);
            string jsonContent = JsonSerializer.Serialize(requestData);
            string authHeader = $"Bearer {config?.ApiKey}";

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                    return await PostAsync(apiUrl, content, ct, authHeader);
                },
                ExtractChatChoicesContent,
                token);
        }

        public static Task<string> Google(string text, CancellationToken token = default)
        {
            string language = ResolveTargetLanguage();
            string sourceLanguage = ResolveSourceLanguage("auto");
            string url = $"https://clients5.google.com/translate_a/t?" +
                         $"client=dict-chrome-ex&sl={Uri.EscapeDataString(sourceLanguage)}&" +
                         $"tl={Uri.EscapeDataString(language)}&" +
                         $"q={Uri.EscapeDataString(text)}";

            return ExecuteRequestAsync(
                ct => client.GetAsync(url, ct),
                body =>
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                    {
                        var first = root[0];
                        if (first.ValueKind == JsonValueKind.String)
                            return first.GetString() ?? string.Empty;
                        if (first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 0 &&
                            first[0].ValueKind == JsonValueKind.String)
                            return first[0].GetString() ?? string.Empty;
                    }
                    return "[ERROR] Translation Failed: Unexpected Google response format";
                },
                token);
        }

        public static Task<string> Google2(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["Google2"] as Google2Config;
            string apiKey = string.IsNullOrWhiteSpace(config?.ApiKey) ? Google2Config.DefaultApiKey : config.ApiKey;
            string baseUrl = string.IsNullOrWhiteSpace(config?.ApiUrl) ? Google2Config.DefaultApiUrl : config.ApiUrl.Trim();
            string language = ResolveTargetLanguage();
            string url = $"{baseUrl}?" +
                         $"language={Uri.EscapeDataString(language)}&" +
                         $"key={Uri.EscapeDataString(apiKey)}&" +
                         $"term={Uri.EscapeDataString(text)}&" +
                         $"strategy=2";

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Add("x-referer", "chrome-extension://mgijmajocgfcbeboacabfgobmjgjcoja");
                    return await client.SendAsync(request, ct);
                },
                body =>
                {
                    using var jsonDoc = JsonDocument.Parse(body);
                    if (jsonDoc.RootElement.TryGetProperty("translateResponse", out var translateResponse) &&
                        translateResponse.TryGetProperty("translateText", out var textProp) &&
                        textProp.ValueKind == JsonValueKind.String)
                    {
                        return textProp.GetString() ?? string.Empty;
                    }
                    return "[ERROR] Translation Failed: Unexpected API response format";
                },
                token);
        }

        public static Task<string> DeepL(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["DeepL"] as DeepLConfig;
            string language = ResolveTargetLanguage(DeepLConfig.SupportedLanguages);
            string apiUrl = TextUtil.NormalizeUrl(config?.ApiUrl ?? string.Empty);
            string jsonContent = JsonSerializer.Serialize(new { text = new[] { text }, target_lang = language });
            string authHeader = $"DeepL-Auth-Key {config?.ApiKey}";

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                    return await PostAsync(apiUrl, content, ct, authHeader);
                },
                body =>
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("translations", out var translations) &&
                        translations.ValueKind == JsonValueKind.Array &&
                        translations.GetArrayLength() > 0 &&
                        translations[0].TryGetProperty("text", out var textProp))
                    {
                        return textProp.GetString() ?? string.Empty;
                    }
                    return "[ERROR] Translation Failed: No valid feedback";
                },
                token);
        }

        public static Task<string> Youdao(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["Youdao"] as YoudaoConfig ?? new YoudaoConfig();
            string language = ResolveTargetLanguage(YoudaoConfig.SupportedLanguages);
            string sourceLanguage = ResolveSourceLanguage("auto", YoudaoConfig.SupportedLanguages);
            string salt = DateTime.Now.Millisecond.ToString();
            string sign = Convert.ToHexString(
                MD5.HashData(Encoding.UTF8.GetBytes($"{config.AppKey}{text}{salt}{config.AppSecret}"))).ToLowerInvariant();

            var parameters = new Dictionary<string, string>
            {
                ["q"] = text,
                ["from"] = sourceLanguage,
                ["to"] = language,
                ["appKey"] = config.AppKey,
                ["salt"] = salt,
                ["sign"] = sign
            };

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new FormUrlEncodedContent(parameters);
                    return await PostAsync(config.ApiUrl, content, ct);
                },
                body =>
                {
                    var responseObj = JsonSerializer.Deserialize<YoudaoConfig.TranslationResult>(body);
                    if (responseObj == null)
                        return "[ERROR] Translation Failed: Empty Youdao response";
                    if (responseObj.errorCode != "0")
                        return $"[ERROR] Translation Failed: Youdao Error - {responseObj.errorCode}";
                    return responseObj.translation?.FirstOrDefault() ?? "[ERROR] Translation Failed: No content";
                },
                token);
        }

        public static Task<string> MTranServer(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["MTranServer"] as MTranServerConfig ?? new MTranServerConfig();
            string targetLanguage = ResolveTargetLanguage(MTranServerConfig.SupportedLanguages);
            string sourceLanguage = ResolveSourceLanguage(config.SourceLanguage, MTranServerConfig.SupportedLanguages);
            string apiUrl = TextUtil.NormalizeUrl(config.ApiUrl);
            string jsonContent = JsonSerializer.Serialize(new { text = text, to = targetLanguage, from = sourceLanguage });
            string authHeader = $"Bearer {config.ApiKey}";

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                    return await PostAsync(apiUrl, content, ct, authHeader);
                },
                body => JsonSerializer.Deserialize<MTranServerConfig.Response>(body)?.result
                        ?? "[ERROR] Translation Failed: Empty MTranServer response",
                token);
        }

        public static Task<string> Baidu(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["Baidu"] as BaiduConfig ?? new BaiduConfig();
            string language = ResolveTargetLanguage(BaiduConfig.SupportedLanguages);
            string sourceLanguage = ResolveSourceLanguage("auto", BaiduConfig.SupportedLanguages);
            string salt = DateTime.Now.Millisecond.ToString();
            string sign = Convert.ToHexString(
                MD5.HashData(Encoding.UTF8.GetBytes($"{config.AppId}{text}{salt}{config.AppSecret}"))).ToLowerInvariant();

            var parameters = new Dictionary<string, string>
            {
                ["q"] = text,
                ["from"] = sourceLanguage,
                ["to"] = language,
                ["appid"] = config.AppId,
                ["salt"] = salt,
                ["sign"] = sign
            };

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new FormUrlEncodedContent(parameters);
                    return await PostAsync(config.ApiUrl, content, ct);
                },
                body =>
                {
                    var responseObj = JsonSerializer.Deserialize<BaiduConfig.TranslationResult>(body);
                    if (responseObj == null)
                        return "[ERROR] Translation Failed: Empty Baidu response";
                    if (responseObj.error_code is not null && responseObj.error_code != "0")
                        return $"[ERROR] Translation Failed: Baidu Error - {responseObj.error_code}";
                    return responseObj.trans_result?.FirstOrDefault()?.dst ?? "[ERROR] Translation Failed: No content";
                },
                token);
        }

        public static Task<string> LibreTranslate(string text, CancellationToken token = default)
        {
            var config = Translator.Setting["LibreTranslate"] as LibreTranslateConfig;
            string targetLanguage = ResolveTargetLanguage(LibreTranslateConfig.SupportedLanguages);
            string sourceLanguage = ResolveSourceLanguage("auto", LibreTranslateConfig.SupportedLanguages);
            string apiUrl = TextUtil.NormalizeUrl(config?.ApiUrl ?? string.Empty);
            string jsonContent = JsonSerializer.Serialize(new
            {
                q = text,
                target = targetLanguage,
                source = sourceLanguage,
                format = "text",
                api_key = config?.ApiKey
            });

            return ExecuteRequestAsync(
                async ct =>
                {
                    using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");
                    return await PostAsync(apiUrl, content, ct);
                },
                body => JsonSerializer.Deserialize<LibreTranslateConfig.Response>(body)?.translatedText
                        ?? "[ERROR] Translation Failed: Empty LibreTranslate response",
                token);
        }
    }

    public class ConfigDictConverter : JsonConverter<Dictionary<string, List<TranslateAPIConfig>>>
    {
        public override Dictionary<string, List<TranslateAPIConfig>> Read(
            ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new JsonException("Expected a StartObject token.");
            var configs = new Dictionary<string, List<TranslateAPIConfig>>();

            reader.Read();
            while (reader.TokenType == JsonTokenType.PropertyName)
            {
                string key = reader.GetString();
                reader.Read();

                var configType = Type.GetType($"LiveCaptionsTranslator.models.{key}Config");
                TranslateAPIConfig config;

                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    var list = new List<TranslateAPIConfig>();
                    reader.Read();

                    while (reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (configType != null && typeof(TranslateAPIConfig).IsAssignableFrom(configType))
                            config = (TranslateAPIConfig)JsonSerializer.Deserialize(ref reader, configType, options);
                        else
                            config = (TranslateAPIConfig)JsonSerializer.Deserialize(ref reader, typeof(TranslateAPIConfig), options);

                        list.Add(config);
                        reader.Read();
                    }
                    configs[key] = list;
                }
                else
                    throw new JsonException("Expected a StartObject token or a StartArray token.");

                reader.Read();
            }

            if (reader.TokenType != JsonTokenType.EndObject)
                throw new JsonException("Expected an EndObject token.");
            return configs;
        }

        public override void Write(
            Utf8JsonWriter writer, Dictionary<string, List<TranslateAPIConfig>> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var kvp in value)
            {
                writer.WritePropertyName(kvp.Key);
                var configType = Type.GetType($"LiveCaptionsTranslator.models.{kvp.Key}Config");

                if (kvp.Value is IEnumerable<TranslateAPIConfig> configList)
                {
                    writer.WriteStartArray();
                    foreach (var config in configList)
                    {
                        if (configType != null && typeof(TranslateAPIConfig).IsAssignableFrom(configType))
                            JsonSerializer.Serialize(writer, config, configType, options);
                        else
                            JsonSerializer.Serialize(writer, config, typeof(TranslateAPIConfig), options);
                    }
                    writer.WriteEndArray();
                }
                else
                    throw new JsonException($"Unsupported config type: {kvp.Value.GetType()}");
            }
            writer.WriteEndObject();
        }
    }
}

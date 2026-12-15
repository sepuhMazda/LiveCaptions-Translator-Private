using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LiveCaptionsTranslator.models;
using LiveCaptionsTranslator.Utils;

namespace LiveCaptionsTranslator.apis
{
    public sealed record TwoWayTurnResult(
        SpeakerSide SpeakerSide,
        string SourceLanguage,
        string TargetLanguage,
        string SourceText,
        string TranslatedText);

    public static class TwoWayCloudClient
    {
        private static readonly HttpClient CloudClient = new()
        {
            Timeout = TimeSpan.FromSeconds(25)
        };

        public static async Task<TwoWayTurnResult?> ProcessWithGeminiAudioAsync(
            byte[] wavBytes,
            TwoWaySetting setting,
            SpeakerSide channelHint,
            string dialogueContext,
            SpeakerSide lastSpeakerSide,
            CancellationToken token = default)
        {
            if (string.IsNullOrWhiteSpace(setting.GeminiApiKey))
                throw new InvalidOperationException("Gemini API key is not configured (Power User Mode).");

            string baseUrl = ValidateHttpUrl(setting.GeminiApiBaseUrl, nameof(setting.GeminiApiBaseUrl)).TrimEnd('/');
            string model = NormalizeGeminiModelId(setting.GeminiModel);
            string url = $"{baseUrl}/models/{Uri.EscapeDataString(model)}:generateContent";

            string promptText = BuildGeminiPrompt(setting, channelHint, dialogueContext);

            var payload = new
            {
                contents = new[]
                {
                    new
                    {
                        parts = new object[]
                        {
                            new { text = promptText },
                            new
                            {
                                inline_data = new
                                {
                                    mime_type = "audio/wav",
                                    data = Convert.ToBase64String(wavBytes)
                                }
                            }
                        }
                    }
                },
                generationConfig = new
                {
                    temperature = 0.1,
                    responseMimeType = "application/json"
                }
            };

            string jsonBody = JsonSerializer.Serialize(payload);
            using var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
            request.Headers.TryAddWithoutValidation("x-goog-api-key", setting.GeminiApiKey.Trim());

            using var response = await CloudClient.SendAsync(request, token);
            string responseText = await response.Content.ReadAsStringAsync(token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Gemini Audio HTTP {(int)response.StatusCode}: {Truncate(responseText, 240)}");

            return ParseGeminiTurnResponse(responseText, channelHint, setting, lastSpeakerSide);
        }

        public static async Task<SttTranscriptionResult> TranscribeOpenAiCompatibleAsync(
            byte[] wavBytes,
            TwoWaySetting setting,
            string? forcedLanguage,
            string? initialPrompt,
            CancellationToken token = default)
        {
            if (string.IsNullOrWhiteSpace(setting.SttApiKey))
                throw new InvalidOperationException("STT API key is not configured (Power User Mode).");

            string url = ValidateHttpUrl(setting.SttApiUrl, nameof(setting.SttApiUrl));
            string model = string.IsNullOrWhiteSpace(setting.SttModel)
                ? TwoWaySetting.DefaultSttModel
                : setting.SttModel.Trim();

            var (statusCode, body) = await SendMultipartSttAsync(
                url, setting.SttApiKey.Trim(), model, wavBytes, "verbose_json", forcedLanguage, initialPrompt, token);

            // Some OpenAI-compatible models (e.g. gpt-4o-mini-transcribe) only support response_format=json.
            if (statusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
            {
                (statusCode, body) = await SendMultipartSttAsync(
                    url, setting.SttApiKey.Trim(), model, wavBytes, "json", forcedLanguage, initialPrompt, token);
            }

            if ((int)statusCode < 200 || (int)statusCode >= 300)
                throw new HttpRequestException($"STT API HTTP {(int)statusCode}: {Truncate(body, 240)}");

            return LocalWhisperManager.ParseWhisperJson(body);
        }

        public static async Task<List<string>> FetchGeminiModelsAsync(
            TwoWaySetting setting, CancellationToken token = default)
        {
            if (string.IsNullOrWhiteSpace(setting.GeminiApiKey))
                throw new InvalidOperationException("Gemini API key is required to fetch models.");

            string baseUrl = ValidateHttpUrl(setting.GeminiApiBaseUrl, nameof(setting.GeminiApiBaseUrl)).TrimEnd('/');
            string url = $"{baseUrl}/models";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("x-goog-api-key", setting.GeminiApiKey.Trim());

            using var response = await CloudClient.SendAsync(request, token);
            string body = await response.Content.ReadAsStringAsync(token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Gemini Models HTTP {(int)response.StatusCode}: {Truncate(body, 200)}");

            var models = new List<string>();
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (!item.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String)
                        continue;

                    if (item.TryGetProperty("supportedGenerationMethods", out var methods) &&
                        methods.ValueKind == JsonValueKind.Array)
                    {
                        bool supportsGenerate = methods.EnumerateArray()
                            .Any(m => string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase));
                        if (!supportsGenerate)
                            continue;
                    }

                    string id = NormalizeGeminiModelId(nameProp.GetString());
                    if (!string.IsNullOrEmpty(id))
                        models.Add(id);
                }
            }

            return models.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static async Task<List<string>> FetchOpenAiCompatibleModelsAsync(
            TwoWaySetting setting, CancellationToken token = default)
        {
            if (string.IsNullOrWhiteSpace(setting.SttApiKey))
                throw new InvalidOperationException("STT API key is required to fetch models.");

            string url = ValidateHttpUrl(setting.SttModelsUrl, nameof(setting.SttModelsUrl));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", setting.SttApiKey.Trim());

            using var response = await CloudClient.SendAsync(request, token);
            string body = await response.Content.ReadAsStringAsync(token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"STT Models HTTP {(int)response.StatusCode}: {Truncate(body, 200)}");

            var models = new List<string>();
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                    {
                        string id = (idProp.GetString() ?? string.Empty).Trim();
                        if (!string.IsNullOrEmpty(id))
                            models.Add(id);
                    }
                }
            }

            return models.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static async Task<(HttpStatusCode StatusCode, string Body)> SendMultipartSttAsync(
            string url,
            string apiKey,
            string model,
            byte[] wavBytes,
            string responseFormat,
            string? forcedLanguage,
            string? initialPrompt,
            CancellationToken token)
        {
            using var form = new MultipartFormDataContent();
            using var fileContent = new ByteArrayContent(wavBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(fileContent, "file", "utterance.wav");
            form.Add(new StringContent(model), "model");
            form.Add(new StringContent(responseFormat), "response_format");
            form.Add(new StringContent("0"), "temperature");

            if (!string.IsNullOrWhiteSpace(forcedLanguage))
                form.Add(new StringContent(forcedLanguage), "language");
            if (!string.IsNullOrWhiteSpace(initialPrompt))
                form.Add(new StringContent(initialPrompt), "prompt");

            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using var response = await CloudClient.SendAsync(request, token);
            string body = await response.Content.ReadAsStringAsync(token);
            return (response.StatusCode, body);
        }

        internal static TwoWayTurnResult? ParseGeminiTurnResponse(
            string apiResponseJson,
            SpeakerSide channelHint,
            TwoWaySetting setting,
            SpeakerSide lastSpeakerSide)
        {
            using var outerDoc = JsonDocument.Parse(apiResponseJson);
            if (!outerDoc.RootElement.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
                return null;

            var firstCandidate = candidates[0];
            if (!firstCandidate.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.ValueKind != JsonValueKind.Array)
                return null;

            var sb = new StringBuilder();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                    sb.Append(textProp.GetString());
            }

            string rawJson = StripCodeFences(sb.ToString().Trim());
            if (string.IsNullOrWhiteSpace(rawJson))
                return null;

            using var turnDoc = JsonDocument.Parse(rawJson);
            var root = turnDoc.RootElement;
            string detectedLang = GetJsonString(root, "lang");
            string sourceText = GetJsonString(root, "source");
            string translatedText = GetJsonString(root, "translation");

            if (LanguagePairRouter.IsIgnorableTranscript(sourceText) || string.IsNullOrWhiteSpace(translatedText))
                return null;

            var route = LanguagePairRouter.Resolve(sourceText, detectedLang, channelHint, setting, lastSpeakerSide);
            return new TwoWayTurnResult(route.SpeakerSide, route.SourceLanguage, route.TargetLanguage, sourceText, translatedText);
        }

        private static string BuildGeminiPrompt(TwoWaySetting setting, SpeakerSide channelHint, string dialogueContext)
        {
            string template = string.IsNullOrWhiteSpace(setting.GeminiPrompt)
                ? TwoWaySetting.DefaultGeminiPrompt
                : setting.GeminiPrompt;
            string ctx = string.IsNullOrWhiteSpace(dialogueContext) ? "(none)" : dialogueContext;

            // Use token replacement rather than string.Format so literal JSON braces in user prompts never throw.
            string prompt = template
                .Replace("{0}", setting.LanguageA, StringComparison.Ordinal)
                .Replace("{1}", setting.LanguageB, StringComparison.Ordinal)
                .Replace("{2}", ctx, StringComparison.Ordinal);

            if (channelHint == SpeakerSide.SpeakerA)
                prompt += $"\nAudio channel constraint: This speaker is fixed to {setting.LanguageA}; translate into {setting.LanguageB}.";
            else if (channelHint == SpeakerSide.SpeakerB)
                prompt += $"\nAudio channel constraint: This speaker is fixed to {setting.LanguageB}; translate into {setting.LanguageA}.";

            return prompt;
        }

        private static string StripCodeFences(string text)
        {
            if (!text.StartsWith("```", StringComparison.Ordinal))
                return text;

            int firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0)
                text = text.Substring(firstNewline + 1);
            if (text.EndsWith("```", StringComparison.Ordinal))
                text = text.Substring(0, text.Length - 3);
            return text.Trim();
        }

        private static string GetJsonString(JsonElement root, string name) =>
            root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
                ? (prop.GetString() ?? string.Empty).Trim()
                : string.Empty;

        private static string NormalizeGeminiModelId(string? model)
        {
            string id = string.IsNullOrWhiteSpace(model) ? TwoWaySetting.DefaultGeminiModel : model.Trim();
            if (id.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                id = id.Substring("models/".Length);
            return id;
        }

        private static string ValidateHttpUrl(string? url, string paramName)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException($"Invalid HTTP/HTTPS URL in {paramName}.", paramName);
            }
            return uri.ToString();
        }

        private static string Truncate(string text, int maxLen) =>
            text.Length <= maxLen ? text : text.Substring(0, maxLen) + "...";
    }
}

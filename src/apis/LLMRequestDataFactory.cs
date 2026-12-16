using LiveCaptionsTranslator.models;

namespace LiveCaptionsTranslator.apis
{
    public static class LLMRequestDataFactory
    {
        public const int FallbackCount = 8;

        public static BaseLLMRequestData Create(
            int index, string model, List<BaseLLMConfig.Message> messages, double temperature) => index switch
            {
                0 => new IntegratedLLMRequestData(model, messages, temperature),
                1 => new AliyunRequestData(model, messages, temperature),
                2 => new AnthropicRequestData(model, messages, temperature),
                3 => new OllamaRequestData(model, messages, temperature),
                4 => new OpenRouterRequestData(model, messages, temperature),
                5 => new OpenAIRequestData(model, messages, temperature),
                6 => new XAIRequestData(model, messages, temperature),
                _ => new BaseLLMRequestData(model, messages, temperature),
            };
    }
}
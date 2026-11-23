namespace Granary.Api.Models.Settings;

public class AiOptions
{
    public const string SectionName = "Ai";

    public string GroqApiKey { get; set; } = string.Empty;
    public string GroqModel { get; set; } = "openai/gpt-oss-20b";
    public string GroqVisionModel { get; set; } = "qwen/qwen3.8-27b";
    public string PollinationsApiKey { get; set; } = string.Empty;
}

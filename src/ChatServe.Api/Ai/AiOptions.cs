namespace ChatServe.Api.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Anthropic";

    /// <summary>API key from console.anthropic.com. If empty, the SDK reads the ANTHROPIC_API_KEY env var.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Anthropic model used for reading training screenshots.</summary>
    public string Model { get; set; } = "claude-haiku-5-5";

    /// <summary>Max reply length (tokens). WhatsApp replies should be short.</summary>
    public int MaxTokens { get; set; } = 2048;

    /// <summary>How many of each customer's latest messages are sent to the AI (memory).</summary>
    public int HistoryLimit { get; set; } = 20;

    /// <summary>Max number of tool rounds per customer message (prevents loops).</summary>
    public int MaxToolRounds { get; set; } = 5;
}

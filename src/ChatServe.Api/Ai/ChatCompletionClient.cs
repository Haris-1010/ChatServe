using System.Text.Json;

namespace ChatServe.Api.Ai;

public sealed record ChatTurn(bool FromCustomer, string Text);

public sealed record AiResult(
    string? Text, bool Refused, long InputTokens, long OutputTokens, long CacheReadTokens, int ToolCalls = 0, long CacheWriteTokens = 0, bool UsedOpenAi = false);

/// <summary>A tool definition. <see cref="JsonSchema"/> is the full JSON schema (type, properties, required, additionalProperties).</summary>
public sealed record AiTool(string Name, string Description, string JsonSchema);

/// <summary>The result of running a tool. IsError tells the AI something went wrong (e.g. a wrong item code).</summary>
public sealed record ToolOutcome(string Content, bool IsError = false);

public interface IToolExecutor
{
    Task<ToolOutcome> ExecuteAsync(string name, IReadOnlyDictionary<string, JsonElement> input, CancellationToken ct);
}

/// <summary>Abstraction over the AI model, so tests don't make real API calls.</summary>
public interface IChatCompletionClient
{
    Task<AiResult> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        IReadOnlyList<AiTool> tools,
        IToolExecutor? executor,
        CancellationToken ct);
}

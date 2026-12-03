using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ChatServe.Api.Messaging;
using Microsoft.Extensions.Options;

namespace ChatServe.Api.Ai;

public sealed class OpenAiReplyOptions
{
    public const string SectionName = "OpenAiReplies";
    public const string DefaultModel = "gpt-4.1-mini";
    public string Model { get; set; } = DefaultModel;
    public string EffectiveModel => string.IsNullOrWhiteSpace(Model) ? DefaultModel : Model.Trim();
}

public sealed class OpenAiChatCompletionClient(
    HttpClient http,
    IOptionsMonitor<VoiceOptions> voice,
    IOptionsMonitor<OpenAiReplyOptions> replies,
    IOptionsMonitor<AiOptions> options,
    ILogger<OpenAiChatCompletionClient> logger) : IChatCompletionClient
{
    private const string Endpoint = "https://api.openai.com/v1/chat/completions";

    public async Task<AiResult> CompleteAsync(
        string systemPrompt, IReadOnlyList<ChatTurn> history, IReadOnlyList<AiTool> tools,
        IToolExecutor? executor, CancellationToken ct)
    {
        var key = voice.CurrentValue.OpenAiApiKey.Trim();
        if (key.Length == 0)
            throw new InvalidOperationException("Save the shared OpenAI API key in Settings > Voice notes.");

        var settings = options.CurrentValue;
        var model = replies.CurrentValue.EffectiveModel;
        var messages = new List<object> { new { role = "system", content = systemPrompt } };
        messages.AddRange(history.Select(turn => new { role = turn.FromCustomer ? "user" : "assistant", content = turn.Text }));
        var toolDefinitions = tools.Select(tool => new
        {
            type = "function",
            function = new
            {
                name = tool.Name, description = tool.Description,
                parameters = JsonSerializer.Deserialize<JsonElement>(tool.JsonSchema), strict = true,
            },
        }).ToArray();

        var earlierText = new List<string>();
        long input = 0, output = 0, cacheRead = 0;
        var toolCalls = 0;
        var maxRounds = Math.Max(1, settings.MaxToolRounds);
        for (var round = 0; round < maxRounds; round++)
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = model,
                ["messages"] = messages,
                ["max_completion_tokens"] = settings.MaxTokens,
                ["store"] = false,
            };
            if (toolDefinitions.Length > 0 && executor is not null)
            {
                payload["tools"] = toolDefinitions;
                payload["parallel_tool_calls"] = false;
                if (round == maxRounds - 1) payload["tool_choice"] = "none";
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent.Create(payload) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"OpenAI replies returned HTTP {(int)response.StatusCode}.", null, response.StatusCode);

            using var data = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = data.RootElement;
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                var cached = usage.TryGetProperty("prompt_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object
                    ? ReadTokenCount(details, "cached_tokens") : 0;
                input += Math.Max(0, ReadTokenCount(usage, "prompt_tokens") - cached);
                output += ReadTokenCount(usage, "completion_tokens");
                cacheRead += cached;
            }

            var choice = root.GetProperty("choices")[0];
            var message = choice.GetProperty("message");
            var finish = ReadString(choice, "finish_reason");
            if (finish == "content_filter" || !string.IsNullOrWhiteSpace(ReadString(message, "refusal")))
                return new AiResult(null, true, input, output, cacheRead, toolCalls, UsedOpenAi: true);

            var reply = ReadString(message, "content")?.Trim();
            if (finish != "tool_calls" || executor is null || round == maxRounds - 1)
                return new AiResult(FinalText(reply ?? "", earlierText),
                    false, input, output, cacheRead, toolCalls, UsedOpenAi: true);

            if (!string.IsNullOrEmpty(reply)) earlierText.Add(reply);
            var calls = message.GetProperty("tool_calls");
            messages.Add(new { role = "assistant", content = reply, tool_calls = calls.Clone() });
            foreach (var call in calls.EnumerateArray())
            {
                var function = call.GetProperty("function");
                var name = function.GetProperty("name").GetString()!;
                toolCalls++;
                ToolOutcome outcome;
                try
                {
                    var arguments = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(function.GetProperty("arguments").GetString()!);
                    outcome = arguments is null
                        ? new ToolOutcome("Provide the tool arguments as an object.", true)
                        : await executor.ExecuteAsync(name, arguments, ct);
                }
                catch (JsonException)
                {
                    outcome = new ToolOutcome("The tool arguments were invalid. Correct them before retrying.", true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Tool {Tool} failed", name);
                    outcome = new ToolOutcome("The tool failed. Tell the customer it could not be completed.", true);
                }

                logger.LogInformation("OpenAI tool {Tool} -> error={IsError}", name, outcome.IsError);
                messages.Add(new
                {
                    role = "tool",
                    tool_call_id = call.GetProperty("id").GetString(),
                    content = outcome.IsError ? $"Error: {outcome.Content}" : outcome.Content,
                });
            }
        }

        return new AiResult(FinalText("", earlierText), false, input, output, cacheRead, toolCalls, UsedOpenAi: true);
    }

    internal static string? FinalText(string last, IReadOnlyList<string> earlier)
    {
        if (!string.IsNullOrWhiteSpace(last)) return last.Trim();
        var combined = string.Join("\n", earlier).Trim();
        return combined.Length == 0 ? null : combined;
    }

    private static string? ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long ReadTokenCount(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) ? count : 0;
}

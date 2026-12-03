using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ChatServe.Api.Tests;

internal sealed class ScriptedOpenAi : HttpMessageHandler
{
    public List<JsonElement> Requests { get; } = [];
    public List<string?> Keys { get; } = [];
    private readonly Queue<object> _responses = new();

    public void ToolCall(string name, object arguments) =>
        Add("tool_calls", new
        {
            role = "assistant", content = (string?)null,
            tool_calls = new[] { new { id = "call_1", type = "function", function = new { name, arguments = JsonSerializer.Serialize(arguments) } } },
        });

    public void Reply(string content) => Add("stop", new { role = "assistant", content });

    private void Add(string finish, object message) => _responses.Enqueue(new
    {
        choices = new[] { new { finish_reason = finish, message } },
        usage = new { prompt_tokens = 100, completion_tokens = 10, prompt_tokens_details = new { cached_tokens = 40 } },
    });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri?.AbsoluteUri);
        Keys.Add(request.Headers.Authorization?.Parameter);
        Requests.Add(await request.Content!.ReadFromJsonAsync<JsonElement>(ct));
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(_responses.Dequeue()) };
    }
}

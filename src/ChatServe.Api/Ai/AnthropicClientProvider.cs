using Anthropic;
using Microsoft.Extensions.Options;

namespace ChatServe.Api.Ai;

/// <summary>
/// The API key can change from the dashboard, so the client is built per key (not per request:
/// same key, same client).
/// </summary>
public sealed class AnthropicClientProvider(IOptionsMonitor<AiOptions> options)
{
    private readonly object _gate = new();
    private (string? Key, AnthropicClient Client)? _current;

    public AnthropicClient Get()
    {
        var key = options.CurrentValue.ApiKey;
        key = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        lock (_gate)
        {
            if (_current is { } c && c.Key == key)
                return c.Client;
            // If the key is empty, the SDK reads the ANTHROPIC_API_KEY env var itself.
            var client = key is null ? new AnthropicClient() : new AnthropicClient { ApiKey = key };
            _current = (key, client);
            return client;
        }
    }
}

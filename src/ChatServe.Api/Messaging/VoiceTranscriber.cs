using System.Net.Http.Headers;
using System.Text.Json;
using ChatServe.Api.WhatsApp;
using Microsoft.Extensions.Options;

namespace ChatServe.Api.Messaging;

public sealed class VoiceOptions
{
    public const string SectionName = "Voice";

    /// <summary>OpenAI API key for transcription. Empty = voice notes get a "please type" reply.</summary>
    public string OpenAiApiKey { get; set; } = string.Empty;

    /// <summary>OpenAI speech-to-text model.</summary>
    public string Model { get; set; } = "gpt-transcribe";
}

/// <summary>Turns a customer's voice note into text, so the bot can answer it like a typed message.</summary>
public interface IVoiceTranscriber
{
    bool IsConfigured { get; }

    /// <summary>The spoken text, or null if nothing could be understood.</summary>
    Task<string?> TranscribeAsync(MediaFile audio, CancellationToken ct);
}

/// <summary>OpenAI speech-to-text using a multipart upload to /v1/audio/transcriptions.</summary>
public sealed class OpenAiVoiceTranscriber(HttpClient http, IOptionsMonitor<VoiceOptions> options) : IVoiceTranscriber
{
    private const string Endpoint = "https://api.openai.com/v1/audio/transcriptions";

    // A hint in the style customers speak and write, so names of dishes and Roman Urdu come out right.
    private const string StyleHint = "Assalam o alaikum. Mujhe 2 chicken biryani aur 1 zinger burger chahiye, delivery Johar Town mein. Order kab tak aaye ga?";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.CurrentValue.OpenAiApiKey);

    public async Task<string?> TranscribeAsync(MediaFile audio, CancellationToken ct)
    {
        var opts = options.CurrentValue;
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(audio.Data);
        var mime = audio.MimeType.Split(';')[0].Trim();
        file.Headers.ContentType = new MediaTypeHeaderValue(mime);
        form.Add(file, "file", "voice" + Extension(mime));
        form.Add(new StringContent(string.IsNullOrWhiteSpace(opts.Model) ? "gpt-transcribe" : opts.Model.Trim()), "model");
        form.Add(new StringContent(StyleHint), "prompt");

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opts.OpenAiApiKey.Trim());
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"OpenAI transcription returned HTTP {(int)response.StatusCode}.");

        using var result = JsonDocument.Parse(body);
        return result.RootElement.TryGetProperty("text", out var value) ? value.GetString()?.Trim() : null;
    }

    private static string Extension(string mime) => mime switch
    {
        "audio/ogg" or "audio/opus" => ".ogg",
        "audio/mpeg" or "audio/mp3" => ".mp3",
        "audio/mp4" or "audio/m4a" or "audio/x-m4a" => ".m4a",
        "audio/aac" => ".aac",
        "audio/amr" => ".amr",
        "audio/wav" or "audio/x-wav" => ".wav",
        "audio/webm" => ".webm",
        _ => ".ogg",
    };

}

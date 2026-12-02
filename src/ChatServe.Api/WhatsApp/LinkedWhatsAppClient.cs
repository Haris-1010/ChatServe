using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using ChatServe.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ChatServe.Api.WhatsApp;

public sealed class LinkedWhatsAppOptions
{
    public string BridgeUrl { get; set; } = "";
    public string SharedSecret { get; set; } = "";

    public bool Enabled => SharedSecret.Length >= 32 && Uri.TryCreate(BridgeUrl, UriKind.Absolute, out var url)
        && url.Scheme is "http" or "https" && string.IsNullOrEmpty(url.UserInfo);

    public bool Authorizes(string header) => Enabled && header.StartsWith("Bearer ", StringComparison.Ordinal)
        && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(SharedSecret)),
            SHA256.HashData(Encoding.UTF8.GetBytes(header[7..])));
}

public sealed record LinkedSessionStatus(string State, string? Qr, string? Phone);
public sealed record LinkedGroup(string Id, string Name);

/// <summary>Private connection to the single WhatsApp Web connector. Its secret never goes to a browser.</summary>
public sealed class LinkedWhatsAppClient(HttpClient http, IOptionsMonitor<LinkedWhatsAppOptions> options)
{
    public bool Enabled => options.CurrentValue.Enabled;

    public Task<LinkedSessionStatus> StatusAsync(int rid, CancellationToken ct) =>
        JsonAsync<LinkedSessionStatus>(HttpMethod.Get, $"sessions/{rid}", null, ct);

    public Task<LinkedSessionStatus> PairAsync(int rid, CancellationToken ct) =>
        JsonAsync<LinkedSessionStatus>(HttpMethod.Post, $"sessions/{rid}", null, ct);

    public async Task DisconnectAsync(int rid, CancellationToken ct)
    {
        using var _ = await RequestAsync(HttpMethod.Delete, $"sessions/{rid}", null, ct);
    }

    public Task<LinkedGroup[]> GroupsAsync(int rid, CancellationToken ct) =>
        JsonAsync<LinkedGroup[]>(HttpMethod.Get, $"sessions/{rid}/groups", null, ct);

    public async Task<string?> SendAsync(int rid, string to, string text, CancellationToken ct)
    {
        var result = await JsonAsync<Sent>(HttpMethod.Post, $"sessions/{rid}/messages", new { to, text }, ct);
        return result.Id;
    }

    public async Task<string?> SendImageAsync(int rid, string to, MediaFile image, string caption, CancellationToken ct)
    {
        var result = await JsonAsync<Sent>(HttpMethod.Post, $"sessions/{rid}/images", new
        {
            to, caption, image.MimeType, Data = Convert.ToBase64String(image.Data),
        }, ct);
        return result.Id;
    }

    public async Task<MediaFile> MediaAsync(int rid, string id, CancellationToken ct)
    {
        using var response = await RequestAsync(HttpMethod.Post, $"sessions/{rid}/media", new { id }, ct);
        const int max = 16 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > max) throw new IOException("Audio exceeds the upload limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) != 0)
        {
            if (output.Length + read > max) throw new IOException("Audio exceeds the upload limit.");
            output.Write(buffer, 0, read);
        }
        return new MediaFile(output.ToArray(), response.Content.Headers.ContentType?.MediaType ?? "audio/ogg");
    }

    private async Task<T> JsonAsync<T>(HttpMethod method, string path, object? data, CancellationToken ct)
    {
        using var response = await RequestAsync(method, path, data, ct);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
            ?? throw new IOException("Empty connector response.");
    }

    private async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string path, object? data, CancellationToken ct)
    {
        var config = options.CurrentValue;
        if (!config.Enabled) throw new HttpRequestException("The WhatsApp Web connector is not configured.");
        using var request = new HttpRequestMessage(method, $"{config.BridgeUrl.TrimEnd('/')}/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.SharedSecret);
        if (data is not null) request.Content = JsonContent.Create(data);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException(status == HttpStatusCode.Conflict ? "Connect the WhatsApp phone first." : "The WhatsApp connector request failed.", null, status);
    }

    private sealed record Sent(string? Id);
}

/// <summary>Existing bot, staff and voice code share the selected transport for each restaurant.</summary>
public sealed class RoutedWhatsAppClient(WhatsAppClient cloud, LinkedWhatsAppClient linked, AppDbContext db)
    : IWhatsAppClient
{
    private Task<int?> LinkedRestaurantAsync(string? id, CancellationToken ct) => db.Restaurants.AsNoTracking()
        .Where(r => r.WhatsAppPhoneNumberId == id && r.LinkedWhatsAppActiveSince != null)
        .Select(r => (int?)r.Id).SingleOrDefaultAsync(ct);

    public async Task<string?> SendTextAsync(string phoneNumberId, string to, string body,
        string? replyToMessageId = null, CancellationToken ct = default) =>
        await LinkedRestaurantAsync(phoneNumberId, ct) is { } rid
            ? await linked.SendAsync(rid, to, body, ct)
            : await cloud.SendTextAsync(phoneNumberId, to, body, replyToMessageId, ct);

    public async Task<string?> SendInteractiveAsync(string phoneNumberId, string to, string body,
        InteractiveMessage interactive, CancellationToken ct = default) =>
        await LinkedRestaurantAsync(phoneNumberId, ct) is { } rid
            ? await linked.SendAsync(rid, to, interactive.AsPlainText(body), ct)
            : await cloud.SendInteractiveAsync(phoneNumberId, to, body, interactive, ct);

    public async Task<string?> SendImageAsync(string phoneNumberId, string to, MediaFile image, string caption, CancellationToken ct = default) =>
        await LinkedRestaurantAsync(phoneNumberId, ct) is { } rid
            ? await linked.SendImageAsync(rid, to, image, caption, ct)
            : await cloud.SendImageAsync(phoneNumberId, to, image, caption, ct);

    public async Task<MediaFile> DownloadMediaAsync(string mediaId, string? phoneNumberId = null, CancellationToken ct = default) =>
        await LinkedRestaurantAsync(phoneNumberId, ct) is { } rid
            ? await linked.MediaAsync(rid, mediaId, ct)
            : await cloud.DownloadMediaAsync(mediaId, phoneNumberId, ct);

    public async Task MarkAsReadAsync(string phoneNumberId, string messageId, bool showTyping = true, CancellationToken ct = default)
    {
        // Leave linked chats unread for staff and for recovery after a connection outage.
        if (await LinkedRestaurantAsync(phoneNumberId, ct) is null)
            await cloud.MarkAsReadAsync(phoneNumberId, messageId, showTyping, ct);
    }
}

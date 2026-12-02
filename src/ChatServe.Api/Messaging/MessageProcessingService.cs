using ChatServe.Api.WhatsApp;
using ChatServe.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ChatServe.Api.Messaging;

/// <summary>
/// Background worker: takes a message from the queue, marks it read, builds a reply and sends it.
/// </summary>
public sealed class MessageProcessingService(
    IMessageQueue queue,
    IServiceScopeFactory scopeFactory,
    IMemoryCache cache,
    ILogger<MessageProcessingService> logger) : BackgroundService
{
    // How many messages to process in parallel. Claude calls are slow (Phase 2), so >1.
    private const int MaxParallelism = 4;

    // Meta sometimes resends the same message (retry), so we remember ids.
    private static readonly TimeSpan DedupWindow = TimeSpan.FromHours(24);

    // One customer's messages are processed one at a time (otherwise history/memory can get mixed up).
    // Different customers run in parallel.
    private readonly KeyedLock _customerLock = new();
    private readonly SemaphoreSlim _linkedCapacity = new(MaxParallelism);

    // The linked connector waits for processing to finish and can recover unread messages after a failure.
    public async Task ProcessLinkedAsync(IncomingMessage message, CancellationToken ct)
    {
        await _linkedCapacity.WaitAsync(ct);
        try { await ProcessAsync(message, ct); }
        finally { _linkedCapacity.Release(); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Message processor started");

        await Parallel.ForEachAsync(
            queue.ReadAllAsync(stoppingToken),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism, CancellationToken = stoppingToken },
            async (message, ct) =>
            {
                try
                {
                    await ProcessAsync(message, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // shutdown
                }
                catch (Exception ex)
                {
                    // One failed message must not stop the worker.
                    logger.LogError(ex, "Failed to process message {MessageId}", message.MessageId);
                }
            });
    }

    private async Task ProcessAsync(IncomingMessage message, CancellationToken ct)
    {
        using var _ = await _customerLock.AcquireAsync(message.PhoneNumberId + ":" + message.From, ct);
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var usesLinkedDevice = await db.Restaurants.AnyAsync(r => r.WhatsAppPhoneNumberId == message.PhoneNumberId
            && r.LinkedWhatsAppActiveSince != null, ct);
        if (usesLinkedDevice != message.FromLinkedDevice)
            return;

        if (!TryMarkSeen(message.MessageId))
        {
            logger.LogDebug("Duplicate message {MessageId} skipped", message.MessageId);
            return;
        }

        try { await ReplyAsync(message, scope.ServiceProvider, ct); }
        catch when (message.FromLinkedDevice)
        {
            // Allow a retry while the customer lock is held. The generator checks stored message IDs.
            cache.Remove("wa-msg:" + message.MessageId);
            throw;
        }
    }

    private async Task ReplyAsync(IncomingMessage message, IServiceProvider services, CancellationToken ct)
    {
        logger.LogInformation("Processing {Type} message {MessageId} from {From}",
            message.Type, message.MessageId, WhatsAppClient.Mask(message.From));

        // Coexistence: the owner answered from the phone. Save it and pause the bot; never reply to it.
        if (message.Kind == MessageKind.PhoneReply)
        {
            await services.GetRequiredService<PhoneAppSync>().SavePhoneReplyAsync(message, ct);
            return;
        }

        var whatsApp = services.GetRequiredService<IWhatsAppClient>();
        var replyGenerator = services.GetRequiredService<IReplyGenerator>();

        // Blue ticks + typing indicator. Send the reply even if this fails.
        try
        {
            await whatsApp.MarkAsReadAsync(message.PhoneNumberId, message.MessageId, showTyping: true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not mark message {MessageId} as read", message.MessageId);
        }

        var reply = await replyGenerator.GenerateReplyAsync(message, ct);
        if (string.IsNullOrWhiteSpace(reply))
            return;

        var buttons = services.GetService<ReplyButtons>()?.Value;
        if (buttons is not null)
            await whatsApp.SendInteractiveAsync(message.PhoneNumberId, message.From, reply, buttons, ct);
        else
            await whatsApp.SendTextAsync(message.PhoneNumberId, message.From, reply, replyToMessageId: null, ct);

        var photoIds = services.GetRequiredService<ReplyPhotos>().ItemIds;
        if (photoIds.Count == 0) return;

        var db = services.GetRequiredService<AppDbContext>();
        var photos = await (from item in db.MenuItems.AsNoTracking()
                            join restaurant in db.Restaurants.AsNoTracking() on item.RestaurantId equals restaurant.Id
                            where restaurant.WhatsAppPhoneNumberId == message.PhoneNumberId && item.IsAvailable
                                && photoIds.Contains(item.Id) && item.Photo != null
                            select new { item.Id, item.Name, item.Price, restaurant.Currency, item.Photo!.MimeType, item.Photo.Data })
            .ToDictionaryAsync(photo => photo.Id, ct);
        foreach (var id in photoIds)
        {
            if (!photos.TryGetValue(id, out var photo)) continue;
            try
            {
                var caption = CustomerFacingText.WithoutEmoji($"{photo.Name} — {photo.Currency} {Orders.Money.Format(photo.Price)}");
                await whatsApp.SendImageAsync(message.PhoneNumberId, message.From, new MediaFile(photo.Data, photo.MimeType), caption, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not send product photo for item {ItemId}", id);
            }
        }
    }

    private bool TryMarkSeen(string messageId)
    {
        var key = "wa-msg:" + messageId;
        lock (cache)
        {
            if (cache.TryGetValue(key, out _))
                return false;
            cache.Set(key, true, DedupWindow);
            return true;
        }
    }
}

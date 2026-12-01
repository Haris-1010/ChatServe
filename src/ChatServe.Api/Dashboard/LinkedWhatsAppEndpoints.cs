using ChatServe.Api.Data;
using ChatServe.Api.Messaging;
using ChatServe.Api.Orders;
using ChatServe.Api.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ChatServe.Api.Dashboard;

public static class LinkedWhatsAppEndpoints
{
    public static void MapLinkedWhatsAppDashboard(this RouteGroupBuilder api)
    {
        var one = api.MapGroup("/restaurants/{rid:int}/linked-whatsapp");

        one.MapGet("", async (int rid, HttpResponse response, AppDbContext db, LinkedWhatsAppClient bridge,
            IOptionsMonitor<VoiceOptions> voice, CancellationToken ct) =>
        {
            var restaurant = await db.Restaurants.AsNoTracking().SingleOrDefaultAsync(r => r.Id == rid, ct);
            if (restaurant is null) return Results.NotFound();
            response.Headers.CacheControl = "no-store";
            var status = new LinkedSessionStatus("not-linked", null, null);
            if (bridge.Enabled && restaurant.LinkedWhatsAppRequested)
            {
                try { status = await bridge.StatusAsync(rid, ct); }
                catch (Exception ex) when (ConnectorUnavailable(ex, ct)) { status = new("unavailable", null, null); }
            }
            return Results.Ok(new
            {
                Configured = bridge.Enabled,
                restaurant.LinkedWhatsAppRequested,
                Active = restaurant.LinkedWhatsAppActiveSince != null,
                GroupId = restaurant.LinkedWhatsAppGroupId,
                StaffNumbers = restaurant.StaffWhatsAppNumber,
                status.State,
                status.Qr,
                status.Phone,
                VoiceConfigured = !string.IsNullOrWhiteSpace(voice.CurrentValue.OpenAiApiKey),
            });
        });

        one.MapPost("/pair", async (int rid, AppDbContext db, LinkedWhatsAppClient bridge, CancellationToken ct) =>
        {
            if (!bridge.Enabled) return RestaurantEndpoints.Bad("Ask your ChatServe administrator to set up the WhatsApp Web connector.");
            var restaurant = await db.Restaurants.FindAsync([rid], ct);
            if (restaurant is null) return Results.NotFound();
            restaurant.LinkedWhatsAppRequested = true;
            await db.SaveChangesAsync(ct);
            try { await bridge.PairAsync(rid, ct); }
            catch (Exception ex) when (ConnectorUnavailable(ex, ct)) { return ConnectorProblem(); }
            return Results.NoContent();
        });

        one.MapGet("/groups", async (int rid, AppDbContext db, LinkedWhatsAppClient bridge, CancellationToken ct) =>
        {
            if (!await db.Restaurants.AnyAsync(r => r.Id == rid && r.LinkedWhatsAppRequested, ct)) return Results.NotFound();
            try { return Results.Ok(await bridge.GroupsAsync(rid, ct)); }
            catch (Exception ex) when (ConnectorUnavailable(ex, ct)) { return ConnectorProblem(); }
        });

        one.MapPost("/enable", async (int rid, AppDbContext db, LinkedWhatsAppClient bridge,
            TimeProvider clock, CancellationToken ct) =>
        {
            var restaurant = await db.Restaurants.FindAsync([rid], ct);
            if (restaurant is null || !restaurant.LinkedWhatsAppRequested) return Results.NotFound();
            if (restaurant.LinkedWhatsAppActiveSince is not null) return Results.NoContent();
            try
            {
                if ((await bridge.StatusAsync(rid, ct)).State != "connected")
                    return RestaurantEndpoints.Bad("Link the restaurant phone before enabling WhatsApp replies.");
            }
            catch (Exception ex) when (ConnectorUnavailable(ex, ct)) { return ConnectorProblem(); }

            restaurant.LinkedWhatsAppActiveSince = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        one.MapPut("/group", async (int rid, GroupInput input, AppDbContext db, LinkedWhatsAppClient bridge,
            TimeProvider clock, CancellationToken ct) =>
        {
            var restaurant = await db.Restaurants.FindAsync([rid], ct);
            if (restaurant is null || !restaurant.LinkedWhatsAppRequested) return Results.NotFound();
            if (input.GroupId is null)
            {
                restaurant.LinkedWhatsAppGroupId = null;
                await db.SaveChangesAsync(ct);
                return Results.NoContent();
            }
            if (string.IsNullOrWhiteSpace(input.GroupId) || input.GroupId.Length > 120)
                return RestaurantEndpoints.Bad("Select a kitchen group from the list.");
            try
            {
                if (!(await bridge.GroupsAsync(rid, ct)).Any(g => g.Id == input.GroupId))
                    return RestaurantEndpoints.Bad("That group is unavailable. Choose a group this WhatsApp number can post in.");
            }
            catch (Exception ex) when (ConnectorUnavailable(ex, ct)) { return ConnectorProblem(); }

            restaurant.LinkedWhatsAppGroupId = input.GroupId;
            restaurant.LinkedWhatsAppActiveSince ??= clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        one.MapPut("/staff-numbers", async (int rid, StaffNumbersInput input, AppDbContext db, CancellationToken ct) =>
        {
            var restaurant = await db.Restaurants.FindAsync([rid], ct);
            if (restaurant is null) return Results.NotFound();
            var (numbers, error) = StaffNumbers.Normalize(input.StaffNumbers);
            if (error is not null) return RestaurantEndpoints.Bad(error);
            restaurant.StaffWhatsAppNumber = numbers;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { StaffNumbers = numbers });
        });

        one.MapDelete("", async (int rid, AppDbContext db, LinkedWhatsAppClient bridge, CancellationToken ct) =>
        {
            var restaurant = await db.Restaurants.FindAsync([rid], ct);
            if (restaurant is null) return Results.NotFound();
            restaurant.LinkedWhatsAppRequested = false;
            restaurant.LinkedWhatsAppActiveSince = null;
            restaurant.LinkedWhatsAppGroupId = null;
            await db.SaveChangesAsync(ct);
            try { await bridge.DisconnectAsync(rid, ct); }
            catch (Exception ex) when (ConnectorUnavailable(ex, ct))
            {
                return Results.Ok(new { Message = "ChatServe stopped the connection. Remove the device from Linked Devices on the restaurant phone to finish logging out." });
            }
            return Results.Ok(new { Message = "WhatsApp Web disconnected." });
        });
    }

    public static void MapLinkedWhatsAppBridge(this WebApplication app)
    {
        var api = app.MapGroup("/api/internal/linked-whatsapp").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var options = http.RequestServices.GetRequiredService<IOptionsMonitor<LinkedWhatsAppOptions>>().CurrentValue;
            return options.Authorizes(http.Request.Headers.Authorization.ToString()) ? await next(context) : Results.Unauthorized();
        });

        api.MapGet("/sessions", async (AppDbContext db, CancellationToken ct) => await db.Restaurants.AsNoTracking()
            .Where(r => r.LinkedWhatsAppRequested)
            .Select(r => new { r.Id, ActiveSince = r.LinkedWhatsAppActiveSince, GroupId = r.LinkedWhatsAppGroupId }).ToListAsync(ct));

        api.MapPost("/sessions/{rid:int}/messages", async (int rid, BridgeMessage input, AppDbContext db,
            TimeProvider clock, MessageProcessingService messages, CancellationToken ct) =>
        {
            var restaurant = await db.Restaurants.AsNoTracking().SingleOrDefaultAsync(r => r.Id == rid && r.LinkedWhatsAppRequested, ct);
            if (restaurant?.LinkedWhatsAppActiveSince is not { } active) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(input.Id) || input.Id.Length > 180 || input.From is not { Length: >= 6 and <= 15 }
                || !input.From.All(char.IsAsciiDigit) || input.Type is not ("text" or "audio") || input.Text?.Length > 4096)
                return Results.BadRequest();
            var now = clock.GetUtcNow();
            // WhatsApp timestamps have second precision. Recovery is limited to chats still unread in the last 30 minutes.
            if (input.Timestamp.ToUnixTimeSeconds() < active.ToUnixTimeSeconds() || input.Timestamp < now.AddMinutes(-30)
                || input.Timestamp > now.AddMinutes(2)) return Results.NoContent();

            var message = new IncomingMessage($"web:{rid}:{input.Id}", restaurant.WhatsAppPhoneNumberId, input.From,
                null, input.Type, input.Text, input.Timestamp, input.Type == "audio" ? input.Id : null,
                FromLinkedDevice: true);
            await messages.ProcessLinkedAsync(message, ct);
            return Results.NoContent();
        });

        api.MapGet("/sessions/{rid:int}/alerts", async (int rid, AppDbContext db, CancellationToken ct) =>
        {
            var restaurant = await db.Restaurants.AsNoTracking().SingleOrDefaultAsync(r => r.Id == rid && r.LinkedWhatsAppRequested, ct);
            if (restaurant?.LinkedWhatsAppActiveSince is not { } active || restaurant.LinkedWhatsAppGroupId is not { } group)
                return Results.NotFound();
            var orders = await db.Orders.AsNoTracking().Include(o => o.Items)
                .Where(o => o.RestaurantId == rid && o.ConfirmedAt >= active && o.LinkedGroupAlertSentAt == null
                    && o.Status != OrderStatus.Cancelled && !o.Phone.StartsWith(OperationsEndpoints.SimulatorPhonePrefix))
                .OrderBy(o => o.ConfirmedAt).ThenBy(o => o.Id).Take(20).ToListAsync(ct);
            return Results.Ok(orders.Select(o => new { o.Id, GroupId = group, Text = GroupTicket(o, restaurant.Currency) }));
        });

        api.MapPost("/sessions/{rid:int}/alerts/{orderId:int}/sent", async (int rid, int orderId, AppDbContext db,
            TimeProvider clock, CancellationToken ct) =>
        {
            var order = await db.Orders.SingleOrDefaultAsync(o => o.Id == orderId && o.RestaurantId == rid && o.ConfirmedAt != null, ct);
            if (order is null) return Results.NotFound();
            if (order.LinkedGroupAlertSentAt is null)
            {
                order.LinkedGroupAlertSentAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
            }
            return Results.NoContent();
        });
    }

    private static string GroupTicket(Order order, string currency) =>
        $"🔔 *NEW ORDER #{order.Id}* ({OrderFormatter.TypeText(order.Type)})\n" +
        string.Join('\n', order.Items.Select(i => $"{i.Quantity} × {i.Name}")) +
        $"\n*Total: {currency} {Money.Format(order.Total)}*\nOpen ChatServe → Orders for the full ticket.";

    private static bool ConnectorUnavailable(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested;

    private static IResult ConnectorProblem() => Results.Problem(
        "The WhatsApp Web connector is unavailable or the phone is disconnected. Check the connection and try again.",
        statusCode: StatusCodes.Status503ServiceUnavailable);

    public sealed record GroupInput(string? GroupId);
    public sealed record StaffNumbersInput(string? StaffNumbers);
    public sealed record BridgeMessage(string? Id, string? From, string? Type, string? Text, DateTimeOffset Timestamp);
}

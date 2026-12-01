using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ChatServe.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ChatServe.Api.Tests;

public class LinkedWhatsAppTests
{
    [Fact]
    public async Task Connected_phone_can_enable_replies_without_a_kitchen_group()
    {
        var handler = new BridgeStatusHandler();
        var (factory, dashboard) = await DashboardApiTests.LoggedInAsync(new() { BridgeHandler = handler });
        await using var _ = factory;
        var rid = await DashboardApiTests.RestaurantIdAsync(dashboard);
        var route = $"/api/restaurants/{rid}/linked-whatsapp";

        Assert.Equal(HttpStatusCode.NotFound, (await dashboard.PostAsync($"{route}/enable", null)).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var restaurant = await db.Restaurants.SingleAsync(r => r.Id == rid);
            restaurant.LinkedWhatsAppRequested = true;
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await dashboard.PostAsync($"{route}/enable", null)).StatusCode);
        handler.State = "connected";
        Assert.Equal(HttpStatusCode.NoContent, (await dashboard.PostAsync($"{route}/enable", null)).StatusCode);
        var setup = await dashboard.GetFromJsonAsync<JsonElement>(route);
        Assert.True(setup.GetProperty("active").GetBoolean());
        Assert.Equal(JsonValueKind.Null, setup.GetProperty("groupId").ValueKind);
    }

    [Fact]
    public async Task Bridge_only_lists_pending_confirmed_orders_for_the_linked_restaurant()
    {
        var (factory, dashboard) = await DashboardApiTests.LoggedInAsync();
        await using var _ = factory;
        var rid = await DashboardApiTests.RestaurantIdAsync(dashboard);
        using var bridge = factory.CreateClient();
        const string sessions = "/api/internal/linked-whatsapp/sessions";
        Assert.Equal(HttpStatusCode.Unauthorized, (await bridge.GetAsync(sessions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await dashboard.GetAsync(sessions)).StatusCode);
        bridge.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DashboardApiTests.BridgeSecret);

        var path = $"{sessions}/{rid}/alerts";
        Assert.Equal(HttpStatusCode.NotFound, (await bridge.GetAsync(path)).StatusCode);

        int id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var restaurant = await db.Restaurants.SingleAsync(r => r.Id == rid);
            var now = DateTimeOffset.UtcNow;
            restaurant.LinkedWhatsAppRequested = true;
            restaurant.LinkedWhatsAppActiveSince = now.AddMinutes(-5);
            restaurant.LinkedWhatsAppGroupId = "120123456789@g.us";

            Order Ticket(int restaurantId, string phone, DateTimeOffset? confirmedAt) => new()
            {
                RestaurantId = restaurantId, Phone = phone, CustomerName = "Private customer", ConfirmedAt = confirmedAt,
                Total = 900, Items = [new OrderItem { Name = "Biryani", Quantity = 2 }],
            };
            var ready = Ticket(rid, "923001234567", now);
            db.Orders.AddRange(ready, Ticket(rid, "923001234568", null), Ticket(rid, "000001234568", now),
                Ticket(rid, "923001234569", now.AddHours(-1)), Ticket(rid + 1, "923001234570", now));
            await db.SaveChangesAsync();
            id = ready.Id;
        }

        var order = Assert.Single((await bridge.GetFromJsonAsync<JsonElement[]>(path))!);
        Assert.Equal(id, order.GetProperty("id").GetInt32());
        Assert.Equal("120123456789@g.us", order.GetProperty("groupId").GetString());
        var text = order.GetProperty("text").GetString();
        Assert.Contains($"NEW ORDER #{id}", text);
        Assert.Contains("Biryani", text);
        Assert.DoesNotContain("Private customer", text);
        Assert.Equal(HttpStatusCode.NotFound, (await bridge.PostAsync($"{sessions}/{rid + 1}/alerts/{id}/sent", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await bridge.PostAsync($"{path}/{id}/sent", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await bridge.PostAsync($"{path}/{id}/sent", null)).StatusCode);
        Assert.Empty((await bridge.GetFromJsonAsync<JsonElement[]>(path))!);
    }

    private sealed class BridgeStatusHandler : HttpMessageHandler
    {
        public string State { get; set; } = "qr";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { state = State }) });
    }
}

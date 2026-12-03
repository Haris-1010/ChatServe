using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ChatServe.Api.Ai;
using ChatServe.Api.Data;
using ChatServe.Api.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ChatServe.Api.Tests;

public class LinkedWhatsAppTests
{
    [Fact]
    public async Task Saved_product_photo_is_sent_with_an_emoji_free_reply_and_price_caption()
    {
        using var openAi = new ScriptedOpenAi();
        var (factory, dashboard) = await DashboardApiTests.LoggedInAsync(new DashboardApiTests.Factory { OpenAiHandler = openAi });
        await using var _ = factory;
        (await dashboard.PutAsJsonAsync("/api/settings", new
        {
            values = new Dictionary<string, string> { ["Voice:OpenAiApiKey"] = "test-shared-openai-key" },
        })).EnsureSuccessStatusCode();
        var rid = await DashboardApiTests.RestaurantIdAsync(dashboard);
        int itemId;
        var now = DateTimeOffset.UtcNow;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var restaurant = await db.Restaurants.SingleAsync(r => r.Id == rid);
            restaurant.LinkedWhatsAppRequested = true;
            restaurant.LinkedWhatsAppActiveSince = now.AddMinutes(-5);
            restaurant.Currency = "Rs";
            var item = new MenuItem { RestaurantId = rid, Category = "Belts", Name = "Waxed Tan Belt", Price = 1789 };
            db.MenuItems.Add(item);
            await db.SaveChangesAsync();
            itemId = item.Id;
        }

        var path = $"/api/restaurants/{rid}/menu/{itemId}/photo";
        Assert.Equal(HttpStatusCode.BadRequest, (await dashboard.PutAsync(path, new StringContent("not a photo"))).StatusCode);
        var data = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+2lcEAAAAASUVORK5CYII=");
        using var file = new ByteArrayContent(data);
        Assert.Equal(HttpStatusCode.NoContent, (await dashboard.PutAsync(path, file)).StatusCode);
        Assert.Equal(data, await dashboard.GetByteArrayAsync(path));

        openAi.ToolCall(RestaurantTools.ShowProductPhotos, new { item_codes = new[] { $"M{itemId}" } });
        openAi.Reply("Ji, ye Waxed Tan Belt hai. 😊");
        using var bridge = factory.CreateClient();
        bridge.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DashboardApiTests.BridgeSecret);
        var reply = await bridge.PostAsJsonAsync($"/api/internal/linked-whatsapp/sessions/{rid}/messages",
            new { id = "photo-request", from = "923041112222", type = "text", text = "belt dikha do", timestamp = now });
        Assert.Equal(HttpStatusCode.NoContent, reply.StatusCode);
        Assert.Equal(2, openAi.Requests.Count);
        Assert.All(openAi.Keys, key => Assert.Equal("test-shared-openai-key", key));
        var request = openAi.Requests[0];
        Assert.Equal("gpt-4.1-mini", request.GetProperty("model").GetString());
        Assert.False(request.GetProperty("parallel_tool_calls").GetBoolean());
        var photoTool = Assert.Single(request.GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("function")).Where(tool => tool.GetProperty("name").GetString() == RestaurantTools.ShowProductPhotos));
        Assert.True(photoTool.GetProperty("strict").GetBoolean());
        Assert.DoesNotContain(photoTool.GetProperty("parameters").GetProperty("properties").GetProperty("item_codes").EnumerateObject(),
            property => property.NameEquals("maxItems"));
        var toolResult = openAi.Requests[1].GetProperty("messages").EnumerateArray().Last();
        Assert.Equal("tool", toolResult.GetProperty("role").GetString());
        Assert.Equal("call_1", toolResult.GetProperty("tool_call_id").GetString());
        Assert.Equal("Ji, ye Waxed Tan Belt hai.", Assert.Single(factory.WhatsApp.Sent).Body);
        var photo = Assert.Single(factory.WhatsApp.Images);
        Assert.Equal("Waxed Tan Belt — Rs 1,789", photo.Caption);
        Assert.Equal("image/png", photo.Image.MimeType);
        Assert.Equal(data, photo.Image.Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirmed_orders_alert_saved_staff_numbers_with_or_without_a_group(bool groupEnabled)
    {
        var (factory, dashboard) = await DashboardApiTests.LoggedInAsync();
        await using var _ = factory;
        var rid = await DashboardApiTests.RestaurantIdAsync(dashboard);
        var route = $"/api/restaurants/{rid}/linked-whatsapp";
        const string customerPhone = "923041112222";
        const string group = "120123456789@g.us";
        var now = DateTimeOffset.UtcNow;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var restaurant = await db.Restaurants.SingleAsync(r => r.Id == rid);
            restaurant.LinkedWhatsAppRequested = true;
            restaurant.LinkedWhatsAppActiveSince = now.AddMinutes(-5);
            restaurant.LinkedWhatsAppGroupId = group;
            var customer = new Customer { RestaurantId = rid, Phone = customerPhone };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            db.Orders.Add(new Order
            {
                RestaurantId = rid, CustomerId = customer.Id, Phone = customerPhone, CustomerName = "Test customer",
                Status = OrderStatus.PendingConfirmation, Type = OrderType.Takeaway, CreatedAt = now, UpdatedAt = now,
                Total = 900, Items = [new OrderItem { Name = "Biryani", Quantity = 2 }],
            });
            await db.SaveChangesAsync();
        }

        var bad = await dashboard.PutAsJsonAsync($"{route}/staff-numbers", new { staffNumbers = "03001234567" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var save = await dashboard.PutAsJsonAsync($"{route}/staff-numbers",
            new { staffNumbers = "+92 300 1234567, +92 333 1234567, 923001234567" });
        save.EnsureSuccessStatusCode();
        Assert.Equal("923001234567,923331234567", (await save.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("staffNumbers").GetString());
        if (!groupEnabled)
            Assert.Equal(HttpStatusCode.NoContent, (await dashboard.PutAsJsonAsync($"{route}/group", new { groupId = (string?)null })).StatusCode);

        using var bridge = factory.CreateClient();
        bridge.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DashboardApiTests.BridgeSecret);
        var confirm = await bridge.PostAsJsonAsync($"/api/internal/linked-whatsapp/sessions/{rid}/messages",
            new { id = "test-confirm", from = customerPhone, type = "text", text = "confirm", timestamp = now });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        Assert.Equal(new[] { "923001234567", "923331234567" }, factory.WhatsApp.Sent
            .Where(message => message.Body.Contains("NEW ORDER")).Select(message => message.To));
        var alerts = await bridge.GetAsync($"/api/internal/linked-whatsapp/sessions/{rid}/alerts");
        Assert.Equal(groupEnabled ? HttpStatusCode.OK : HttpStatusCode.NotFound, alerts.StatusCode);
        if (groupEnabled)
            Assert.Equal(group, Assert.Single((await alerts.Content.ReadFromJsonAsync<JsonElement[]>())!).GetProperty("groupId").GetString());
    }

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

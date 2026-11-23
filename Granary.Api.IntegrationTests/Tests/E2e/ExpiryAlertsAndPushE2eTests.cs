using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Enums;
using Granary.Api.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class ExpiryAlertsAndPushE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przepływ ADR 0003: deterministyczne tyknięcia czasu od T-4 do T-0, deduplikacja alertów, lokalizacja WebPush z akcją /magazyn, usuwanie wygasłych subskrypcji (410), wygaszanie po zużyciu oraz czyszczenie historii &gt; 6 mies. z odpięciem powiadomień.
    /// </summary>
    [Fact]
    public async Task ExpiryAlertsAndPush_DeterministicTimeline_LocalizesPrunes410AndPurgesOldHistory()
    {
        // Arrange
        var tMinus4 = new DateTimeOffset(2031, 3, 10, 8, 0, 0, TimeSpan.Zero);
        var expiryDay = new DateOnly(2031, 3, 14);

        await using var pushFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["Vapid:Subject"] = "mailto:alerts@granary.test",
            ["Vapid:PublicKey"] = "test-vapid-public-key",
            ["Vapid:PrivateKey"] = "test-vapid-private-key"
        });

        var timeProvider = pushFactory.Services.GetRequiredService<ConfigurableTimeProvider>();
        var fakePush = pushFactory.Services.GetRequiredService<FakeWebPushTransport>();
        timeProvider.SetUtcNow(tMinus4);

        var (_, plUser) = await CreateUserClientAsync(language: "pl");
        var (_, enUser) = await CreateUserClientAsync(language: "en");
        var (_, optedOutUser) = await CreateUserClientAsync(language: "pl", expiryNotifications: false);

        using var plClient = CreateClientForUser(plUser, "User", pushFactory);
        using var enClient = CreateClientForUser(enUser, "User", pushFactory);
        using var optedOutClient = CreateClientForUser(optedOutUser, "User", pushFactory);

        var runTag = $"ALRT-{Guid.NewGuid():N}"[..14];
        var plEndpointOk = $"https://push.granary.test/{runTag}/pl-ok";
        var plEndpointExpired = $"https://push.granary.test/{runTag}/pl-410";
        var plEndpointFailed = $"https://push.granary.test/{runTag}/pl-500";
        var enEndpointOk = $"https://push.granary.test/{runTag}/en-ok";
        var optedOutEndpoint = $"https://push.granary.test/{runTag}/opted-out";

        fakePush.MarkEndpointExpired(plEndpointExpired);
        fakePush.MarkEndpointFailed(plEndpointFailed);

        await Data.CreatePushSubscriptionAsync(plUser.Id, plEndpointOk);
        await Data.CreatePushSubscriptionAsync(plUser.Id, plEndpointExpired);
        await Data.CreatePushSubscriptionAsync(plUser.Id, plEndpointFailed);
        await Data.CreatePushSubscriptionAsync(enUser.Id, enEndpointOk);
        await Data.CreatePushSubscriptionAsync(optedOutUser.Id, optedOutEndpoint);

        var enLangId = await Data.GetLanguageIdAsync("en");
        var p3Days = await Data.CreateProductAsync(name: $"{runTag}-Jogurt");
        var pToday = await Data.CreateProductAsync(name: $"{runTag}-Chleb");
        var pTomorrow = await Data.CreateProductAsync(name: $"{runTag}-Maslo");
        await Data.AddProductTranslationAsync(p3Days.Id, enLangId, $"{runTag}-Yogurt", "pcs");
        await Data.AddProductTranslationAsync(pToday.Id, enLangId, $"{runTag}-Bread", "pcs");
        await Data.AddProductTranslationAsync(pTomorrow.Id, enLangId, $"{runTag}-Butter", "pcs");

        var expStr = expiryDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(HttpStatusCode.OK, (await plClient.PostAsJsonAsync("/api/pantry/items", new { productId = p3Days.Id, quantity = 1m, location = "Fridge", expirationDate = expStr })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await enClient.PostAsJsonAsync("/api/pantry/items", new { productId = p3Days.Id, quantity = 1m, location = "Fridge", expirationDate = expStr })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await optedOutClient.PostAsJsonAsync("/api/pantry/items", new { productId = p3Days.Id, quantity = 1m, location = "Fridge", expirationDate = expStr })).StatusCode);

        // Act & Assert — T-4: nothing due
        var summaryT4 = await RunTickAsync(pushFactory);
        Assert.Equal(0, summaryT4.NotificationsCreated);
        Assert.Empty(fakePush.SentMessages);

        // T-3: 3 notifications created, 2 pushes sent, 410 pruned, transient 500 kept
        timeProvider.Advance(TimeSpan.FromDays(1));
        var summaryT3 = await RunTickAsync(pushFactory);
        Assert.Equal(3, summaryT3.NotificationsCreated);
        Assert.Equal(2, summaryT3.PushMessagesDelivered);
        Assert.Equal(1, summaryT3.ExpiredSubscriptionsRemoved);

        var t3Messages = fakePush.SentMessages.ToList();
        var enPayload = JsonElement.Parse(Assert.Single(t3Messages, m => m.Endpoint == enEndpointOk).JsonPayload).GetProperty("notification");
        Assert.Equal("Granary: Product expiring soon!", enPayload.GetProperty("title").GetString());
        Assert.Equal($"{runTag}-Yogurt expires in 3 days", enPayload.GetProperty("body").GetString());
        Assert.Equal("/magazyn", enPayload.GetProperty("data").GetProperty("onActionClick").GetProperty("default").GetProperty("url").GetString());

        var plPayload = JsonElement.Parse(Assert.Single(t3Messages, m => m.Endpoint == plEndpointOk).JsonPayload).GetProperty("notification");
        Assert.Equal("Granary: Ważność produktu!", plPayload.GetProperty("title").GetString());
        Assert.Equal($"{runTag}-Jogurt traci ważność za 3 dni", plPayload.GetProperty("body").GetString());

        Assert.False(await Persistence.QueryAsync(db => db.DevicePushSubscriptions.AnyAsync(s => s.Endpoint == plEndpointExpired)));
        Assert.True(await Persistence.QueryAsync(db => db.DevicePushSubscriptions.AnyAsync(s => s.Endpoint == plEndpointFailed)));

        // T-2: zero duplicate pushes, live daysRemaining = 2, consume dismisses inbox notification
        fakePush.Reset();
        timeProvider.Advance(TimeSpan.FromDays(1));
        var summaryT2 = await RunTickAsync(pushFactory);
        Assert.Equal(0, summaryT2.NotificationsCreated);
        Assert.Empty(fakePush.SentMessages);

        using var enInboxT2Resp = await enClient.GetAsync("/api/profile/notifications?onlyUnread=true");
        var enNotifT2 = Assert.Single(JsonElement.Parse(await enInboxT2Resp.Content.ReadAsStringAsync()).EnumerateArray());
        Assert.Equal(2, enNotifT2.GetProperty("daysRemaining").GetInt32());
        var enPantryItemId = enNotifT2.GetProperty("pantryItemId").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await enClient.PostAsync($"/api/pantry/items/{enPantryItemId}/consume", null)).StatusCode);
        using var enInboxAfterConsume = await enClient.GetAsync("/api/profile/notifications?onlyUnread=true");
        Assert.Empty(JsonElement.Parse(await enInboxAfterConsume.Content.ReadAsStringAsync()).EnumerateArray());

        // T-0: today & tomorrow copy + transient endpoint recovery + >6m history purge keeping detached notifications
        timeProvider.Advance(TimeSpan.FromDays(2));
        var t0TodayStr = expiryDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var t0TomorrowStr = expiryDay.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal(HttpStatusCode.OK, (await enClient.PostAsJsonAsync("/api/pantry/items", new { productId = pToday.Id, quantity = 1m, location = "Fridge", expirationDate = t0TodayStr })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await plClient.PostAsJsonAsync("/api/pantry/items", new { productId = pToday.Id, quantity = 1m, location = "Fridge", expirationDate = t0TodayStr })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await enClient.PostAsJsonAsync("/api/pantry/items", new { productId = pTomorrow.Id, quantity = 1m, location = "Fridge", expirationDate = t0TomorrowStr })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await plClient.PostAsJsonAsync("/api/pantry/items", new { productId = pTomorrow.Id, quantity = 1m, location = "Fridge", expirationDate = t0TomorrowStr })).StatusCode);

        var oldResolved = await Data.CreatePantryItemAsync(
            plUser.Id,
            pToday.Id,
            status: PantryItemStatus.Consumed,
            resolvedAt: timeProvider.GetUtcNow().UtcDateTime.AddMonths(-7));
        var recentResolved = await Data.CreatePantryItemAsync(
            plUser.Id,
            pTomorrow.Id,
            status: PantryItemStatus.Wasted,
            resolvedAt: timeProvider.GetUtcNow().UtcDateTime.AddMonths(-2));
        var oldNotification = await Data.CreateNotificationAsync(plUser.Id, pantryItemId: oldResolved.Id, productName: "Old");

        var summaryT0 = await RunTickAsync(pushFactory);
        Assert.Equal(4, summaryT0.NotificationsCreated);
        Assert.Equal(6, summaryT0.PushMessagesDelivered);
        Assert.True(summaryT0.HistoryItemsPurged >= 1);

        var t0Bodies = fakePush.SentMessages
            .Select(m => (m.Endpoint, Body: JsonElement.Parse(m.JsonPayload).GetProperty("notification").GetProperty("body").GetString()))
            .ToList();
        Assert.Contains(t0Bodies, x => x.Endpoint == enEndpointOk && x.Body == $"{runTag}-Bread expires today!");
        Assert.Contains(t0Bodies, x => x.Endpoint == plEndpointFailed && x.Body == $"{runTag}-Chleb traci ważność dzisiaj!");
        Assert.Contains(t0Bodies, x => x.Endpoint == enEndpointOk && x.Body == $"{runTag}-Butter expires tomorrow!");
        Assert.Contains(t0Bodies, x => x.Endpoint == plEndpointOk && x.Body == $"{runTag}-Maslo traci ważność jutro!");

        await Persistence.AssertEntityDeletedAsync<PantryItem>(oldResolved.Id);
        await Persistence.AssertEntityExistsAsync<PantryItem>(recentResolved.Id);
        await Persistence.AssertNotificationDetachedAsync(oldNotification.Id);
    }

    private static async Task<ExpiryAlertRunSummary> RunTickAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> hostFactory)
    {
        await using var scope = hostFactory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<INotificationService>();
        return await service.ProcessDueExpiryAlertsAsync();
    }
}

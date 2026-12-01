using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class GetNotificationsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pobranie powiadomień leniwie generuje zaległe alerty 3-dniowe, liczy bieżące daysRemaining z TimeProvidera i filtruje po onlyUnread.
    /// </summary>
    [Fact]
    public async Task GetNotifications_LazySyncAndOnlyUnreadFilter_Return200()
    {
        // Arrange
        var now = new DateTimeOffset(2031, 4, 10, 9, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(now);

        var (client, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync(name: "Jogurt naturalny");
        var expiringItem = await Data.CreatePantryItemAsync(
            user.Id,
            product.Id,
            expirationDate: new DateOnly(2031, 4, 12));
        await Data.CreateNotificationAsync(user.Id, productName: "Stare odczytane", daysRemaining: 1, isRead: true);

        // Act
        using var response = await client.GetAsync("/api/profile/notifications?onlyUnread=true");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var alert = Assert.Single(items);
        Assert.Equal(expiringItem.Id, alert.GetProperty("pantryItemId").GetGuid());
        Assert.Equal(2, alert.GetProperty("daysRemaining").GetInt32());
        Assert.False(alert.GetProperty("isRead").GetBoolean());
    }

    /// <summary>
    /// Lista powiadomień jest ściśle izolowana per użytkownik: użytkownik A nie widzi alertów użytkownika B.
    /// </summary>
    [Fact]
    public async Task GetNotifications_UserIsolation_Return200()
    {
        // Arrange
        var (user1Client, user1) = await CreateUserClientAsync();
        var (_, user2) = await CreateUserClientAsync();
        await Data.CreateNotificationAsync(user1.Id, productName: "Mleko A", isRead: false);
        await Data.CreateNotificationAsync(user2.Id, productName: "Chleb B", isRead: false);

        // Act
        using var response = await user1Client.GetAsync("/api/profile/notifications?onlyUnread=false");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var single = Assert.Single(items);
        Assert.Equal("Mleko A", single.GetProperty("productName").GetString());
    }

    /// <summary>
    /// Nazwa produktu w powiadomieniu jest rozwiązywana dynamicznie na podstawie tłumaczeń produktu i języka żądania (zamiast zamrożonej nazwy z momentu utworzenia alertu).
    /// </summary>
    [Fact]
    public async Task GetNotifications_ResolvesProductNameDynamically_WhenLanguageSwitches()
    {
        // Arrange
        var now = new DateTimeOffset(2031, 4, 10, 9, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(now);

        var (client, user) = await CreateUserClientAsync(language: "pl");
        var enLangId = await Data.GetLanguageIdAsync("en");
        var product = await Data.CreateProductAsync(name: "Twaróg testowy");
        await Data.AddProductTranslationAsync(product.Id, enLangId, "Test Quark Cheese");
        var expiringItem = await Data.CreatePantryItemAsync(
            user.Id,
            product.Id,
            expirationDate: new DateOnly(2031, 4, 12));

        // First read in Polish (lazily creates notification with Polish fallback stored in DB)
        using var plResp = await client.GetAsync("/api/profile/notifications?onlyUnread=true");
        Assert.Equal(HttpStatusCode.OK, plResp.StatusCode);
        var plAlert = Assert.Single(JsonElement.Parse(await plResp.Content.ReadAsStringAsync()).EnumerateArray());
        Assert.Equal(expiringItem.Id, plAlert.GetProperty("pantryItemId").GetGuid());
        Assert.Equal("Twaróg testowy", plAlert.GetProperty("productName").GetString());

        // Second read with Accept-Language: en resolves the same notification dynamically in English
        using var enReq = new HttpRequestMessage(HttpMethod.Get, "/api/profile/notifications?onlyUnread=true");
        enReq.Headers.AcceptLanguage.ParseAdd("en");
        using var enResp = await client.SendAsync(enReq);

        // Assert
        Assert.Equal(HttpStatusCode.OK, enResp.StatusCode);
        var enAlert = Assert.Single(JsonElement.Parse(await enResp.Content.ReadAsStringAsync()).EnumerateArray());
        Assert.Equal("Test Quark Cheese", enAlert.GetProperty("productName").GetString());
    }

    /// <summary>
    /// Anonimowe pobranie skrzynki powiadomień zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetNotifications_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/profile/notifications");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.Enums;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.PantryItems;

public sealed class GetPantryStatsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Statystyki Zero-Waste poprawnie wyliczają procent uratowanej żywności z bieżącego miesiąca z izolacją per użytkownik.
    /// </summary>
    [Fact]
    public async Task GetPantryStats_CurrentMonthResolvedItems_Return200()
    {
        // Arrange
        var now = new DateTimeOffset(2031, 6, 15, 12, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(now);

        var (client, user) = await CreateUserClientAsync();
        var (_, otherUser) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();

        await Data.CreatePantryItemAsync(user.Id, product.Id, status: PantryItemStatus.Consumed, resolvedAt: now.UtcDateTime.AddDays(-1));
        await Data.CreatePantryItemAsync(user.Id, product.Id, status: PantryItemStatus.Consumed, resolvedAt: now.UtcDateTime.AddDays(-2));
        await Data.CreatePantryItemAsync(user.Id, product.Id, status: PantryItemStatus.Wasted, resolvedAt: now.UtcDateTime.AddDays(-3));
        await Data.CreatePantryItemAsync(otherUser.Id, product.Id, status: PantryItemStatus.Wasted, resolvedAt: now.UtcDateTime);

        // Act
        using var response = await client.GetAsync("/api/pantry/items/stats");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(2, dto.GetProperty("consumedCount").GetInt32());
        Assert.Equal(1, dto.GetProperty("wastedCount").GetInt32());
        Assert.Equal(66.67m, dto.GetProperty("percentage").GetDecimal());
    }

    /// <summary>
    /// Gdy w bieżącym miesiącu brak rozliczonych pozycji, wskaźnik uratowania żywności wynosi 100%.
    /// </summary>
    [Fact]
    public async Task GetPantryStats_NoResolvedItems_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.GetAsync("/api/pantry/items/stats");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0, dto.GetProperty("consumedCount").GetInt32());
        Assert.Equal(0, dto.GetProperty("wastedCount").GetInt32());
        Assert.Equal(100m, dto.GetProperty("percentage").GetDecimal());
    }

    /// <summary>
    /// Anonimowe pobranie statystyk Zero-Waste zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetPantryStats_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/pantry/items/stats");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

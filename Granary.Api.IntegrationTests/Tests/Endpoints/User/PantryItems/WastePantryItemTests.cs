using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.PantryItems;

public sealed class WastePantryItemTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Oznaczenie produktu jako zmarnowany zmienia status na Wasted, zapisuje ResolvedAt oraz wygasza nieodczytane powiadomienia.
    /// </summary>
    [Fact]
    public async Task WastePantryItem_OwnedActiveItem_Return200()
    {
        // Arrange
        var fixedNow = new DateTimeOffset(2031, 7, 11, 16, 30, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(fixedNow);

        var (client, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        var item = await Data.CreatePantryItemAsync(user.Id, product.Id);
        var alert = await Data.CreateNotificationAsync(user.Id, pantryItemId: item.Id, isRead: false);

        // Act
        using var response = await client.PostAsync($"/api/pantry/items/{item.Id}/waste", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await Persistence.QueryAsync(db =>
            db.PantryItems.AsNoTracking().SingleAsync(pi => pi.Id == item.Id));
        Assert.Equal(PantryItemStatus.Wasted, updated.Status);
        Assert.Equal(fixedNow.UtcDateTime, updated.ResolvedAt);

        var alertRead = await Persistence.QueryAsync(db =>
            db.Notifications.Where(n => n.Id == alert.Id).Select(n => n.IsRead).SingleAsync());
        Assert.True(alertRead);
    }

    /// <summary>
    /// Próba oznaczenia cudzego lub nieistniejącego produktu jako zmarnowany zwraca 404 PantryItem.NotFound.
    /// </summary>
    [Fact]
    public async Task WastePantryItem_OtherUsersItem_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        var ownersItem = await Data.CreatePantryItemAsync(owner.Id, product.Id);

        // Act
        using var response = await otherClient.PostAsync($"/api/pantry/items/{ownersItem.Id}/waste", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "PantryItem.NotFound");
    }

    /// <summary>
    /// Anonimowe oznaczenie produktu jako zmarnowany zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task WastePantryItem_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsync($"/api/pantry/items/{Guid.NewGuid()}/waste", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

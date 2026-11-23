using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.PantryItems;

public sealed class DeletePantryItemTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Usunięcie pozycji ze spiżarni kasuje rekord, odpina powiązane powiadomienia (PantryItemId = null) i czyści osierocony produkt własny.
    /// </summary>
    [Fact]
    public async Task DeletePantryItem_OwnedItemDetachesNotifications_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var customProduct = await Data.CreateProductAsync(createdByUserId: user.Id);
        var item = await Data.CreatePantryItemAsync(user.Id, customProduct.Id);
        var alert = await Data.CreateNotificationAsync(user.Id, pantryItemId: item.Id);

        // Act
        using var response = await client.DeleteAsync($"/api/pantry/items/{item.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<PantryItem>(item.Id);
        await Persistence.AssertEntityDeletedAsync<Product>(customProduct.Id);
        await Persistence.AssertNotificationDetachedAsync(alert.Id);
    }

    /// <summary>
    /// Próba usunięcia cudzej lub nieistniejącej pozycji ze spiżarni zwraca 404 PantryItem.NotFound.
    /// </summary>
    [Fact]
    public async Task DeletePantryItem_OtherUsersItem_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        var ownersItem = await Data.CreatePantryItemAsync(owner.Id, product.Id);

        // Act
        using var response = await otherClient.DeleteAsync($"/api/pantry/items/{ownersItem.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "PantryItem.NotFound");
    }

    /// <summary>
    /// Anonimowe usunięcie pozycji ze spiżarni zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task DeletePantryItem_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.DeleteAsync($"/api/pantry/items/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

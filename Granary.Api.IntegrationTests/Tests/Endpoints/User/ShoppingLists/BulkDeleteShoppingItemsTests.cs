using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class BulkDeleteShoppingItemsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Masowe usunięcie wybranych pozycji kasuje zaznaczone rekordy i pozostawia pozostałe pozycje na liście.
    /// </summary>
    [Fact]
    public async Task BulkDeleteShoppingItems_SelectedOwnedItems_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);
        var item1 = await Data.CreateShoppingListItemAsync(list.Id, name: "Mleko");
        var item2 = await Data.CreateShoppingListItemAsync(list.Id, name: "Jajka");
        var keptItem = await Data.CreateShoppingListItemAsync(list.Id, name: "Chleb");

        // Act
        using var response = await client.PostAsJsonAsync(
            $"/api/shopping-lists/{list.Id}/items/bulk-delete",
            new[] { item1.Id, item2.Id });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<ShoppingListItem>(item1.Id);
        await Persistence.AssertEntityDeletedAsync<ShoppingListItem>(item2.Id);
        await Persistence.AssertEntityExistsAsync<ShoppingListItem>(keptItem.Id);
    }

    /// <summary>
    /// Przekazanie pustej tablicy identyfikatorów zwraca 400 ShoppingList.NoItemsSelected.
    /// </summary>
    [Fact]
    public async Task BulkDeleteShoppingItems_EmptyIds_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);

        // Act
        using var response = await client.PostAsJsonAsync(
            $"/api/shopping-lists/{list.Id}/items/bulk-delete",
            Array.Empty<Guid>());

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "ShoppingList.NoItemsSelected");
    }

    /// <summary>
    /// Wywołanie bulk-delete na cudzej lub nieistniejącej liście zakupów zwraca 404 ShoppingList.NotFound.
    /// </summary>
    [Fact]
    public async Task BulkDeleteShoppingItems_OtherUsersList_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersList = await Data.CreateShoppingListAsync(owner.Id, isMain: true);

        // Act
        using var response = await otherClient.PostAsJsonAsync(
            $"/api/shopping-lists/{ownersList.Id}/items/bulk-delete",
            new[] { Guid.NewGuid() });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "ShoppingList.NotFound");
    }

    /// <summary>
    /// Anonimowe masowe usunięcie pozycji listy zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task BulkDeleteShoppingItems_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync(
            $"/api/shopping-lists/{Guid.NewGuid()}/items/bulk-delete",
            new[] { Guid.NewGuid() });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

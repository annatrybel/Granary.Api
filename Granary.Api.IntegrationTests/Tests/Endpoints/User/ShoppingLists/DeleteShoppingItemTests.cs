using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class DeleteShoppingItemTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Usunięcie własnej pozycji z listy zakupów trwale usuwa rekord z bazy danych.
    /// </summary>
    [Fact]
    public async Task DeleteShoppingItem_OwnedItem_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);
        var item = await Data.CreateShoppingListItemAsync(list.Id, name: "Masło");

        // Act
        using var response = await client.DeleteAsync($"/api/shopping-lists/{list.Id}/items/{item.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<ShoppingListItem>(item.Id);
    }

    /// <summary>
    /// Próba usunięcia pozycji z listy innego użytkownika lub nieistniejącej pozycji zwraca 404 ShoppingListItem.NotFound.
    /// </summary>
    [Fact]
    public async Task DeleteShoppingItem_OtherUsersItem_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersList = await Data.CreateShoppingListAsync(owner.Id, isMain: true);
        var ownersItem = await Data.CreateShoppingListItemAsync(ownersList.Id);

        // Act
        using var response = await otherClient.DeleteAsync($"/api/shopping-lists/{ownersList.Id}/items/{ownersItem.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "ShoppingListItem.NotFound");
    }

    /// <summary>
    /// Anonimowe usunięcie pozycji listy zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task DeleteShoppingItem_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.DeleteAsync($"/api/shopping-lists/{Guid.NewGuid()}/items/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

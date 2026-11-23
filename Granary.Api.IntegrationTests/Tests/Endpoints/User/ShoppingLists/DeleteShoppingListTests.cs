using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class DeleteShoppingListTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Usunięcie dodatkowej listy zakupów trwale usuwa listę wraz z jej pozycjami z bazy danych.
    /// </summary>
    [Fact]
    public async Task DeleteShoppingList_SecondaryOwnedList_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, name: "Do usunięcia", isMain: false);
        await Data.CreateShoppingListItemAsync(list.Id, name: "Chleb");

        // Act
        using var response = await client.DeleteAsync($"/api/shopping-lists/{list.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<ShoppingList>(list.Id);
    }

    /// <summary>
    /// Próba usunięcia głównej listy (IsMain = true) zostaje zablokowana konfliktem 409 ShoppingList.Conflict.
    /// </summary>
    [Fact]
    public async Task DeleteShoppingList_MainListProtected_Return409()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var mainList = await Data.CreateShoppingListAsync(user.Id, isMain: true);

        // Act
        using var response = await client.DeleteAsync($"/api/shopping-lists/{mainList.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "ShoppingList.Conflict");
    }

    /// <summary>
    /// Próba usunięcia cudzej lub nieistniejącej listy zakupów zwraca 404 ShoppingList.NotFound.
    /// </summary>
    [Fact]
    public async Task DeleteShoppingList_OtherUsersList_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersList = await Data.CreateShoppingListAsync(owner.Id, isMain: false);

        // Act
        using var response = await otherClient.DeleteAsync($"/api/shopping-lists/{ownersList.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "ShoppingList.NotFound");
    }

    /// <summary>
    /// Anonimowe usunięcie listy zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task DeleteShoppingList_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.DeleteAsync($"/api/shopping-lists/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

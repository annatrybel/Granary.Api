using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class UpdateShoppingItemTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Właściciel aktualizuje nazwę, ilość, jednostkę oraz status zakupu (IsBought) pozycji na liście.
    /// </summary>
    [Fact]
    public async Task UpdateShoppingItem_OwnedItem_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);
        var item = await Data.CreateShoppingListItemAsync(list.Id, name: "Chleb", quantity: 1m, unit: "szt.", isBought: false);

        // Act
        using var response = await client.PutAsJsonAsync($"/api/shopping-lists/{list.Id}/items/{item.Id}", new
        {
            name = "Chleb żytni",
            quantity = 2m,
            unit = "boch.",
            isBought = true
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Chleb żytni", dto.GetProperty("name").GetString());
        Assert.Equal(2m, dto.GetProperty("quantity").GetDecimal());
        Assert.Equal("boch.", dto.GetProperty("unit").GetString());
        Assert.True(dto.GetProperty("isBought").GetBoolean());
    }

    /// <summary>
    /// Niepoprawna ilość (&lt;= 0) podczas edycji pozycji zwraca błąd walidacji 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task UpdateShoppingItem_InvalidQuantity_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);
        var item = await Data.CreateShoppingListItemAsync(list.Id);

        // Act
        using var response = await client.PutAsJsonAsync($"/api/shopping-lists/{list.Id}/items/{item.Id}", new
        {
            quantity = 0m
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Quantity");
    }

    /// <summary>
    /// Próba edycji pozycji z listy innego użytkownika zwraca 404 ShoppingListItem.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateShoppingItem_OtherUsersItem_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersList = await Data.CreateShoppingListAsync(owner.Id, isMain: true);
        var ownersItem = await Data.CreateShoppingListItemAsync(ownersList.Id);

        // Act
        using var response = await otherClient.PutAsJsonAsync($"/api/shopping-lists/{ownersList.Id}/items/{ownersItem.Id}", new
        {
            isBought = true
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "ShoppingListItem.NotFound");
    }

    /// <summary>
    /// Anonimowa próba aktualizacji pozycji listy zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UpdateShoppingItem_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PutAsJsonAsync($"/api/shopping-lists/{Guid.NewGuid()}/items/{Guid.NewGuid()}", new
        {
            isBought = true
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

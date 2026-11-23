using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class AddShoppingItemsBulkTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Hurtowe dodawanie pozycji zwraca 201 Created z liczbą nowych pozycji i pomija duplikaty już obecne na liście.
    /// </summary>
    [Fact]
    public async Task AddShoppingItemsBulk_AddsNewAndSkipsDuplicates_Return201()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync(name: "Pomidor");
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);
        await Data.CreateShoppingListItemAsync(list.Id, productId: product.Id, name: product.Name);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items/bulk", new object[]
        {
            new { productId = product.Id, quantity = 1m, unit = "szt." },
            new { customName = "Bazylia", quantity = 1m, unit = "don." },
            new { customName = "Oliwa", quantity = 1m, unit = "but." }
        });

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, await response.Content.ReadFromJsonAsync<int>());
    }

    /// <summary>
    /// Niepoprawna ilość (&lt;= 0) w elemencie hurtowym zwraca błąd walidacji 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task AddShoppingItemsBulk_InvalidItemQuantity_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items/bulk", new object[]
        {
            new { customName = "Błędna ilość", quantity = 0m, unit = "szt." }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response);
    }

    /// <summary>
    /// Hurtowe dodanie pozycji do cudzej lub nieistniejącej listy zwraca 404 ShoppingList.NotFound.
    /// </summary>
    [Fact]
    public async Task AddShoppingItemsBulk_OtherUsersList_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersList = await Data.CreateShoppingListAsync(owner.Id, isMain: true);

        // Act
        using var response = await otherClient.PostAsJsonAsync($"/api/shopping-lists/{ownersList.Id}/items/bulk", new object[]
        {
            new { customName = "Mleko", quantity = 1m, unit = "l" }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "ShoppingList.NotFound");
    }

    /// <summary>
    /// Anonimowe hurtowe dodanie pozycji do listy zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task AddShoppingItemsBulk_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{Guid.NewGuid()}/items/bulk", new object[]
        {
            new { customName = "Mleko", quantity = 1m, unit = "l" }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

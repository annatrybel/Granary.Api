using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class GetShoppingListDetailsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Szczegóły listy zwracają przetłumaczone nazwy i jednostki produktów katalogowych w języku żądania.
    /// </summary>
    [Fact]
    public async Task GetShoppingListDetails_LocalizedItems_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var product = await Data.CreateProductAsync(name: "Masło");
        await Data.AddProductTranslationAsync(product.Id, enLangId, "Butter", "pack");

        var list = await Data.CreateShoppingListAsync(user.Id, name: "Weekend");
        await Data.CreateShoppingListItemAsync(list.Id, productId: product.Id, name: product.Name, quantity: 2m, unit: "szt.");

        // Act
        using var response = await client.GetAsync($"/api/shopping-lists/{list.Id}?lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Weekend", dto.GetProperty("name").GetString());
        var item = Assert.Single(dto.GetProperty("items").EnumerateArray());
        Assert.Equal("Butter", item.GetProperty("name").GetString());
        Assert.Equal("pack", item.GetProperty("unit").GetString());
    }

    /// <summary>
    /// Próba pobrania cudzej lub nieistniejącej listy zakupów zwraca 404 ShoppingList.NotFound (ochrona prywatności ADR 0001).
    /// </summary>
    [Fact]
    public async Task GetShoppingListDetails_OtherUsersList_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersList = await Data.CreateShoppingListAsync(owner.Id, name: "Prywatna");

        // Act
        using var response = await otherClient.GetAsync($"/api/shopping-lists/{ownersList.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "ShoppingList.NotFound");
    }

    /// <summary>
    /// Anonimowe pobranie szczegółów listy zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetShoppingListDetails_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync($"/api/shopping-lists/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

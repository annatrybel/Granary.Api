using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.ShoppingLists;

public sealed class AddShoppingItemTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Dodanie produktu z katalogu lub własnej nazwy zwraca 201 Created oraz przetłumaczoną nazwę dla wybranego języka.
    /// </summary>
    [Fact]
    public async Task AddShoppingItem_CatalogProductLocalized_Return201()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var product = await Data.CreateProductAsync(name: "Mleko");
        await Data.AddProductTranslationAsync(product.Id, enLangId, "Milk", "l");
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items?lang=en", new
        {
            productId = product.Id,
            quantity = 2m,
            unit = "l"
        });

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Milk", dto.GetProperty("name").GetString());
        Assert.Equal(2m, dto.GetProperty("quantity").GetDecimal());
    }

    /// <summary>
    /// Brak zarówno ProductId, jak i CustomName zwraca 400 ShoppingList.ProductNameRequired.
    /// </summary>
    [Fact]
    public async Task AddShoppingItem_MissingProductAndCustomName_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items", new
        {
            quantity = 1m,
            unit = "szt."
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "ShoppingList.ProductNameRequired");
    }

    /// <summary>
    /// Dodanie pozycji dla nieistniejącego produktu lub cudzego prywatnego produktu zwraca 404 Product.NotFound.
    /// </summary>
    [Fact]
    public async Task AddShoppingItem_UnknownOrOtherUsersProduct_Return404()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var (_, otherUser) = await CreateUserClientAsync();
        var privateProduct = await Data.CreateProductAsync(createdByUserId: otherUser.Id);
        var list = await Data.CreateShoppingListAsync(user.Id, isMain: true);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{list.Id}/items", new
        {
            productId = privateProduct.Id,
            quantity = 1m,
            unit = "szt."
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Product.NotFound");
    }

    /// <summary>
    /// Anonimowe dodanie pozycji do listy zakupów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task AddShoppingItem_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync($"/api/shopping-lists/{Guid.NewGuid()}/items", new
        {
            customName = "Chleb",
            quantity = 1m
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

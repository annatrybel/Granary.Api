using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Enums;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.PantryItems;

public sealed class UpdatePantryItemTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przeniesienie pozycji do lokalizacji zawierającej ten sam aktywny produkt scala ilości partii i usuwa duplikat.
    /// </summary>
    [Fact]
    public async Task UpdatePantryItem_MoveToOccupiedLocationStacksQuantity_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        var fridgeItem = await Data.CreatePantryItemAsync(user.Id, product.Id, quantity: 2m, location: StorageLocation.Fridge);
        var freezerDuplicate = await Data.CreatePantryItemAsync(user.Id, product.Id, quantity: 3m, location: StorageLocation.Freezer);

        // Act
        using var response = await client.PutAsJsonAsync($"/api/pantry/items/{fridgeItem.Id}", new
        {
            quantity = 4m,
            location = "Freezer",
            expirationDate = "2031-08-01"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(7m, dto.GetProperty("quantity").GetDecimal());
        Assert.Equal("Freezer", dto.GetProperty("storageLocation").GetString());
        await Persistence.AssertEntityDeletedAsync<PantryItem>(freezerDuplicate.Id);
    }

    /// <summary>
    /// Niepoprawna ilość (&lt;= 0) przy aktualizacji pozycji zwraca 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task UpdatePantryItem_ZeroQuantity_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        var item = await Data.CreatePantryItemAsync(user.Id, product.Id);

        // Act
        using var response = await client.PutAsJsonAsync($"/api/pantry/items/{item.Id}", new
        {
            quantity = 0m,
            location = "Fridge",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Quantity");
    }

    /// <summary>
    /// Próba edycji cudzej lub nieistniejącej pozycji spiżarni zwraca 404 PantryItem.NotFound (ochrona prywatności ADR 0001).
    /// </summary>
    [Fact]
    public async Task UpdatePantryItem_OtherUsersItem_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        var ownersItem = await Data.CreatePantryItemAsync(owner.Id, product.Id);

        // Act
        using var response = await otherClient.PutAsJsonAsync($"/api/pantry/items/{ownersItem.Id}", new
        {
            quantity = 5m,
            location = "Pantry",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "PantryItem.NotFound");
    }

    /// <summary>
    /// Anonimowa próba edycji pozycji w spiżarni zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UpdatePantryItem_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PutAsJsonAsync($"/api/pantry/items/{Guid.NewGuid()}", new
        {
            quantity = 1m,
            location = "Fridge",
            expirationDate = "2031-08-01"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Edycja nazwy produktu własnego (customowego) aktualizuje nazwę w katalogu właściciela, a dla produktu globalnego nazwa pozostaje nienaruszona.
    /// </summary>
    [Fact]
    public async Task UpdatePantryItem_CustomProductRenameUpdatesNameAndGlobalProductRemainsUnchanged_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var customProduct = await Data.CreateProductAsync(categoryId, name: "Stara nazwa", createdByUserId: user.Id);
        var globalProduct = await Data.CreateProductAsync(categoryId, name: "Globalne Mleko", createdByUserId: null);
        var customItem = await Data.CreatePantryItemAsync(user.Id, customProduct.Id);
        var globalItem = await Data.CreatePantryItemAsync(user.Id, globalProduct.Id);

        // Act
        using var customResp = await client.PutAsJsonAsync($"/api/pantry/items/{customItem.Id}", new
        {
            quantity = 2m,
            location = "Fridge",
            expirationDate = "2031-08-01",
            customProductName = "Nowa nazwa własna"
        });
        using var globalResp = await client.PutAsJsonAsync($"/api/pantry/items/{globalItem.Id}", new
        {
            quantity = 2m,
            location = "Fridge",
            expirationDate = "2031-08-01",
            customProductName = "Próba nadpisania globalnego"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, customResp.StatusCode);
        var customDto = JsonElement.Parse(await customResp.Content.ReadAsStringAsync());
        Assert.Equal("Nowa nazwa własna", customDto.GetProperty("productName").GetString());

        Assert.Equal(HttpStatusCode.OK, globalResp.StatusCode);
        var globalDto = JsonElement.Parse(await globalResp.Content.ReadAsStringAsync());
        Assert.Equal("Globalne Mleko", globalDto.GetProperty("productName").GetString());
    }
}

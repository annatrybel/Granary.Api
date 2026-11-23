using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.Enums;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.PantryItems;

public sealed class GetMyPantryItemsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pobranie spiżarni zwraca wyłącznie aktywne produkty właściciela z wybranej lokalizacji i w zadanym języku.
    /// </summary>
    [Fact]
    public async Task GetMyPantryItems_ActiveFilteredByLocationAndLocale_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var (_, otherUser) = await CreateUserClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var fridgeProduct = await Data.CreateProductAsync(name: "Ser twarogowy");
        await Data.AddProductTranslationAsync(fridgeProduct.Id, enLangId, "Cottage Cheese", "g");

        var fridgeItem = await Data.CreatePantryItemAsync(user.Id, fridgeProduct.Id, location: StorageLocation.Fridge);
        await Data.CreatePantryItemAsync(user.Id, fridgeProduct.Id, location: StorageLocation.Freezer);
        await Data.CreatePantryItemAsync(user.Id, fridgeProduct.Id, location: StorageLocation.Fridge, status: PantryItemStatus.Consumed);
        await Data.CreatePantryItemAsync(otherUser.Id, fridgeProduct.Id, location: StorageLocation.Fridge);

        // Act
        using var response = await client.GetAsync("/api/pantry/items?location=Fridge&lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var returned = Assert.Single(items);
        Assert.Equal(fridgeItem.Id, returned.GetProperty("id").GetGuid());
        Assert.Equal("Cottage Cheese", returned.GetProperty("productName").GetString());
    }

    /// <summary>
    /// Użytkownik z pustą spiżarnią otrzymuje pustą tablicę ze statusem 200 OK.
    /// </summary>
    [Fact]
    public async Task GetMyPantryItems_EmptyPantry_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.GetAsync("/api/pantry/items");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.Empty(items);
    }

    /// <summary>
    /// Anonimowe pobranie produktów ze spiżarni zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetMyPantryItems_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/pantry/items");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

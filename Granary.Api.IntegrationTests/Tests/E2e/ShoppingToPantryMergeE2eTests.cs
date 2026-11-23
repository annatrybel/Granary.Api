using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class ShoppingToPantryMergeE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przepływ od listy zakupów do spiżarni: lokalizacja listy głównej, masowy transfer produktów katalogowych i tekstowych do różnych lokalizacji, scalanie z istniejącymi partiami i zachowanie listy głównej.
    /// </summary>
    [Fact]
    public async Task ShoppingToPantry_LocalizedListTransfer_MergesSameLocationAndSeparatesLocations()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync(language: "en");
        var enLangId = await Data.GetLanguageIdAsync("en");
        var milk = await Data.CreateProductAsync(name: "Mleko", unit: "l", defaultShelfLifeDays: 5);
        await Data.AddProductTranslationAsync(milk.Id, enLangId, "Milk", "l");

        var existingFridgeMilk = await Data.CreatePantryItemAsync(
            user.Id,
            milk.Id,
            quantity: 1m,
            location: StorageLocation.Fridge,
            expirationDate: new DateOnly(2031, 10, 5));

        // Act
        using var listsResp = await client.GetAsync("/api/shopping-lists?lang=en-US");
        Assert.Equal(HttpStatusCode.OK, listsResp.StatusCode);
        var mainList = Assert.Single(JsonElement.Parse(await listsResp.Content.ReadAsStringAsync()).EnumerateArray());
        var mainListId = mainList.GetProperty("id").GetGuid();
        Assert.True(mainList.GetProperty("isMain").GetBoolean());

        using var addCatalogResp = await client.PostAsJsonAsync($"/api/shopping-lists/{mainListId}/items?lang=en-US", new
        {
            productId = milk.Id,
            quantity = 2m,
            unit = "l"
        });
        Assert.Equal(HttpStatusCode.Created, addCatalogResp.StatusCode);
        var catalogItem = JsonElement.Parse(await addCatalogResp.Content.ReadAsStringAsync());
        Assert.Equal("Milk", catalogItem.GetProperty("name").GetString());
        var catalogItemId = catalogItem.GetProperty("id").GetGuid();

        var customName = $"Lody_{Guid.NewGuid():N}"[..12];
        using var addFreeTextResp = await client.PostAsJsonAsync($"/api/shopping-lists/{mainListId}/items", new
        {
            customName,
            quantity = 3m,
            unit = "szt."
        });
        Assert.Equal(HttpStatusCode.Created, addFreeTextResp.StatusCode);
        var freeTextItemId = JsonElement.Parse(await addFreeTextResp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        using var transferFridgeResp = await client.PostAsJsonAsync($"/api/shopping-lists/{mainListId}/items/bulk-transfer", new
        {
            itemIds = new[] { catalogItemId },
            destinationLocation = "Fridge",
            defaultExpirationDate = "2031-10-12"
        });
        Assert.Equal(HttpStatusCode.OK, transferFridgeResp.StatusCode);

        using var transferFreezerResp = await client.PostAsJsonAsync($"/api/shopping-lists/{mainListId}/items/bulk-transfer", new
        {
            itemIds = new[] { freeTextItemId },
            destinationLocation = "Freezer",
            defaultExpirationDate = "2031-12-01"
        });
        Assert.Equal(HttpStatusCode.OK, transferFreezerResp.StatusCode);

        // Assert
        var mergedFridge = await Persistence.QueryAsync(db =>
            db.PantryItems.AsNoTracking().SingleAsync(p => p.Id == existingFridgeMilk.Id));
        Assert.Equal(3m, mergedFridge.Quantity);

        var freezerItems = await Persistence.QueryAsync(db =>
            db.PantryItems.AsNoTracking()
                .Include(p => p.Product)
                .Where(p => p.UserId == user.Id && p.StorageLocation == StorageLocation.Freezer)
                .ToListAsync());
        var freezerItem = Assert.Single(freezerItems);
        Assert.Equal(customName, freezerItem.Product.Name);
        Assert.Equal(3m, freezerItem.Quantity);

        using var afterDetailResp = await client.GetAsync($"/api/shopping-lists/{mainListId}?lang=en");
        Assert.Equal(HttpStatusCode.OK, afterDetailResp.StatusCode);
        var afterDetail = JsonElement.Parse(await afterDetailResp.Content.ReadAsStringAsync());
        Assert.True(afterDetail.GetProperty("isMain").GetBoolean());
        Assert.Empty(afterDetail.GetProperty("items").EnumerateArray());
    }
}

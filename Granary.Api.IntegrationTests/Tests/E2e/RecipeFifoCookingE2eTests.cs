using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class RecipeFifoCookingE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przepływ gotowania FIFO: dopasowanie SQL przepisów na podstawie stanu spiżarni, odliczanie partii od najwcześniej wygasających, pomijanie opcjonalnych i przypraw oraz aktualizacja metryk Zero-Waste.
    /// </summary>
    [Fact]
    public async Task RecipeFifoCooking_MatchesPantryDeductsFifoAndUpdatesZeroWasteStats()
    {
        // Arrange
        var now = new DateTimeOffset(2031, 6, 15, 10, 0, 0, TimeSpan.Zero);
        Factory.TimeProvider.SetUtcNow(now);

        var (client, user) = await CreateUserClientAsync();
        var normalCat = await Data.CreateCategoryAsync(isPantryStaple: false);
        var stapleCat = await Data.CreateCategoryAsync(isPantryStaple: true);

        var pasta = await Data.CreateProductAsync(normalCat.Id, "Makaron FIFO", unit: "g");
        var sauce = await Data.CreateProductAsync(normalCat.Id, "Sos pomidorowy", unit: "g");
        var basil = await Data.CreateProductAsync(normalCat.Id, "Bazylia", unit: "g");
        var salt = await Data.CreateProductAsync(stapleCat.Id, "Sól FIFO", unit: "g");

        var batchEarliest = await Data.CreatePantryItemAsync(
            user.Id,
            pasta.Id,
            quantity: 100m,
            location: StorageLocation.Pantry,
            expirationDate: new DateOnly(2031, 6, 17));
        var batchLater = await Data.CreatePantryItemAsync(
            user.Id,
            pasta.Id,
            quantity: 250m,
            location: StorageLocation.Fridge,
            expirationDate: new DateOnly(2031, 6, 25));
        var sauceBatch = await Data.CreatePantryItemAsync(
            user.Id,
            sauce.Id,
            quantity: 200m,
            location: StorageLocation.Fridge,
            expirationDate: new DateOnly(2031, 6, 20));
        var saltBatch = await Data.CreatePantryItemAsync(
            user.Id,
            salt.Id,
            quantity: 500m,
            location: StorageLocation.Pantry,
            expirationDate: new DateOnly(2032, 1, 1));

        var tag = $"FIFO_{Guid.NewGuid():N}"[..10];
        var recipe = await Data.CreateRecipeAsync(
            title: $"{tag} Pasta",
            ingredients:
            [
                (pasta.Id, 180m, "g", false),
                (sauce.Id, 200m, "g", false),
                (basil.Id, 5m, "g", true),
                (salt.Id, 5m, "g", false)
            ]);

        // Act
        using var searchResp = await client.GetAsync($"/api/recipes?query={Uri.EscapeDataString(tag)}");
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
        var matchDto = Assert.Single(JsonElement.Parse(await searchResp.Content.ReadAsStringAsync()).GetProperty("items").EnumerateArray());
        Assert.Equal(100, matchDto.GetProperty("matchPercentage").GetInt32());
        Assert.True(matchDto.GetProperty("canBeCookedNow").GetBoolean());

        using var cookResp = await client.PostAsync($"/api/recipes/{recipe.Id}/cook", null);
        Assert.Equal(HttpStatusCode.OK, cookResp.StatusCode);

        using var statsResp = await client.GetAsync("/api/pantry/items/stats");
        Assert.Equal(HttpStatusCode.OK, statsResp.StatusCode);

        // Assert
        var earliestReloaded = await Persistence.QueryAsync(db => db.PantryItems.AsNoTracking().SingleAsync(p => p.Id == batchEarliest.Id));
        var laterReloaded = await Persistence.QueryAsync(db => db.PantryItems.AsNoTracking().SingleAsync(p => p.Id == batchLater.Id));
        var sauceReloaded = await Persistence.QueryAsync(db => db.PantryItems.AsNoTracking().SingleAsync(p => p.Id == sauceBatch.Id));
        var saltReloaded = await Persistence.QueryAsync(db => db.PantryItems.AsNoTracking().SingleAsync(p => p.Id == saltBatch.Id));

        Assert.Equal(PantryItemStatus.Consumed, earliestReloaded.Status);
        Assert.Equal(0m, earliestReloaded.Quantity);
        Assert.Equal(PantryItemStatus.Active, laterReloaded.Status);
        Assert.Equal(170m, laterReloaded.Quantity);
        Assert.Equal(PantryItemStatus.Consumed, sauceReloaded.Status);
        Assert.Equal(500m, saltReloaded.Quantity);

        var stats = JsonElement.Parse(await statsResp.Content.ReadAsStringAsync());
        Assert.Equal(2, stats.GetProperty("consumedCount").GetInt32());
        Assert.Equal(0, stats.GetProperty("wastedCount").GetInt32());
        Assert.Equal(100m, stats.GetProperty("percentage").GetDecimal());
    }
}

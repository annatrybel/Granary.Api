using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class CustomProductsCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl życia produktu niestandardowego użytkownika po HTTP: utworzenie z obrazem Base64, wyszukanie, użycie w spiżarni, edycja metadanych oraz automatyczne usunięcie osieroconego produktu po usunięciu ze spiżarni.
    /// </summary>
    [Fact]
    public async Task CustomProducts_FullHttpLifecycle_CreatesEditsAndAutoCleansUpOrphan()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var initialName = $"CustomLC_{Guid.NewGuid():N}"[..18];
        var updatedName = $"CustomLC2_{Guid.NewGuid():N}"[..18];

        // Act & Assert
        using var createResp = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = initialName,
            categoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 10,
            imageUrl = TestMediaBytes.TinyPngDataUri
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var createdProduct = JsonElement.Parse(await createResp.Content.ReadAsStringAsync());
        var productId = createdProduct.GetProperty("id").GetGuid();
        var firstImageUrl = createdProduct.GetProperty("imageUrl").GetString()!;

        using var searchResp = await client.GetAsync($"/api/catalog-products?query={Uri.EscapeDataString(initialName)}");
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
        Assert.Single(JsonElement.Parse(await searchResp.Content.ReadAsStringAsync()).EnumerateArray());

        using var addPantryResp = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            productId,
            quantity = 2m,
            location = "Fridge",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });
        Assert.Equal(HttpStatusCode.OK, addPantryResp.StatusCode);
        var pantryItemId = JsonElement.Parse(await addPantryResp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();

        using var updatePantryResp = await client.PutAsJsonAsync($"/api/pantry/items/{pantryItemId}", new
        {
            customProductName = updatedName,
            customCategoryId = categoryId,
            customImageUrl = TestMediaBytes.TinyPngDataUri,
            unit = "kg",
            quantity = 3m,
            location = "Pantry",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(8)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });
        Assert.Equal(HttpStatusCode.OK, updatePantryResp.StatusCode);
        var updatedPantry = JsonElement.Parse(await updatePantryResp.Content.ReadAsStringAsync());
        Assert.Equal(updatedName, updatedPantry.GetProperty("productName").GetString());
        var secondImageUrl = updatedPantry.GetProperty("imageUrl").GetString()!;
        Assert.NotEqual(firstImageUrl, secondImageUrl);

        using var deletePantryResp = await client.DeleteAsync($"/api/pantry/items/{pantryItemId}");
        Assert.Equal(HttpStatusCode.OK, deletePantryResp.StatusCode);
        await Persistence.AssertEntityDeletedAsync<PantryItem>(pantryItemId);
        await Persistence.AssertEntityDeletedAsync<Product>(productId);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => secondImageUrl.EndsWith(p, StringComparison.Ordinal));
    }
}

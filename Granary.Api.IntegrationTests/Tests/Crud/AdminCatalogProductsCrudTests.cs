using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class AdminCatalogProductsCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl CRUD produktu systemowego po HTTP: utworzenie z obrazem Base64, wyszukanie, edycja z wymianą obrazu, usunięcie i weryfikacja czystego stanu bazy oraz storage.
    /// </summary>
    [Fact]
    public async Task AdminCatalogProducts_FullHttpLifecycle_CreatesReadsUpdatesAndDeletesProduct()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var initialName = $"ProdLC_{Guid.NewGuid():N}"[..16];
        var updatedName = $"ProdLC2_{Guid.NewGuid():N}"[..16];

        // Act & Assert
        using var createResp = await adminClient.PostAsJsonAsync("/api/admin/catalog-products", new
        {
            name = initialName,
            categoryId,
            defaultUnit = "kg",
            defaultShelfLifeDays = 10,
            imageUrl = Utils.TestMediaBytes.TinyPngDataUri
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var created = JsonElement.Parse(await createResp.Content.ReadAsStringAsync());
        var productId = created.GetProperty("id").GetGuid();
        var firstImageUrl = created.GetProperty("imageUrl").GetString()!;
        TrackProduct(productId);

        using var searchResp = await adminClient.GetAsync($"/api/admin/catalog-products?search={Uri.EscapeDataString(initialName)}");
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
        var found = Assert.Single(JsonElement.Parse(await searchResp.Content.ReadAsStringAsync()).GetProperty("items").EnumerateArray());
        Assert.Equal(productId, found.GetProperty("id").GetGuid());

        using var updateResp = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{productId}", new
        {
            name = updatedName,
            categoryId,
            defaultUnit = "g",
            defaultShelfLifeDays = 20,
            imageUrl = Utils.TestMediaBytes.TinyPngDataUri
        });
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var secondImageUrl = JsonElement.Parse(await updateResp.Content.ReadAsStringAsync()).GetProperty("imageUrl").GetString()!;
        Assert.NotEqual(firstImageUrl, secondImageUrl);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => firstImageUrl.EndsWith(p, StringComparison.Ordinal));

        using var deleteResp = await adminClient.DeleteAsync($"/api/admin/catalog-products/{productId}");
        Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);
        await Persistence.AssertEntityDeletedAsync<Product>(productId);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => secondImageUrl.EndsWith(p, StringComparison.Ordinal));
    }
}

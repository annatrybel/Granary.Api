using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class AdminCategoriesCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl edycji kategorii w panelu administratora: odczyt listy, upload ikony multipart, aktualizacja przez JSON z wyczyszczeniem obrazu i weryfikacja usunięcia poprzedniego pliku.
    /// </summary>
    [Fact]
    public async Task AdminCategories_FullHttpLifecycle_UploadsIconThenClearsViaJson()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync(name: $"Kat-{Guid.NewGuid():N}"[..16], displayOrder: 950);

        // Act & Assert
        using (var listResp = await adminClient.GetAsync("/api/admin/categories"))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var ids = JsonElement.Parse(await listResp.Content.ReadAsStringAsync())
                .EnumerateArray()
                .Select(c => c.GetProperty("id").GetGuid())
                .ToList();
            Assert.Contains(category.Id, ids);
        }

        string uploadedUrl;
        using (var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            "cat.png",
            TestMediaBytes.TinyPng,
            "image/png",
            ("Name", "Kategoria Z Plikiem"),
            ("DisplayOrder", "951"),
            ("IsPantryStaple", "true")))
        using (var formResp = await adminClient.PutAsync($"/api/admin/categories/{category.Id}", form))
        {
            Assert.Equal(HttpStatusCode.OK, formResp.StatusCode);
            uploadedUrl = JsonElement.Parse(await formResp.Content.ReadAsStringAsync()).GetProperty("imageUrl").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(uploadedUrl));
        }

        using (var jsonResp = await adminClient.PutAsJsonAsync($"/api/admin/categories/{category.Id}", new
        {
            name = "Kategoria Po JSON",
            displayOrder = 952,
            imageUrl = (string?)null,
            isPantryStaple = false
        }))
        {
            Assert.Equal(HttpStatusCode.OK, jsonResp.StatusCode);
            var updated = JsonElement.Parse(await jsonResp.Content.ReadAsStringAsync());
            Assert.Equal("Kategoria Po JSON", updated.GetProperty("name").GetString());
            Assert.Equal(JsonValueKind.Null, updated.GetProperty("imageUrl").ValueKind);
        }

        Assert.Contains(Factory.FileStorage.DeletedPaths, p => uploadedUrl.EndsWith(p, StringComparison.Ordinal));
    }
}

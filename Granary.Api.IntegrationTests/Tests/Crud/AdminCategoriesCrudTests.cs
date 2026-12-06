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
        using (var listResp = await adminClient.GetAsync("/api/admin/categories?pageSize=100"))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var ids = JsonElement.Parse(await listResp.Content.ReadAsStringAsync())
                .GetProperty("items")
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

    /// <summary>
    /// Pełny cykl CRUD kategorii po HTTP: utworzenie przez POST, stronicowany odczyt z wyszukiwaniem, aktualizacja i usunięcie przez DELETE.
    /// </summary>
    [Fact]
    public async Task AdminCategories_FullCreatePageUpdateAndDeleteLifecycle_WorksEndToEnd()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var tag = $"CatLC_{Guid.NewGuid():N}"[..14];

        // Act & Assert — Create
        using var createResp = await adminClient.PostAsJsonAsync("/api/admin/categories", new
        {
            name = tag,
            displayOrder = 960,
            isPantryStaple = false,
            translations = new Dictionary<string, string?> { ["en"] = $"{tag} EN" }
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var createdId = JsonElement.Parse(await createResp.Content.ReadAsStringAsync()).GetProperty("id").GetGuid();
        TrackCategory(createdId);

        // Read (paged + search)
        using var pageResp = await adminClient.GetAsync(
            $"/api/admin/categories?search={Uri.EscapeDataString(tag)}&page=1&pageSize=5");
        Assert.Equal(HttpStatusCode.OK, pageResp.StatusCode);
        var page = JsonElement.Parse(await pageResp.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Object, page.ValueKind);
        Assert.Single(page.GetProperty("items").EnumerateArray(), c => c.GetProperty("id").GetGuid() == createdId);

        // Update
        var updatedName = $"{tag}_Upd";
        using var updateResp = await adminClient.PutAsJsonAsync($"/api/admin/categories/{createdId}", new
        {
            name = updatedName,
            displayOrder = 961,
            imageUrl = (string?)null,
            isPantryStaple = true,
            translations = new Dictionary<string, string?> { ["en"] = $"{tag} EN Updated" }
        });
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updatedJson = JsonElement.Parse(await updateResp.Content.ReadAsStringAsync());
        Assert.Equal(updatedName, updatedJson.GetProperty("name").GetString());
        Assert.True(updatedJson.GetProperty("isPantryStaple").GetBoolean());

        // Delete
        using var deleteResp = await adminClient.DeleteAsync($"/api/admin/categories/{createdId}");
        Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);
        await Persistence.AssertEntityDeletedAsync<Granary.Api.Models.DatabaseModels.Category>(createdId);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.CatalogProducts;

public sealed class UpdateGlobalProductTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Zmiana nazwy produktu systemowego unieważnia stare tłumaczenia ProductTranslations i podmienia zarządzane zdjęcie w storage.
    /// </summary>
    [Fact]
    public async Task UpdateGlobalProduct_RenameAndReplaceImage_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var oldUrl = $"{FakeFileStorageService.PublicBaseUrl}/storage/v1/object/public/{FakeFileStorageService.BucketName}/products/old-prod.png";
        var product = await Data.CreateProductAsync(categoryId, name: "Stare mleko", imageUrl: oldUrl);
        await Data.AddProductTranslationAsync(product.Id, enLangId, "Old Milk");

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{product.Id}", new
        {
            name = "Nowe mleko",
            categoryId,
            defaultUnit = "l",
            defaultShelfLifeDays = 10,
            imageUrl = TestMediaBytes.TinyPngDataUri
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Nowe mleko", dto.GetProperty("name").GetString());
        Assert.Contains("products/old-prod.png", Factory.FileStorage.DeletedPaths);

        var translationCount = await Persistence.QueryAsync(db =>
            db.ProductTranslations.CountAsync(t => t.ProductId == product.Id));
        Assert.Equal(0, translationCount);
    }

    /// <summary>
    /// Przekazanie mapy translations podczas edycji produktu przez administratora zachowuje i aktualizuje tłumaczenie angielskie zamiast je usuwać przy zmianie polskiej nazwy.
    /// </summary>
    [Fact]
    public async Task UpdateGlobalProduct_WithInlineTranslations_UpsertsTranslationsWithoutWiping()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var product = await Data.CreateProductAsync(categoryId, name: "Stare jabłko");
        await Data.AddProductTranslationAsync(product.Id, enLangId, "Old Apple");

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{product.Id}", new
        {
            name = "Świeże jabłko",
            categoryId,
            defaultUnit = "pcs",
            defaultShelfLifeDays = 14,
            translations = new Dictionary<string, string?> { ["en"] = "Fresh Apple" }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Świeże jabłko", dto.GetProperty("name").GetString());
        Assert.Equal("Fresh Apple", dto.GetProperty("translations").GetProperty("en").GetString());
    }

    /// <summary>
    /// Duplikaty kluczy językowych ("en" i "EN") nie powodują naruszenia indeksu unikalnego, a puste translations: {} przy zmianie nazwy czyści stare tłumaczenia.
    /// </summary>
    [Fact]
    public async Task UpdateGlobalProduct_CaseDuplicateKeysAndEmptyTranslationsOnRename_HandledSafely()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var product = await Data.CreateProductAsync(categoryId, name: "Produkt CaseDup");

        // Act 1: upsert with case-duplicate keys
        using var dupResp = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{product.Id}", new
        {
            name = "Produkt CaseDup",
            categoryId,
            defaultUnit = "pcs",
            defaultShelfLifeDays = 7,
            translations = new Dictionary<string, string?> { ["en"] = "First Product EN", ["EN"] = "Second Product EN" }
        });

        Assert.Equal(HttpStatusCode.OK, dupResp.StatusCode);
        var dupDto = JsonElement.Parse(await dupResp.Content.ReadAsStringAsync());
        Assert.Equal("Second Product EN", dupDto.GetProperty("translations").GetProperty("en").GetString());

        // Act 2: rename base with empty translations: {}
        using var emptyResp = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{product.Id}", new
        {
            name = "Produkt Po Zmianie",
            categoryId,
            defaultUnit = "pcs",
            defaultShelfLifeDays = 7,
            translations = new Dictionary<string, string?>()
        });

        Assert.Equal(HttpStatusCode.OK, emptyResp.StatusCode);
        var remaining = await Persistence.QueryAsync(db =>
            db.ProductTranslations.CountAsync(t => t.ProductId == product.Id));
        Assert.Equal(0, remaining);
    }

    /// <summary>
    /// Pusta nazwa przy edycji produktu zwraca 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task UpdateGlobalProduct_BlankName_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{product.Id}", new
        {
            name = "",
            categoryId = product.CategoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Name");
    }

    /// <summary>
    /// Próba edycji nieistniejącego produktu zwraca 404 Product.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateGlobalProduct_MissingProduct_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{Guid.NewGuid()}", new
        {
            name = "Brak produktu",
            categoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Product.NotFound");
    }

    /// <summary>
    /// Administrator nie może bezpośrednio edytować prywatnego (customowego) produktu użytkownika — powinien użyć akcji przekształcenia w produkt oficjalny.
    /// </summary>
    [Fact]
    public async Task UpdateGlobalProduct_CustomUserProduct_Returns409AndDoesNotModify()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, owner) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var originalName = $"Domowy_{Guid.NewGuid():N}"[..16];
        var customProduct = await Data.CreateProductAsync(categoryId, name: originalName, createdByUserId: owner.Id);

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/catalog-products/{customProduct.Id}", new
        {
            name = "Zmodyfikowany prywatny",
            categoryId,
            defaultUnit = "pcs",
            defaultShelfLifeDays = 10
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Product.CustomCannotBeEditedDirectly");

        var persisted = await Persistence.QueryAsync(db =>
            db.Products.AsNoTracking().SingleAsync(p => p.Id == customProduct.Id));
        Assert.Equal(originalName, persisted.Name);
        Assert.Equal(owner.Id, persisted.CreatedByUserId);
    }

    /// <summary>
    /// Zwykły użytkownik bez uprawnień administratora otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task UpdateGlobalProduct_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();

        // Act
        using var response = await userClient.PutAsJsonAsync($"/api/admin/catalog-products/{Guid.NewGuid()}", new
        {
            name = "Edycja zabroniona",
            categoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

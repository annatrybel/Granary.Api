using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.CatalogProducts;

public sealed class GetAdminCatalogProductsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator filtruje katalog po frazie, kategorii, języku oraz typie produktu (isCustom=false wyklucza produkty użytkowników).
    /// </summary>
    [Fact]
    public async Task GetAdminCatalogProducts_FilteredOfficialProductsWithTranslation_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, owner) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var tag = $"ADM_{Guid.NewGuid():N}"[..12];

        var official = await Data.CreateProductAsync(categoryId, name: $"{tag} Masło");
        await Data.AddProductTranslationAsync(official.Id, enLangId, $"{tag} Butter");
        var custom = await Data.CreateProductAsync(categoryId, name: $"{tag} Masło Domowe", createdByUserId: owner.Id);

        // Act
        using var response = await adminClient.GetAsync(
            $"/api/admin/catalog-products?search={Uri.EscapeDataString("Butter")}&categoryId={categoryId}&isCustom=false&lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var items = page.GetProperty("items").EnumerateArray().ToList();
        var returned = Assert.Single(items, i => i.GetProperty("id").GetGuid() == official.Id);
        Assert.Equal($"{tag} Masło", returned.GetProperty("name").GetString());
        Assert.DoesNotContain(items, i => i.GetProperty("id").GetGuid() == custom.Id);
        Assert.True(page.GetProperty("customProductsCount").GetInt32() >= 1);
    }

    /// <summary>
    /// Żądanie listy produktów w panelu administratora z nagłówkiem Accept-Language: en zwraca zlokalizowane angielskie nazwy produktu oraz kategorii.
    /// </summary>
    [Fact]
    public async Task GetAdminCatalogProducts_EnglishAcceptLanguage_ReturnsLocalizedProductAndCategoryNames()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var tag = $"LOC_{Guid.NewGuid():N}"[..10];
        var category = await Data.CreateCategoryAsync(name: $"{tag} Nabiał");
        await Data.AddCategoryTranslationAsync(category.Id, enLangId, $"{tag} Dairy");
        var product = await Data.CreateProductAsync(category.Id, name: $"{tag} Twaróg");
        await Data.AddProductTranslationAsync(product.Id, enLangId, $"{tag} Cottage Cheese");

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/admin/catalog-products?search={Uri.EscapeDataString(tag)}");
        request.Headers.AcceptLanguage.ParseAdd("en");

        // Act
        using var response = await adminClient.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var returned = Assert.Single(
            page.GetProperty("items").EnumerateArray(),
            i => i.GetProperty("id").GetGuid() == product.Id);

        Assert.Equal($"{tag} Cottage Cheese", returned.GetProperty("localizedName").GetString());
        Assert.Equal($"{tag} Dairy", returned.GetProperty("localizedCategoryName").GetString());
        Assert.Equal($"{tag} Twaróg", returned.GetProperty("name").GetString());
    }

    /// <summary>
    /// Anonimowe wywołanie katalogu administratora zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetAdminCatalogProducts_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/admin/catalog-products");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Zwykły użytkownik bez roli Administrator otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task GetAdminCatalogProducts_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync("/api/admin/catalog-products");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

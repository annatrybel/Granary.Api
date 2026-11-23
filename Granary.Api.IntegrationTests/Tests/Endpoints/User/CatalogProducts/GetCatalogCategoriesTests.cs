using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.CatalogProducts;

public sealed class GetCatalogCategoriesTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pobranie kategorii zwraca listę posortowaną według DisplayOrder w języku polskim.
    /// </summary>
    [Fact]
    public async Task GetCatalogCategories_DefaultPolishOrdered_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.GetAsync("/api/catalog-products/categories?lang=pl");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.NotEmpty(items);
        var orders = items.Select(c => c.GetProperty("displayOrder").GetInt32()).ToList();
        Assert.Equal(orders.OrderBy(o => o).ToList(), orders);
    }

    /// <summary>
    /// Lokalizacja kategorii używa istniejącego tłumaczenia angielskiego i wraca do nazwy domyślnej przy jego braku.
    /// </summary>
    [Fact]
    public async Task GetCatalogCategories_EnglishWithPolishFallback_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var translatedCat = await Data.CreateCategoryAsync(name: "Kategoria Tłumaczona", displayOrder: 901);
        var untranslatedCat = await Data.CreateCategoryAsync(name: "Kategoria Bez Tłumaczenia", displayOrder: 902);
        await Data.AddCategoryTranslationAsync(translatedCat.Id, enLangId, "Translated Category");

        // Act
        using var response = await client.GetAsync("/api/catalog-products/categories?lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var translatedDto = Assert.Single(items, c => c.GetProperty("id").GetGuid() == translatedCat.Id);
        var fallbackDto = Assert.Single(items, c => c.GetProperty("id").GetGuid() == untranslatedCat.Id);
        Assert.Equal("Translated Category", translatedDto.GetProperty("name").GetString());
        Assert.Equal("Kategoria Bez Tłumaczenia", fallbackDto.GetProperty("name").GetString());
    }

    /// <summary>
    /// Anonimowe pobranie kategorii katalogu zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetCatalogCategories_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/catalog-products/categories");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

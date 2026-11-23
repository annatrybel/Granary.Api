using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.CatalogProducts;

public sealed class SearchCatalogProductsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wyszukiwanie produktów zwraca produkty systemowe oraz niestandardowe użytkownika (ukrywając prywatne produkty innych) i eskejpuje znaki LIKE (% i _).
    /// </summary>
    [Fact]
    public async Task SearchCatalogProducts_WildcardEscapingAndOwnerVisibility_Return200()
    {
        // Arrange
        var (ownerClient, owner) = await CreateUserClientAsync();
        var (_, otherUser) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var token = $"cat_pct%50_{Guid.NewGuid():N}"[..18];
        var decoyToken = token.Replace("_pct%50_", "XpctABCX", StringComparison.Ordinal);

        var official = await Data.CreateProductAsync(categoryId, name: $"{token} A");
        var ownCustom = await Data.CreateProductAsync(categoryId, name: $"{token} B", createdByUserId: owner.Id);
        var decoyOfficial = await Data.CreateProductAsync(categoryId, name: $"{decoyToken} C");
        var otherCustom = await Data.CreateProductAsync(categoryId, name: $"{token} D", createdByUserId: otherUser.Id);

        // Act
        using var response = await ownerClient.GetAsync($"/api/catalog-products?query={Uri.EscapeDataString(token)}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var ids = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .EnumerateArray()
            .Select(p => p.GetProperty("id").GetGuid())
            .ToList();
        Assert.Contains(official.Id, ids);
        Assert.Contains(ownCustom.Id, ids);
        Assert.DoesNotContain(decoyOfficial.Id, ids);
        Assert.DoesNotContain(otherCustom.Id, ids);
    }

    /// <summary>
    /// Flaga excludePantry=true wyklucza z wyników produkty znajdujące się w aktywnej spiżarni użytkownika oraz zwraca tłumaczenia dla lang=en.
    /// </summary>
    [Fact]
    public async Task SearchCatalogProducts_ExcludePantryAndLocalized_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var tag = $"EX_{Guid.NewGuid():N}"[..10];

        var inPantry = await Data.CreateProductAsync(categoryId, name: $"{tag} Mleko");
        var available = await Data.CreateProductAsync(categoryId, name: $"{tag} Owies");
        await Data.AddProductTranslationAsync(available.Id, enLangId, $"{tag} Oats", "g");
        await Data.CreatePantryItemAsync(user.Id, inPantry.Id);

        // Act
        using var response = await client.GetAsync(
            $"/api/catalog-products?query={Uri.EscapeDataString(tag)}&categoryId={categoryId}&excludePantry=true&lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var single = Assert.Single(items);
        Assert.Equal(available.Id, single.GetProperty("id").GetGuid());
        Assert.Equal($"{tag} Oats", single.GetProperty("name").GetString());
    }

    /// <summary>
    /// Anonimowe wyszukiwanie w katalogu produktów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task SearchCatalogProducts_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/catalog-products");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

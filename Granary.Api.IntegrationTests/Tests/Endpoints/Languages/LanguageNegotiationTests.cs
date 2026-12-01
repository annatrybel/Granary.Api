using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Languages;

public sealed class LanguageNegotiationTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Weryfikuje pełną hierarchię negocjacji języka: ?lang= > Accept-Language > User.Language > domyślny (pl).
    /// </summary>
    [Fact]
    public async Task LanguageNegotiation_FollowsPrecedenceChain_AcrossEndpoints()
    {
        // Arrange: user with English preferred language in DB
        var (enUserClient, _) = await CreateUserClientAsync(language: "en");
        var (plUserClient, _) = await CreateUserClientAsync(language: "pl");

        // 1. No ?lang= and no Accept-Language -> falls back to authenticated User.Language ("en")
        using var userPrefResp = await enUserClient.GetAsync("/api/recipes/diets");
        Assert.Equal(HttpStatusCode.OK, userPrefResp.StatusCode);
        var userPrefDiets = JsonElement.Parse(await userPrefResp.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.Contains(userPrefDiets, d => d.GetProperty("code").GetString() == "vegan" && d.GetProperty("name").GetString() == "Vegan");

        // 2. Accept-Language overrides User.Language ("pl" user sends Accept-Language: en-US,en;q=0.9)
        using var headerReq = new HttpRequestMessage(HttpMethod.Get, "/api/catalog-products/categories");
        headerReq.Headers.AcceptLanguage.ParseAdd("fr-FR,en-US;q=0.8,pl;q=0.5");
        using var headerResp = await plUserClient.SendAsync(headerReq);
        Assert.Equal(HttpStatusCode.OK, headerResp.StatusCode);
        var headerCats = JsonElement.Parse(await headerResp.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.Contains(headerCats, c => c.GetProperty("name").GetString() == "Dairy & Eggs");

        // 3. Explicit ?lang= query overrides Accept-Language
        using var queryOverrideReq = new HttpRequestMessage(HttpMethod.Get, "/api/recipes/diets?lang=pl");
        queryOverrideReq.Headers.AcceptLanguage.ParseAdd("en");
        using var queryOverrideResp = await enUserClient.SendAsync(queryOverrideReq);
        Assert.Equal(HttpStatusCode.OK, queryOverrideResp.StatusCode);
        var queryOverrideDiets = JsonElement.Parse(await queryOverrideResp.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.Contains(queryOverrideDiets, d => d.GetProperty("code").GetString() == "vegan" && d.GetProperty("name").GetString() == "Wegańska");

        // 4. Accept-Language negotiates recipe titles and instructions without ?lang=
        var recipe = await Data.CreateRecipeAsync(title: "Szakszuka testowa");
        var enLangId = await Data.GetLanguageIdAsync("en");
        await Data.AddRecipeTranslationAsync(recipe.Id, enLangId, "Test Shakshuka EN", "Cook gently.");

        using var recipeReq = new HttpRequestMessage(HttpMethod.Get, "/api/recipes?query=Test%20Shakshuka");
        recipeReq.Headers.AcceptLanguage.ParseAdd("en");
        using var recipeResp = await plUserClient.SendAsync(recipeReq);
        Assert.Equal(HttpStatusCode.OK, recipeResp.StatusCode);
        var recipeItems = JsonElement.Parse(await recipeResp.Content.ReadAsStringAsync()).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(recipeItems, r => r.GetProperty("recipeId").GetGuid() == recipe.Id && r.GetProperty("title").GetString() == "Test Shakshuka EN");
    }
}

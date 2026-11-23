using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class GetRecipeDietsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pobranie słownika diet w języku polskim zwraca posortowane diety podstawowe.
    /// </summary>
    [Fact]
    public async Task GetRecipeDiets_DefaultPolish_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.GetAsync("/api/recipes/diets?lang=pl");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var diets = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.NotEmpty(diets);
        Assert.Contains(diets, d => d.GetProperty("code").GetString() == "vegan");
    }

    /// <summary>
    /// Dla języka angielskiego zwracane są tłumaczenia nazw diet lub wartość domyślna w razie braku tłumaczenia.
    /// </summary>
    [Fact]
    public async Task GetRecipeDiets_LocalizedEnglish_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var enLangId = await Data.GetLanguageIdAsync("en");
        await Data.AddDietTranslationAsync(veganDietId, enLangId, "Vegan Diet EN");

        // Act
        using var response = await client.GetAsync("/api/recipes/diets?lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var diets = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var vegan = Assert.Single(diets, d => d.GetProperty("id").GetGuid() == veganDietId);
        Assert.Equal("Vegan Diet EN", vegan.GetProperty("name").GetString());
    }

    /// <summary>
    /// Anonimowe pobranie listy diet użytkownika zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetRecipeDiets_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/recipes/diets");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

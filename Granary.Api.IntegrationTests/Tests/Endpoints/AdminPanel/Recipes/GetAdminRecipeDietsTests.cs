using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Recipes;

public sealed class GetAdminRecipeDietsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pobranie słownika diet zwraca przetłumaczone nazwy dla wybranego języka (en).
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeDiets_LocalizedEnglish_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var enLangId = await Data.GetLanguageIdAsync("en");
        await Data.AddDietTranslationAsync(veganDietId, enLangId, "Vegan Test En");

        // Act
        using var response = await adminClient.GetAsync("/api/admin/recipes/diets?lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var diets = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var vegan = Assert.Single(diets, d => d.GetProperty("id").GetGuid() == veganDietId);
        Assert.Equal("Vegan Test En", vegan.GetProperty("name").GetString());
    }

    /// <summary>
    /// Anonimowe pobranie diet panelu admina zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeDiets_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/admin/recipes/diets");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Zwykły użytkownik bez uprawnień administratora otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeDiets_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync("/api/admin/recipes/diets");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

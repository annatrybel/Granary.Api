using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Recipes;

public sealed class GetAdminRecipesTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Lista przepisów administratora filtruje po frazie, diecie oraz needsAttention=true, wykluczając prywatne przepisy użytkowników.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipes_FilterSearchDietAndNeedsAttention_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, customOwner) = await CreateUserClientAsync();
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var product = await Data.CreateProductAsync();
        var tag = $"AREC_{Guid.NewGuid():N}"[..12];

        var flaggedOfficial = await Data.CreateRecipeAsync(
            title: $"{tag} Zupa",
            ingredients: [(product.Id, 1m, "szt.", false)],
            dietIds: [veganDietId]);
        await Data.CreateRecipeAsync(
            createdByUserId: customOwner.Id,
            title: $"{tag} Prywatna",
            ingredients: [(product.Id, 1m, "szt.", false)],
            dietIds: [veganDietId]);

        for (var i = 0; i < 5; i++)
        {
            var (_, voter) = await CreateUserClientAsync();
            await Data.AddRecipeInteractionAsync(voter.Id, flaggedOfficial.Id, vote: false);
        }

        // Act
        using var response = await adminClient.GetAsync(
            $"/api/admin/recipes?search={Uri.EscapeDataString(tag)}&dietId={veganDietId}&needsAttention=true");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .GetProperty("items")
            .EnumerateArray()
            .ToList();
        var returned = Assert.Single(items);
        Assert.Equal(flaggedOfficial.Id, returned.GetProperty("id").GetGuid());
        Assert.True(returned.GetProperty("needsAttention").GetBoolean());
    }

    /// <summary>
    /// Lista przepisów w panelu administratora z nagłówkiem Accept-Language: en zwraca przetłumaczony angielski tytuł przepisu.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipes_EnglishAcceptLanguage_ReturnsLocalizedRecipeTitle()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var product = await Data.CreateProductAsync();
        var tag = $"RECEN_{Guid.NewGuid():N}"[..10];
        var recipe = await Data.CreateRecipeAsync(
            title: $"{tag} Barszcz",
            ingredients: [(product.Id, 1m, "pcs", false)]);
        await Data.AddRecipeTranslationAsync(recipe.Id, enLangId, $"{tag} Beetroot Soup");

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/admin/recipes?search={Uri.EscapeDataString(tag)}");
        request.Headers.AcceptLanguage.ParseAdd("en");

        // Act
        using var response = await adminClient.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .GetProperty("items")
            .EnumerateArray()
            .ToList();
        var returned = Assert.Single(items, r => r.GetProperty("id").GetGuid() == recipe.Id);
        Assert.Equal($"{tag} Beetroot Soup", returned.GetProperty("localizedTitle").GetString());
        Assert.Equal($"{tag} Barszcz", returned.GetProperty("title").GetString());
    }

    /// <summary>
    /// Anonimowe pobranie listy przepisów panelu admina zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipes_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/admin/recipes");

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
    public async Task GetAdminRecipes_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync("/api/admin/recipes");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

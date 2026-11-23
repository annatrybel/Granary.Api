using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class GetRecipesTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wyszukiwanie przepisów oblicza w SQL MatchPercentage (zaokrąglone 2/3 do 67%), ignorując składniki opcjonalne oraz kategorie podstawowe (IsPantryStaple).
    /// </summary>
    [Fact]
    public async Task GetRecipes_MatchPercentageRoundingAndExclusions_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var normalCat = await Data.CreateCategoryAsync(isPantryStaple: false);
        var stapleCat = await Data.CreateCategoryAsync(isPantryStaple: true);
        var p1 = await Data.CreateProductAsync(normalCat.Id, "Pomidor");
        var p2 = await Data.CreateProductAsync(normalCat.Id, "Makaron");
        var p3 = await Data.CreateProductAsync(normalCat.Id, "Bazylia");
        var pOpt = await Data.CreateProductAsync(normalCat.Id, "Parmezan");
        var pStaple = await Data.CreateProductAsync(stapleCat.Id, "Sól");

        await Data.CreatePantryItemAsync(user.Id, p1.Id);
        await Data.CreatePantryItemAsync(user.Id, p2.Id);

        var tag = $"REC_{Guid.NewGuid():N}"[..10];
        var recipe = await Data.CreateRecipeAsync(
            title: $"{tag} Makaron",
            ingredients:
            [
                (p1.Id, 2m, "szt.", false),
                (p2.Id, 200m, "g", false),
                (p3.Id, 10m, "g", false),
                (pOpt.Id, 20m, "g", true),
                (pStaple.Id, 5m, "g", false)
            ]);

        // Act
        using var response = await client.GetAsync($"/api/recipes?query={Uri.EscapeDataString(tag)}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .GetProperty("items")
            .EnumerateArray()
            .ToList();
        var returned = Assert.Single(items);
        Assert.Equal(recipe.Id, returned.GetProperty("recipeId").GetGuid());
        Assert.Equal(67, returned.GetProperty("matchPercentage").GetInt32());
        Assert.Equal(2, returned.GetProperty("ownedIngredientsCount").GetInt32());
        Assert.Equal(3, returned.GetProperty("totalIngredientsCount").GetInt32());
    }

    /// <summary>
    /// Zakres scope=custom filtruje wyłącznie własne przepisy użytkownika i ukrywa prywatne przepisy innych użytkowników.
    /// </summary>
    [Fact]
    public async Task GetRecipes_CustomScopeUserIsolation_Return200()
    {
        // Arrange
        var (ownerClient, owner) = await CreateUserClientAsync();
        var (_, otherUser) = await CreateUserClientAsync();
        var tag = $"CUST_{Guid.NewGuid():N}"[..10];
        var ownRecipe = await Data.CreateRecipeAsync(createdByUserId: owner.Id, title: $"{tag} Mój");
        await Data.CreateRecipeAsync(createdByUserId: otherUser.Id, title: $"{tag} Cudzy");
        await Data.CreateRecipeAsync(createdByUserId: null, title: $"{tag} Oficjalny");

        // Act
        using var response = await ownerClient.GetAsync($"/api/recipes?scope=custom&query={Uri.EscapeDataString(tag)}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .GetProperty("items")
            .EnumerateArray()
            .ToList();
        var single = Assert.Single(items);
        Assert.Equal(ownRecipe.Id, single.GetProperty("recipeId").GetGuid());
        Assert.True(single.GetProperty("isCustom").GetBoolean());
    }

    /// <summary>
    /// Anonimowe pobranie listy przepisów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetRecipes_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/recipes");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

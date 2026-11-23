using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class GetRecipeByIdTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Szczegóły przepisu zwracają przetłumaczony tytuł i instrukcje oraz flagi posiadania składników w spiżarni użytkownika.
    /// </summary>
    [Fact]
    public async Task GetRecipeById_LocalizedWithPantryOwnership_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var ownedProduct = await Data.CreateProductAsync(name: "Jajko");
        var missingProduct = await Data.CreateProductAsync(name: "Mąka");
        await Data.AddProductTranslationAsync(ownedProduct.Id, enLangId, "Egg", "pcs");
        await Data.CreatePantryItemAsync(user.Id, ownedProduct.Id);

        var recipe = await Data.CreateRecipeAsync(
            title: "Naleśniki",
            instructions: "Wymieszaj składniki\nUsmaż",
            ingredients:
            [
                (ownedProduct.Id, 2m, "szt.", false),
                (missingProduct.Id, 200m, "g", false)
            ]);
        await Data.AddRecipeTranslationAsync(recipe.Id, enLangId, "Pancakes", "Mix\nFry");
        await Data.AddRecipeInteractionAsync(user.Id, recipe.Id, isFavorite: true, vote: true);

        // Act
        using var response = await client.GetAsync($"/api/recipes/{recipe.Id}?lang=en");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Pancakes", dto.GetProperty("title").GetString());
        Assert.True(dto.GetProperty("isFavorite").GetBoolean());
        Assert.True(dto.GetProperty("userVote").GetBoolean());
        var ingredients = dto.GetProperty("ingredients").EnumerateArray().ToList();
        Assert.True(ingredients.Single(i => i.GetProperty("productId").GetGuid() == ownedProduct.Id).GetProperty("isOwnedInPantry").GetBoolean());
        Assert.False(ingredients.Single(i => i.GetProperty("productId").GetGuid() == missingProduct.Id).GetProperty("isOwnedInPantry").GetBoolean());
    }

    /// <summary>
    /// Próba pobrania cudzego prywatnego przepisu lub nieistniejącego GUID zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task GetRecipeById_OtherUsersCustomRecipe_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var privateRecipe = await Data.CreateRecipeAsync(createdByUserId: owner.Id);

        // Act
        using var response = await otherClient.GetAsync($"/api/recipes/{privateRecipe.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Anonimowe pobranie szczegółów przepisu zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetRecipeById_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync($"/api/recipes/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

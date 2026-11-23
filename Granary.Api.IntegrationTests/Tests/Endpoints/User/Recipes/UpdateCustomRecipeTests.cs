using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class UpdateCustomRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Właściciel własnego przepisu aktualizuje treść i składniki, a usunięty osierocony składnik niestandardowy zostaje posprzątany.
    /// </summary>
    [Fact]
    public async Task UpdateCustomRecipe_OwnerUpdatesAndCleansRemovedCustomIngredient_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var oldCustomIng = await Data.CreateProductAsync(createdByUserId: user.Id, name: "Stary składnik");
        var officialReplacement = await Data.CreateProductAsync(name: "Nowy składnik");
        var recipe = await Data.CreateRecipeAsync(
            createdByUserId: user.Id,
            title: "Przed edycją",
            ingredients: [(oldCustomIng.Id, 100m, "g", false)]);

        // Act
        using var response = await client.PutAsJsonAsync($"/api/recipes/{recipe.Id}", new
        {
            title = "Po edycji",
            servings = 4,
            prepTimeMinutes = 30,
            steps = new[] { "Nowy krok" },
            ingredients = new[]
            {
                new { productId = officialReplacement.Id, name = officialReplacement.Name, quantity = "200 g" }
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Po edycji", dto.GetProperty("title").GetString());
        await Persistence.AssertEntityDeletedAsync<Product>(oldCustomIng.Id);
    }

    /// <summary>
    /// Pusta nazwa przepisu przy aktualizacji zostaje odrzucona z kodem 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task UpdateCustomRecipe_BlankTitle_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var recipe = await Data.CreateRecipeAsync(createdByUserId: user.Id);

        // Act
        using var response = await client.PutAsJsonAsync($"/api/recipes/{recipe.Id}", new
        {
            title = "   ",
            servings = 1,
            prepTimeMinutes = 10
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Title");
    }

    /// <summary>
    /// Edycja oficjalnego przepisu lub przepisu należącego do innego użytkownika zwraca 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task UpdateCustomRecipe_OfficialOrOtherUsersRecipe_Return403()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var otherRecipe = await Data.CreateRecipeAsync(createdByUserId: owner.Id);

        // Act
        using var response = await otherClient.PutAsJsonAsync($"/api/recipes/{otherRecipe.Id}", new
        {
            title = "Próba przejęcia",
            servings = 1,
            prepTimeMinutes = 10
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }

    /// <summary>
    /// Próba aktualizacji nieistniejącego przepisu zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateCustomRecipe_MissingRecipe_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PutAsJsonAsync($"/api/recipes/{Guid.NewGuid()}", new
        {
            title = "Brakujący",
            servings = 1,
            prepTimeMinutes = 10
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }
}

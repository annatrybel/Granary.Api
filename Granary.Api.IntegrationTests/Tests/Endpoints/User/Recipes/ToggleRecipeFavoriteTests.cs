using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class ToggleRecipeFavoriteTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pierwsze wywołanie dodaje przepis do ulubionych (true), a kolejne go z nich usuwa (false) niezależnie od innych użytkowników.
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_AddedWhenNotFavorite_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var recipe = await Data.CreateRecipeAsync();

        // Act
        using var response = await client.PostAsync($"/api/recipes/{recipe.Id}/favorite", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await response.Content.ReadFromJsonAsync<bool>());
    }

    /// <summary>
    /// Ponowne wywołanie na już ulubionym przepisie usuwa status ulubionego i zwraca false.
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_RemovedWhenAlreadyFavorite_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var recipe = await Data.CreateRecipeAsync();
        await Data.AddRecipeInteractionAsync(user.Id, recipe.Id, isFavorite: true);

        // Act
        using var response = await client.PostAsync($"/api/recipes/{recipe.Id}/favorite", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await response.Content.ReadFromJsonAsync<bool>());
    }

    /// <summary>
    /// Przełączenie ulubionego dla nieistniejącego lub cudzego prywatnego przepisu zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_MissingRecipe_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsync($"/api/recipes/{Guid.NewGuid()}/favorite", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Anonimowe oznaczenie przepisu jako ulubiony zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task ToggleFavorite_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsync($"/api/recipes/{Guid.NewGuid()}/favorite", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

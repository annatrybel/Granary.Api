using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class VoteRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Oddanie głosu na oficjalny przepis zwraca zaktualizowane liczniki polubień i bieżący głos użytkownika.
    /// </summary>
    [Fact]
    public async Task VoteRecipe_LikeOfficialRecipe_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var recipe = await Data.CreateRecipeAsync();

        // Act
        using var response = await client.PostAsJsonAsync($"/api/recipes/{recipe.Id}/vote", new { isLike = true });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, dto.GetProperty("likesCount").GetInt32());
        Assert.Equal(0, dto.GetProperty("dislikesCount").GetInt32());
        Assert.True(dto.GetProperty("userVote").GetBoolean());
    }

    /// <summary>
    /// Głosowanie na własny prywatny przepis jest niedozwolone i zwraca 400 Recipe.VoteOnlyOfficial.
    /// </summary>
    [Fact]
    public async Task VoteRecipe_OwnCustomRecipe_Return400()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var customRecipe = await Data.CreateRecipeAsync(createdByUserId: user.Id);

        // Act
        using var response = await client.PostAsJsonAsync($"/api/recipes/{customRecipe.Id}/vote", new { isLike = true });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Recipe.VoteOnlyOfficial");
    }

    /// <summary>
    /// Próba głosowania na nieistniejący przepis lub prywatny przepis innego użytkownika zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task VoteRecipe_MissingOrOtherUsersRecipe_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var otherCustom = await Data.CreateRecipeAsync(createdByUserId: owner.Id);

        // Act
        using var response = await otherClient.PostAsJsonAsync($"/api/recipes/{otherCustom.Id}/vote", new { isLike = true });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Anonimowe głosowanie na przepis zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task VoteRecipe_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync($"/api/recipes/{Guid.NewGuid()}/vote", new { isLike = true });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Recipes;

public sealed class GetAdminRecipeKpisTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wskaźniki KPI zliczają przepisy wymagające uwagi (co najmniej 5 głosów i &gt;40% łapek w dół) oraz głosy dla dań oficjalnych.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeKpis_WithVotesAndNeedsAttention_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var official = await Data.CreateRecipeAsync(ingredients: [(product.Id, 1m, "szt.", false)]);
        var (_, u1) = await CreateUserClientAsync();
        var (_, u2) = await CreateUserClientAsync();
        var (_, u3) = await CreateUserClientAsync();
        var (_, u4) = await CreateUserClientAsync();
        var (_, u5) = await CreateUserClientAsync();

        await Data.AddRecipeInteractionAsync(u1.Id, official.Id, isFavorite: true, vote: true);
        await Data.AddRecipeInteractionAsync(u2.Id, official.Id, vote: true);
        await Data.AddRecipeInteractionAsync(u3.Id, official.Id, vote: false);
        await Data.AddRecipeInteractionAsync(u4.Id, official.Id, vote: false);
        await Data.AddRecipeInteractionAsync(u5.Id, official.Id, vote: false);

        // Act
        using var response = await adminClient.GetAsync("/api/admin/recipes/kpis");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var kpis = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(kpis.GetProperty("officialRecipesCount").GetInt32() >= 1);
        Assert.True(kpis.GetProperty("totalLikes").GetInt32() >= 2);
        Assert.True(kpis.GetProperty("totalDislikes").GetInt32() >= 3);
        Assert.True(kpis.GetProperty("totalFavoritesCount").GetInt32() >= 1);
        Assert.True(kpis.GetProperty("needsAttentionCount").GetInt32() >= 1);
    }

    /// <summary>
    /// Anonimowe pobranie KPI przepisów zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeKpis_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/admin/recipes/kpis");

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
    public async Task GetAdminRecipeKpis_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync("/api/admin/recipes/kpis");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

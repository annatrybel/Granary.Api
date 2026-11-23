using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Recipes;

public sealed class GetAdminRecipeForEditTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pobranie oficjalnego przepisu do edycji zwraca rozbite kroki, składniki oraz powiązane diety.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeForEdit_OfficialRecipe_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var product = await Data.CreateProductAsync(name: "Pomidor");
        var recipe = await Data.CreateRecipeAsync(
            title: "Zupa pomidorowa",
            instructions: "Umyj pomidory\nUgotuj wywar",
            ingredients: [(product.Id, 500m, "g", false)],
            dietIds: [veganDietId]);

        // Act
        using var response = await adminClient.GetAsync($"/api/admin/recipes/{recipe.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(recipe.Id, dto.GetProperty("id").GetGuid());
        Assert.Equal(2, dto.GetProperty("steps").GetArrayLength());
        Assert.Single(dto.GetProperty("ingredients").EnumerateArray());
        Assert.Contains(veganDietId, dto.GetProperty("dietIds").EnumerateArray().Select(x => x.GetGuid()));
    }

    /// <summary>
    /// Próba pobrania nieistniejącego przepisu lub prywatnego przepisu użytkownika zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeForEdit_CustomOrMissingRecipe_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, owner) = await CreateUserClientAsync();
        var customRecipe = await Data.CreateRecipeAsync(createdByUserId: owner.Id);

        // Act
        using var response = await adminClient.GetAsync($"/api/admin/recipes/{customRecipe.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Zwykły użytkownik próbujący pobrać formularz edycji oficjalnego przepisu otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task GetAdminRecipeForEdit_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var recipe = await Data.CreateRecipeAsync();

        // Act
        using var response = await userClient.GetAsync($"/api/admin/recipes/{recipe.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

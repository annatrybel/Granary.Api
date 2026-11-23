using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Recipes;

public sealed class DeleteAdminRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Usunięcie oficjalnego przepisu trwale usuwa przepis wraz z powiązaniami oraz zarządzanym obrazem w storage.
    /// </summary>
    [Fact]
    public async Task DeleteAdminRecipe_OfficialRecipe_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var managedUrl = $"{FakeFileStorageService.PublicBaseUrl}/storage/v1/object/public/{FakeFileStorageService.BucketName}/recipes/del-rec.png";
        var recipe = await Data.CreateRecipeAsync(
            imageUrl: managedUrl,
            ingredients: [(product.Id, 1m, "szt.", false)]);

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/recipes/{recipe.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<Recipe>(recipe.Id);
        Assert.Contains("recipes/del-rec.png", Factory.FileStorage.DeletedPaths);
    }

    /// <summary>
    /// Usunięcie nieistniejącego przepisu lub prywatnego przepisu użytkownika przez endpoint admina zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task DeleteAdminRecipe_CustomOrMissingRecipe_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, owner) = await CreateUserClientAsync();
        var customRecipe = await Data.CreateRecipeAsync(createdByUserId: owner.Id);

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/recipes/{customRecipe.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Zwykły użytkownik próbujący usunąć oficjalny przepis przez endpoint admina otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task DeleteAdminRecipe_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var recipe = await Data.CreateRecipeAsync();

        // Act
        using var response = await userClient.DeleteAsync($"/api/admin/recipes/{recipe.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

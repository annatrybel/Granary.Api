using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class DeleteCustomRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Właściciel usuwa swój przepis wraz z zarządzanym zdjęciem oraz osieroconymi składnikami własnymi.
    /// </summary>
    [Fact]
    public async Task DeleteCustomRecipe_OwnerDeletesCascadeAndOrphans_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var customIng = await Data.CreateProductAsync(createdByUserId: user.Id, name: "OrphanIng");
        var managedUrl = $"{FakeFileStorageService.PublicBaseUrl}/storage/v1/object/public/{FakeFileStorageService.BucketName}/recipes/own-del.png";
        var recipe = await Data.CreateRecipeAsync(
            createdByUserId: user.Id,
            imageUrl: managedUrl,
            ingredients: [(customIng.Id, 50m, "g", false)]);

        // Act
        using var response = await client.DeleteAsync($"/api/recipes/{recipe.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<Recipe>(recipe.Id);
        await Persistence.AssertEntityDeletedAsync<Product>(customIng.Id);
        Assert.Contains("recipes/own-del.png", Factory.FileStorage.DeletedPaths);
    }

    /// <summary>
    /// Próba usunięcia oficjalnego przepisu lub przepisu innego użytkownika zwraca 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task DeleteCustomRecipe_OfficialOrOtherUsersRecipe_Return403()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersRecipe = await Data.CreateRecipeAsync(createdByUserId: owner.Id);

        // Act
        using var response = await otherClient.DeleteAsync($"/api/recipes/{ownersRecipe.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }

    /// <summary>
    /// Próba usunięcia nieistniejącego przepisu zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task DeleteCustomRecipe_MissingRecipe_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.DeleteAsync($"/api/recipes/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Anonimowe usunięcie przepisu zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task DeleteCustomRecipe_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.DeleteAsync($"/api/recipes/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

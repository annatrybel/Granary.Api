using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class CookRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Ugotowanie przepisu odlicza składniki ze spiżarni według zasady FIFO (najwcześniejsza data ważności) i pomija przyprawy podstawowe.
    /// </summary>
    [Fact]
    public async Task CookRecipe_FifoDeductionSkippingStaples_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var normalCat = await Data.CreateCategoryAsync(isPantryStaple: false);
        var stapleCat = await Data.CreateCategoryAsync(isPantryStaple: true);
        var flour = await Data.CreateProductAsync(normalCat.Id, "Mąka", unit: "g");
        var salt = await Data.CreateProductAsync(stapleCat.Id, "Sól", unit: "g");

        var olderBatch = await Data.CreatePantryItemAsync(
            user.Id,
            flour.Id,
            quantity: 100m,
            location: StorageLocation.Pantry,
            expirationDate: new DateOnly(2031, 5, 1));
        var newerBatch = await Data.CreatePantryItemAsync(
            user.Id,
            flour.Id,
            quantity: 200m,
            location: StorageLocation.Fridge,
            expirationDate: new DateOnly(2031, 5, 15));
        var saltBatch = await Data.CreatePantryItemAsync(user.Id, salt.Id, quantity: 500m);

        var recipe = await Data.CreateRecipeAsync(ingredients:
        [
            (flour.Id, 150m, "g", false),
            (salt.Id, 10m, "g", false)
        ]);

        // Act
        using var response = await client.PostAsync($"/api/recipes/{recipe.Id}/cook", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var deducted = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var singleDeducted = Assert.Single(deducted);
        Assert.Equal(150m, singleDeducted.GetProperty("quantity").GetDecimal());

        var olderReloaded = await Persistence.QueryAsync(db => db.PantryItems.SingleAsync(p => p.Id == olderBatch.Id));
        var newerReloaded = await Persistence.QueryAsync(db => db.PantryItems.SingleAsync(p => p.Id == newerBatch.Id));
        var saltReloaded = await Persistence.QueryAsync(db => db.PantryItems.SingleAsync(p => p.Id == saltBatch.Id));

        Assert.Equal(PantryItemStatus.Consumed, olderReloaded.Status);
        Assert.Equal(150m, newerReloaded.Quantity);
        Assert.Equal(500m, saltReloaded.Quantity);
    }

    /// <summary>
    /// Ugotowanie przepisu przelicza jednostkę składnika (np. g) na jednostkę produktu w spiżarni (np. kg) przed odliczeniem.
    /// </summary>
    [Fact]
    public async Task CookRecipe_ConvertsIngredientUnitToPantryProductUnit_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var category = await Data.CreateCategoryAsync(isPantryStaple: false);
        var flour = await Data.CreateProductAsync(category.Id, "Mąka kg", unit: "kg");
        var batch = await Data.CreatePantryItemAsync(user.Id, flour.Id, quantity: 2m);
        var recipe = await Data.CreateRecipeAsync(ingredients: [(flour.Id, 500m, "g", false)]);

        // Act
        using var response = await client.PostAsync($"/api/recipes/{recipe.Id}/cook", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var deducted = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var singleDeducted = Assert.Single(deducted);
        Assert.Equal(0.5m, singleDeducted.GetProperty("quantity").GetDecimal());
        Assert.Equal("kg", singleDeducted.GetProperty("unit").GetString());

        var reloaded = await Persistence.QueryAsync(db => db.PantryItems.SingleAsync(p => p.Id == batch.Id));
        Assert.Equal(1.5m, reloaded.Quantity);
    }

    /// <summary>
    /// Próba ugotowania nieistniejącego lub cudzego prywatnego przepisu zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task CookRecipe_OtherUsersCustomRecipe_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersRecipe = await Data.CreateRecipeAsync(createdByUserId: owner.Id);

        // Act
        using var response = await otherClient.PostAsync($"/api/recipes/{ownersRecipe.Id}/cook", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Anonimowe oznaczenie przepisu jako ugotowanego zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task CookRecipe_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsync($"/api/recipes/{Guid.NewGuid()}/cook", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class CustomRecipesCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl CRUD własnego przepisu użytkownika po HTTP: utworzenie ze zdjęciem Base64 i składnikiem tekstowym, odczyt na liście i szczegółach, przełączenie ulubionego, edycja z wymianą zdjęcia, usunięcie i weryfikacja posprzątania osieroconego składnika oraz plików.
    /// </summary>
    [Fact]
    public async Task CustomRecipes_FullHttpLifecycle_CreatesUpdatesDeletesAndCleansOrphans()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var customIngredientName = $"DyniaLC_{Guid.NewGuid():N}"[..16];
        var recipeTitle = $"ZupaLC_{Guid.NewGuid():N}"[..16];

        // Act & Assert
        using var createResp = await client.PostAsJsonAsync("/api/recipes", new
        {
            title = recipeTitle,
            servings = 2,
            prepTimeMinutes = 25,
            imageUrl = TestMediaBytes.TinyPngDataUri,
            steps = new[] { "Ugotuj dynię." },
            ingredients = new[]
            {
                new { name = customIngredientName, quantity = "500 g" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var created = JsonElement.Parse(await createResp.Content.ReadAsStringAsync());
        var recipeId = created.GetProperty("id").GetGuid();
        var firstImageUrl = created.GetProperty("imageUrl").GetString()!;
        var createdIngredientProductId = created.GetProperty("ingredients")[0].GetProperty("productId").GetGuid();

        using var listResp = await client.GetAsync($"/api/recipes?scope=custom&query={Uri.EscapeDataString(recipeTitle)}");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        Assert.Single(JsonElement.Parse(await listResp.Content.ReadAsStringAsync()).GetProperty("items").EnumerateArray());

        using var detailResp = await client.GetAsync($"/api/recipes/{recipeId}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);

        using var favResp = await client.PostAsync($"/api/recipes/{recipeId}/favorite", null);
        Assert.Equal(HttpStatusCode.OK, favResp.StatusCode);
        Assert.False(await favResp.Content.ReadFromJsonAsync<bool>());

        using var updateResp = await client.PutAsJsonAsync($"/api/recipes/{recipeId}", new
        {
            title = $"{recipeTitle} v2",
            servings = 4,
            prepTimeMinutes = 35,
            imageUrl = TestMediaBytes.TinyPngDataUri,
            steps = new[] { "Upiecz dynię.", "Zblenduj." },
            ingredients = new[]
            {
                new { productId = createdIngredientProductId, name = customIngredientName, quantity = "750 g" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var secondImageUrl = JsonElement.Parse(await updateResp.Content.ReadAsStringAsync()).GetProperty("imageUrl").GetString()!;
        Assert.NotEqual(firstImageUrl, secondImageUrl);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => firstImageUrl.EndsWith(p, StringComparison.Ordinal));

        using var deleteResp = await client.DeleteAsync($"/api/recipes/{recipeId}");
        Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);

        using var afterDeleteResp = await client.GetAsync($"/api/recipes/{recipeId}");
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(afterDeleteResp, HttpStatusCode.NotFound, "Recipe.NotFound");
        await Persistence.AssertEntityDeletedAsync<Product>(createdIngredientProductId);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => secondImageUrl.EndsWith(p, StringComparison.Ordinal));
        Assert.False(await Persistence.QueryAsync(db => db.Recipes.AnyAsync(r => r.Id == recipeId)));
    }
}

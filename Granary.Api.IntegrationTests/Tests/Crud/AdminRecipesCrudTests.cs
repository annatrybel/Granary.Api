using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class AdminRecipesCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl CRUD oficjalnego przepisu po HTTP: pobranie diet, utworzenie z obrazem Base64, odczyt do edycji, aktualizacja z wymianą obrazu, usunięcie i weryfikacja 404 oraz usunięcia plików.
    /// </summary>
    [Fact]
    public async Task AdminRecipes_FullHttpLifecycle_CreatesReadsUpdatesAndDeletesRecipe()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();

        // Act & Assert
        using var dietsResp = await adminClient.GetAsync("/api/admin/recipes/diets");
        Assert.Equal(HttpStatusCode.OK, dietsResp.StatusCode);
        var dietId = JsonElement.Parse(await dietsResp.Content.ReadAsStringAsync())[0].GetProperty("id").GetGuid();

        using var createResp = await adminClient.PostAsJsonAsync("/api/admin/recipes", new
        {
            title = $"PrzepisLC_{Guid.NewGuid():N}"[..18],
            servings = 2,
            prepTimeMinutes = 20,
            imageUrl = TestMediaBytes.TinyPngDataUri,
            dietIds = new[] { dietId },
            steps = new[] { "1. Krok startowy" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 150m, unit = "g", isOptional = false }
            }
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var created = JsonElement.Parse(await createResp.Content.ReadAsStringAsync());
        var recipeId = created.GetProperty("id").GetGuid();
        var firstImageUrl = created.GetProperty("imageUrl").GetString()!;
        TrackRecipe(recipeId);

        using var editResp = await adminClient.GetAsync($"/api/admin/recipes/{recipeId}");
        Assert.Equal(HttpStatusCode.OK, editResp.StatusCode);

        using var updateResp = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipeId}", new
        {
            title = "PrzepisLC Zaktualizowany",
            servings = 4,
            prepTimeMinutes = 30,
            imageUrl = TestMediaBytes.TinyPngDataUri,
            dietIds = new[] { dietId },
            steps = new[] { "Krok pierwszy", "Krok drugi" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 300m, unit = "g", isOptional = false }
            }
        });
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var secondImageUrl = JsonElement.Parse(await updateResp.Content.ReadAsStringAsync()).GetProperty("imageUrl").GetString()!;
        Assert.NotEqual(firstImageUrl, secondImageUrl);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => firstImageUrl.EndsWith(p, StringComparison.Ordinal));

        using var deleteResp = await adminClient.DeleteAsync($"/api/admin/recipes/{recipeId}");
        Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);

        using var afterDeleteResp = await adminClient.GetAsync($"/api/admin/recipes/{recipeId}");
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(afterDeleteResp, HttpStatusCode.NotFound, "Recipe.NotFound");
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => secondImageUrl.EndsWith(p, StringComparison.Ordinal));
    }
}

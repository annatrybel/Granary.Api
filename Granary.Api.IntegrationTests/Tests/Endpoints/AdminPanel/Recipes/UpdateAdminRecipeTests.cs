using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Recipes;

public sealed class UpdateAdminRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Edycja treści oficjalnego przepisu unieważnia stare tłumaczenia RecipeTranslations oraz podmienia zarządzane zdjęcie w storage.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_RenameAndReplaceImage_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var oldUrl = $"{FakeFileStorageService.PublicBaseUrl}/storage/v1/object/public/{FakeFileStorageService.BucketName}/recipes/old-rec.png";
        var recipe = await Data.CreateRecipeAsync(
            title: "Stary tytuł",
            imageUrl: oldUrl,
            ingredients: [(product.Id, 1m, "szt.", false)]);
        await Data.AddRecipeTranslationAsync(recipe.Id, enLangId, "Old Title");

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Nowy tytuł",
            servings = 3,
            prepTimeMinutes = 25,
            imageUrl = TestMediaBytes.TinyPngDataUri,
            steps = new[] { "Nowy krok" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 2m, unit = "szt.", isOptional = false }
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Nowy tytuł", dto.GetProperty("title").GetString());
        Assert.Contains("recipes/old-rec.png", Factory.FileStorage.DeletedPaths);

        var translationCount = await Persistence.QueryAsync(db =>
            db.RecipeTranslations.CountAsync(t => t.RecipeId == recipe.Id));
        Assert.Equal(0, translationCount);
    }

    /// <summary>
    /// Przekazanie mapy translations przy edycji przepisu aktualizuje tłumaczenie angielskie zamiast je usuwać przy zmianie polskiej treści.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_WithInlineTranslations_UpsertsTranslations()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var recipe = await Data.CreateRecipeAsync(
            title: "Stary przepis inline",
            ingredients: [(product.Id, 1m, "pcs", false)]);
        await Data.AddRecipeTranslationAsync(recipe.Id, enLangId, "Old Recipe Inline", "Old step");

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Nowy przepis inline",
            servings = 2,
            prepTimeMinutes = 20,
            steps = new[] { "Krok 1", "Krok 2" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 1m, unit = "pcs", isOptional = false }
            },
            translations = new Dictionary<string, object>
            {
                ["en"] = new { title = "New Recipe Inline", steps = new[] { "Step 1 EN", "Step 2 EN" } }
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var enTranslation = dto.GetProperty("translations").GetProperty("en");
        Assert.Equal("New Recipe Inline", enTranslation.GetProperty("title").GetString());
        var enSteps = enTranslation.GetProperty("steps").EnumerateArray().Select(s => s.GetString()).ToList();
        Assert.Equal(["Step 1 EN", "Step 2 EN"], enSteps);
    }

    /// <summary>
    /// Duplikaty kluczy językowych ("en" i "EN") nie powodują konfliktu indeksu unikalnego, a puste translations: {} przy edycji treści czyści stare tłumaczenia.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_CaseDuplicateKeysAndEmptyTranslationsOnRename_HandledSafely()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var recipe = await Data.CreateRecipeAsync(
            title: "Przepis CaseDup",
            ingredients: [(product.Id, 1m, "pcs", false)]);

        // Act 1: insert with case-duplicate keys
        using var dupResp = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Przepis CaseDup",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 1m, unit = "pcs", isOptional = false }
            },
            translations = new Dictionary<string, object>
            {
                ["en"] = new { title = "First Recipe EN", steps = new[] { "Step 1" } },
                ["EN"] = new { title = "Second Recipe EN", steps = new[] { "Step 2" } }
            }
        });

        Assert.Equal(HttpStatusCode.OK, dupResp.StatusCode);
        var dupDto = JsonElement.Parse(await dupResp.Content.ReadAsStringAsync());
        Assert.Equal("Second Recipe EN", dupDto.GetProperty("translations").GetProperty("en").GetProperty("title").GetString());

        // Act 2: rename base with empty translations: {}
        using var emptyResp = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Przepis Po Zmianie",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 1m, unit = "pcs", isOptional = false }
            },
            translations = new Dictionary<string, object>()
        });

        Assert.Equal(HttpStatusCode.OK, emptyResp.StatusCode);
        var remaining = await Persistence.QueryAsync(db =>
            db.RecipeTranslations.CountAsync(t => t.RecipeId == recipe.Id));
        Assert.Equal(0, remaining);
    }

    /// <summary>
    /// Pusta lista kroków przy edycji oficjalnego przepisu zwraca 400 Recipe.StepsRequired.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_EmptySteps_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var recipe = await Data.CreateRecipeAsync(ingredients: [(product.Id, 1m, "szt.", false)]);

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Bez kroków",
            servings = 2,
            prepTimeMinutes = 15,
            steps = Array.Empty<string>(),
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 1m, unit = "szt.", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Recipe.StepsRequired");
    }

    /// <summary>
    /// Próba edycji nieistniejącego przepisu zwraca 404 Recipe.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_MissingRecipe_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{Guid.NewGuid()}", new
        {
            title = "Nieistniejący",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 1m, unit = "szt.", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Recipe.NotFound");
    }

    /// <summary>
    /// Zwykły użytkownik próbujący zmodyfikować oficjalny przepis otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        var recipe = await Data.CreateRecipeAsync(ingredients: [(product.Id, 1m, "szt.", false)]);

        // Act
        using var response = await userClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Próba edycji",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 1m, unit = "szt.", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }

    /// <summary>
    /// Rutynowa edycja oficjalnego przepisu z zachowaniem niezmienionego seedowanego adresu Unsplash kończy się statusem 200 OK.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_UnchangedSeededUnsplashUrl_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        const string seededUrl = "https://images.unsplash.com/photo-1525351484163-7529414344d8?auto=format&fit=crop&w=600&q=80";
        var recipe = await Data.CreateRecipeAsync(
            title: "Zseedowany przepis",
            imageUrl: seededUrl,
            ingredients: [(product.Id, 1m, "szt.", false)]);

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Zseedowany przepis po edycji",
            servings = 4,
            prepTimeMinutes = 20,
            imageUrl = seededUrl,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 2m, unit = "szt.", isOptional = false }
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(seededUrl, dto.GetProperty("imageUrl").GetString());
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Zmiana obrazu oficjalnego przepisu na nowy niezarządzany adres URL zwraca 400 Storage.ExternalUrlNotAllowed.
    /// </summary>
    [Fact]
    public async Task UpdateAdminRecipe_ChangedToExternalUrl_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var recipe = await Data.CreateRecipeAsync(ingredients: [(product.Id, 1m, "szt.", false)]);

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/recipes/{recipe.Id}", new
        {
            title = "Próba podmiany URL",
            servings = 2,
            prepTimeMinutes = 15,
            imageUrl = "https://evil.example.com/new.jpg",
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 1m, unit = "szt.", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Storage.ExternalUrlNotAllowed");
    }
}

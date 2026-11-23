using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Recipes;

public sealed class CreateAdminRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Utworzenie oficjalnego przepisu normalizuje numerację kroków, przypisuje diety i zapisuje zdjęcie Base64 w folderze recipes.
    /// </summary>
    [Fact]
    public async Task CreateAdminRecipe_ValidPayloadWithImage_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();
        var veganDietId = await Data.GetDietIdAsync("vegan");

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/recipes", new
        {
            title = $"Tarta {Guid.NewGuid():N}"[..18],
            servings = 4,
            prepTimeMinutes = 35,
            calories = 420,
            imageUrl = TestMediaBytes.TinyPngDataUri,
            dietIds = new[] { veganDietId },
            steps = new[] { "1. Zagnieć ciasto", "2. Upiecz w piekarniku" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 250m, unit = "g", isOptional = false }
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        TrackRecipe(dto.GetProperty("id").GetGuid());
        var steps = dto.GetProperty("steps").EnumerateArray().Select(s => s.GetString()).ToList();
        Assert.Equal(["Zagnieć ciasto", "Upiecz w piekarniku"], steps);
        Assert.Single(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("recipes/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Brak kroków, brak składników lub zduplikowany składnik zwraca odpowiedni błąd walidacji 400.
    /// </summary>
    [Fact]
    public async Task CreateAdminRecipe_DuplicateIngredient_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/recipes", new
        {
            title = "Duplikat składnika",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Wymieszaj" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 100m, unit = "g", isOptional = false },
                new { productId = product.Id, quantity = 50m, unit = "g", isOptional = true }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Recipe.DuplicateIngredient");
    }

    /// <summary>
    /// Nieznany identyfikator produktu składnika zwraca 404 Product.NotFound.
    /// </summary>
    [Fact]
    public async Task CreateAdminRecipe_UnknownIngredientProduct_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/recipes", new
        {
            title = "Przepis z nieznanym składnikiem",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = Guid.NewGuid(), quantity = 100m, unit = "g", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Product.NotFound");
    }

    /// <summary>
    /// Zwykły użytkownik bez uprawnień administratora otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task CreateAdminRecipe_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();

        // Act
        using var response = await userClient.PostAsJsonAsync("/api/admin/recipes", new
        {
            title = "Zablokowany przepis",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 100m, unit = "g", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }

    /// <summary>
    /// Oficjalny przepis nie może odwoływać się do prywatnego produktu Custom Product (zwraca 404 Product.NotFound).
    /// </summary>
    [Fact]
    public async Task CreateAdminRecipe_PrivateCustomProductIngredient_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, ownerUser) = await CreateUserClientAsync();
        var privateProduct = await Data.CreateProductAsync(createdByUserId: ownerUser.Id);

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/recipes", new
        {
            title = "Przepis z cudzym Custom Product",
            servings = 2,
            prepTimeMinutes = 15,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = privateProduct.Id, quantity = 100m, unit = "g", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Product.NotFound");
    }

    /// <summary>
    /// Nowy zewnętrzny adres obrazu przy tworzeniu oficjalnego przepisu zwraca 400 Storage.ExternalUrlNotAllowed.
    /// </summary>
    [Fact]
    public async Task CreateAdminRecipe_ExternalImageUrl_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/recipes", new
        {
            title = "Przepis SSRF admin",
            servings = 2,
            prepTimeMinutes = 15,
            imageUrl = "https://evil.example.com/dish.jpg",
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = product.Id, quantity = 100m, unit = "g", isOptional = false }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Storage.ExternalUrlNotAllowed");
    }
}

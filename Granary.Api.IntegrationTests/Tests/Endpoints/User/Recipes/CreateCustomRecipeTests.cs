using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class CreateCustomRecipeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Utworzenie własnego przepisu parsuje ilości składników ("250 g"), rozwiązuje składniki tekstowe, wiąże diety oraz zapisuje zdjęcie Base64.
    /// </summary>
    [Fact]
    public async Task CreateCustomRecipe_WithParsedIngredientsAndImage_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var customIngredientName = $"Ciecierzyca_{Guid.NewGuid():N}"[..20];

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes", new
        {
            title = $"Hummus domowy {Guid.NewGuid():N}"[..24],
            servings = 2,
            prepTimeMinutes = 15,
            imageUrl = TestMediaBytes.TinyPngDataUri,
            dietIds = new[] { veganDietId },
            steps = new[] { "Zblenduj składniki." },
            ingredients = new[]
            {
                new { name = customIngredientName, quantity = "250 g" }
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(dto.GetProperty("isCustom").GetBoolean());
        Assert.False(dto.GetProperty("isFavorite").GetBoolean());
        var ingredient = Assert.Single(dto.GetProperty("ingredients").EnumerateArray());
        Assert.Equal(250m, ingredient.GetProperty("quantity").GetDecimal());
        Assert.Equal("g", ingredient.GetProperty("unit").GetString());
        Assert.Single(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("recipes/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Pusta nazwa przepisu zostaje odrzucona walidacją modelu z kodem 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task CreateCustomRecipe_BlankTitle_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes", new
        {
            title = "   ",
            servings = 1,
            prepTimeMinutes = 10,
            steps = new[] { "Krok 1" },
            ingredients = new[] { new { name = "Woda", quantity = "100 ml" } }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Title");
    }

    /// <summary>
    /// Użycie prywatnego produktu innego użytkownika jako składnika zwraca 404 Product.NotFound.
    /// </summary>
    [Fact]
    public async Task CreateCustomRecipe_OtherUsersPrivateProductId_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var (_, otherUser) = await CreateUserClientAsync();
        var otherProduct = await Data.CreateProductAsync(createdByUserId: otherUser.Id);

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes", new
        {
            title = "Przepis z cudzym składnikiem",
            servings = 1,
            prepTimeMinutes = 10,
            steps = new[] { "Krok 1" },
            ingredients = new[]
            {
                new { productId = otherProduct.Id, name = "Składnik", quantity = "100 g" }
            }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Product.NotFound");
    }

    /// <summary>
    /// Anonimowe tworzenie własnego przepisu zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task CreateCustomRecipe_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes", new
        {
            title = "Anonimowy przepis",
            servings = 1,
            prepTimeMinutes = 10
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Podanie zewnętrznego adresu URL obrazu przy tworzeniu własnego przepisu zwraca 400 Storage.ExternalUrlNotAllowed.
    /// </summary>
    [Fact]
    public async Task CreateCustomRecipe_ExternalImageUrl_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes", new
        {
            title = "Przepis SSRF",
            servings = 1,
            prepTimeMinutes = 10,
            imageUrl = "https://evil.example.com/recipe.png",
            steps = new[] { "Krok 1" },
            ingredients = new[] { new { name = "Woda", quantity = "100 ml" } }
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Storage.ExternalUrlNotAllowed");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }
}

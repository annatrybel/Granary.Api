using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Recipes;

public sealed class GenerateRecipeImageTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wygenerowanie zdjęcia potrawy zwraca podgląd Base64 Data URI bez zapisywania obiektu w storage.
    /// </summary>
    [Fact]
    public async Task GenerateRecipeImage_ValidDishTitle_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        Factory.GroqClient.EnqueueChatJson("""{"isValid":true,"prompt":"gourmet tomato soup bowl"}""");

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes/generate-image", new
        {
            title = "Zupa pomidorowa"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var expectedUri = $"data:image/png;base64,{Convert.ToBase64String(FakePollinationsImageClient.DefaultPngBytes)}";
        Assert.Equal(expectedUri, dto.GetProperty("imageUrl").GetString());
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Pusty tytuł przepisu zwraca błąd walidacji 400 Recipe.TitleRequired.
    /// </summary>
    [Fact]
    public async Task GenerateRecipeImage_BlankTitle_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes/generate-image", new
        {
            title = "   "
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Recipe.TitleRequired");
    }

    /// <summary>
    /// Odrzucenie niejadlanej nazwy dania przez moderację AI zwraca 400 AiImage.ModerationRejected bez wywołania generatora obrazów.
    /// </summary>
    [Fact]
    public async Task GenerateRecipeImage_ModerationRejected_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        Factory.GroqClient.EnqueueChatJson("""{"isValid":false,"prompt":""}""");

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes/generate-image", new
        {
            title = "Opona samochodowa"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "AiImage.ModerationRejected");
        Assert.Empty(Factory.PollinationsClient.RecordedRequests);
    }

    /// <summary>
    /// Anonimowe żądanie wygenerowania zdjęcia potrawy zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GenerateRecipeImage_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/recipes/generate-image", new
        {
            title = "Pierogi"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

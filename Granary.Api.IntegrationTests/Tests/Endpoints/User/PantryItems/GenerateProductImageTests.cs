using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.PantryItems;

public sealed class GenerateProductImageTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wygenerowanie zdjęcia produktu zwraca podgląd Base64 Data URI bez zapisywania obiektu w storage.
    /// </summary>
    [Fact]
    public async Task GenerateProductImage_ValidFoodName_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        Factory.GroqClient.EnqueueChatJson("""{"isValid":true,"prompt":"fresh red apple studio shot"}""");

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new
        {
            name = "Jabłko"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<string>();
        var expectedUri = $"data:image/png;base64,{Convert.ToBase64String(FakePollinationsImageClient.DefaultPngBytes)}";
        Assert.Equal(expectedUri, body);
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Pusta nazwa produktu oraz odrzucenie przez moderację AI zwracają błąd 400 ProblemDetails.
    /// </summary>
    [Fact]
    public async Task GenerateProductImage_BlankName_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new
        {
            name = "   "
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Pantry.ProductNameRequired");
    }

    /// <summary>
    /// Odrzucenie niejadlanej nazwy przez moderację AI zwraca 400 AiImage.ModerationRejected bez wywołania generatora obrazów.
    /// </summary>
    [Fact]
    public async Task GenerateProductImage_ModerationRejected_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        Factory.GroqClient.EnqueueChatJson("""{"isValid":false,"prompt":""}""");

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new
        {
            name = "Stary telefon"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "AiImage.ModerationRejected");
        Assert.Empty(Factory.PollinationsClient.RecordedRequests);
    }

    /// <summary>
    /// Anonimowe żądanie generowania zdjęcia produktu zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GenerateProductImage_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new
        {
            name = "Jabłko"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

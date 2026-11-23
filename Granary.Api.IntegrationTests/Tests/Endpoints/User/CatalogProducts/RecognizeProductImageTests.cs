using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.CatalogProducts;

public sealed class RecognizeProductImageTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Skanowanie zdjęcia produktu zwraca rozpoznane dane z Groq Vision bez zapisu pliku w object storage na etapie podglądu.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_ValidImage_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        Factory.GroqClient.EnqueueVisionJson(
            """{"name":"Awokado Hass","categoryName":"Owoce i Warzywa","suggestedLocation":"Fridge","estimatedExpiryDays":5,"defaultUnit":"szt."}""");
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "avocado.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Awokado Hass", dto.GetProperty("name").GetString());
        Assert.Equal("Fridge", dto.GetProperty("suggestedLocation").GetString());
        Assert.Equal(5, dto.GetProperty("estimatedExpiryDays").GetInt32());
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Brak pliku image lub przesłanie pustego pliku (0 bajtów) zwraca 400 Vision.ImageRequired.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_MissingOrEmptyImage_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateFieldsOnly(("noop", "ignored"));

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Vision.ImageRequired");
    }

    /// <summary>
    /// Anonimowe wywołanie rozpoznawania produktu ze zdjęcia zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "avocado.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Przesłanie pliku SVG zamaskowanego nagłówkiem image/png zostaje odrzucone kodem 400 Vision.InvalidImageType bez wywołania Groq AI.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_NonRasterPayload_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "fake.png",
            TestMediaBytes.SvgPayload,
            "image/png");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Vision.InvalidImageType");
        Assert.Empty(Factory.GroqClient.RecordedVisionRequests);
    }

    /// <summary>
    /// Zdjęcie przekraczające 5 MB zostaje odrzucone kodem 400 Vision.ImageTooLarge przed komunikacją z modelem AI.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_OversizedImage_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "huge.png",
            TestMediaBytes.CreateOversizedPng(),
            "image/png");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Vision.ImageTooLarge");
        Assert.Empty(Factory.GroqClient.RecordedVisionRequests);
    }
}

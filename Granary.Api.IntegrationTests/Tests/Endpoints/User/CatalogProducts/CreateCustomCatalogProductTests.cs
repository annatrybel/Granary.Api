using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.CatalogProducts;

public sealed class CreateCustomCatalogProductTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Utworzenie produktu niestandardowego z obrazem Base64 zapisuje obraz w folderze products i przypisuje właściciela.
    /// </summary>
    [Fact]
    public async Task CreateCustomCatalogProduct_NewProductWithImage_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var name = $"Domowy dżem {Guid.NewGuid():N}"[..24];

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name,
            categoryId,
            defaultUnit = "słoik",
            defaultShelfLifeDays = 90,
            imageUrl = TestMediaBytes.TinyPngDataUri
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(name, dto.GetProperty("name").GetString());
        Assert.Equal(user.Id, dto.GetProperty("createdByUserId").GetGuid());
        Assert.Single(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("products/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Gdy istnieje produkt systemowy o tej samej nazwie (bez rozróżniania wielkości liter), endpoint zwraca istniejący zamiast tworzyć duplikat.
    /// </summary>
    [Fact]
    public async Task CreateCustomCatalogProduct_MatchesExistingOfficialName_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var name = $"Mleko Kokosowe {Guid.NewGuid():N}"[..26];
        var official = await Data.CreateProductAsync(categoryId, name: name);

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = name.ToUpperInvariant(),
            categoryId = Guid.Empty,
            defaultUnit = "ml"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(official.Id, dto.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("createdByUserId").ValueKind);
    }

    /// <summary>
    /// Pusta nazwa produktu zwraca 400 Product.NameRequired.
    /// </summary>
    [Fact]
    public async Task CreateCustomCatalogProduct_BlankName_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = "   ",
            categoryId = Guid.Empty
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Product.NameRequired");
    }

    /// <summary>
    /// Przekazanie nieistniejącego CategoryId zwraca 404 Category.NotFound.
    /// </summary>
    [Fact]
    public async Task CreateCustomCatalogProduct_UnknownCategory_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = "Produkt nieznana kategoria",
            categoryId = Guid.NewGuid()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Category.NotFound");
    }

    /// <summary>
    /// Anonimowe tworzenie produktu niestandardowego zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task CreateCustomCatalogProduct_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = "Anonimowy produkt"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Zewnętrzny adres URL (np. SSRF) oraz nieprawidłowe dane Base64 zostają odrzucone kodem 400 bez zapisu produktu ani pobierania URL przez serwer.
    /// </summary>
    [Theory]
    [InlineData("https://evil.example.com/ssrf.jpg", "Storage.ExternalUrlNotAllowed")]
    [InlineData("http://169.254.169.254/latest/meta-data/", "Storage.ExternalUrlNotAllowed")]
    public async Task CreateCustomCatalogProduct_ExternalImageUrl_Return400(string imageUrl, string expectedCode)
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = $"SsrfTest_{Guid.NewGuid():N}"[..20],
            categoryId,
            imageUrl
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            expectedCode);
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Podmiana zawartości data:image/png;base64 na kod SVG zostaje odrzucona kodem 400 Storage.InvalidImageData.
    /// </summary>
    [Fact]
    public async Task CreateCustomCatalogProduct_NonRasterDataUri_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = $"SvgData_{Guid.NewGuid():N}"[..20],
            categoryId,
            imageUrl = TestMediaBytes.SvgDataUri
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Storage.InvalidImageData");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Obraz Base64 przekraczający 5 MB po zdekodowaniu (np. 6 MB) zostaje odrzucony kodem 400 Storage.ImageTooLarge bez zapisu w storage.
    /// </summary>
    [Fact]
    public async Task CreateCustomCatalogProduct_OversizedDataUri_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var oversizedDataUri = TestMediaBytes.CreateOversizedPngDataUri(6 * 1024 * 1024);

        // Act
        using var response = await client.PostAsJsonAsync("/api/catalog-products/custom", new
        {
            name = $"BigData_{Guid.NewGuid():N}"[..20],
            categoryId,
            imageUrl = oversizedDataUri
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Storage.ImageTooLarge");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.CatalogProducts;

public sealed class CreateGlobalProductTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Utworzenie produktu systemowego z obrazem Base64 zapisuje obraz w folderze products i zwraca produkt bez właściciela.
    /// </summary>
    [Fact]
    public async Task CreateGlobalProduct_ValidPayloadWithBase64Image_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var name = $"Ser systemowy {Guid.NewGuid():N}"[..24];

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/catalog-products", new
        {
            name,
            categoryId,
            defaultUnit = "g",
            defaultShelfLifeDays = 21,
            imageUrl = TestMediaBytes.TinyPngDataUri
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var createdId = dto.GetProperty("id").GetGuid();
        TrackProduct(createdId);

        Assert.Equal(name, dto.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("createdByUserId").ValueKind);
        Assert.Single(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("products/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Przesłanie historycznej jednostki "szt." zostaje znormalizowane do kanonicznego kodu "pcs".
    /// </summary>
    [Fact]
    public async Task CreateGlobalProduct_LegacyUnitSzt_NormalizesToCanonicalPcs()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var name = $"UnitNorm_{Guid.NewGuid():N}"[..18];

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/catalog-products", new
        {
            name,
            categoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        TrackProduct(dto.GetProperty("id").GetGuid());
        Assert.Equal("pcs", dto.GetProperty("defaultUnit").GetString());
    }

    /// <summary>
    /// Pusta nazwa produktu zostaje odrzucona walidacją modelu z kodem 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task CreateGlobalProduct_BlankName_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/catalog-products", new
        {
            name = "   ",
            categoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Name");
    }

    /// <summary>
    /// Przekazanie nieistniejącego CategoryId zwraca 404 Category.NotFound.
    /// </summary>
    [Fact]
    public async Task CreateGlobalProduct_UnknownCategory_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/catalog-products", new
        {
            name = "Produkt zła kategoria",
            categoryId = Guid.NewGuid(),
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Category.NotFound");
    }

    /// <summary>
    /// Użytkownik z rolą User próbujący utworzyć produkt systemowy otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task CreateGlobalProduct_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();

        // Act
        using var response = await userClient.PostAsJsonAsync("/api/admin/catalog-products", new
        {
            name = "Produkt niedozwolony",
            categoryId,
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

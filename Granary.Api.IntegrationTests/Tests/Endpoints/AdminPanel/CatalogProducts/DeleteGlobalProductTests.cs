using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.CatalogProducts;

public sealed class DeleteGlobalProductTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Usunięcie nieużywanego produktu usuwa rekord z bazy oraz przypisane zarządzane zdjęcie ze storage.
    /// </summary>
    [Fact]
    public async Task DeleteGlobalProduct_UnreferencedProduct_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var managedUrl = $"{FakeFileStorageService.PublicBaseUrl}/storage/v1/object/public/{FakeFileStorageService.BucketName}/products/to-del.png";
        var product = await Data.CreateProductAsync(imageUrl: managedUrl);

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/catalog-products/{product.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<Product>(product.Id);
        Assert.Contains("products/to-del.png", Factory.FileStorage.DeletedPaths);
    }

    /// <summary>
    /// Usunięcie produktu używanego w spiżarni, przepisie lub na liście zakupów jest blokowane konfliktem 409 Product.Conflict.
    /// </summary>
    [Fact]
    public async Task DeleteGlobalProduct_ReferencedByPantry_Return409()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, user) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();
        await Data.CreatePantryItemAsync(user.Id, product.Id);

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/catalog-products/{product.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Product.Conflict");
    }

    /// <summary>
    /// Próba usunięcia nieistniejącego produktu zwraca 404 Product.NotFound.
    /// </summary>
    [Fact]
    public async Task DeleteGlobalProduct_UnknownProduct_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/catalog-products/{Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Product.NotFound");
    }

    /// <summary>
    /// Użytkownik z rolą User otrzymuje 403 Auth.Forbidden przy próbie usunięcia produktu systemowego.
    /// </summary>
    [Fact]
    public async Task DeleteGlobalProduct_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var product = await Data.CreateProductAsync();

        // Act
        using var response = await userClient.DeleteAsync($"/api/admin/catalog-products/{product.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

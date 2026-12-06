using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.CatalogProducts;

public sealed class PromoteCustomProductTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator przekształca prywatny produkt użytkownika w produkt oficjalny (CreatedByUserId = null) z możliwością skorygowania metadanych katalogowych.
    /// </summary>
    [Fact]
    public async Task PromoteCustomProduct_ValidCustomProduct_Returns200AndClearsCreatedByUserId()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, owner) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var promotedName = $"Oficjalny_{Guid.NewGuid():N}"[..18];
        var customProduct = await Data.CreateProductAsync(
            categoryId,
            name: $"Custom_{Guid.NewGuid():N}"[..16],
            createdByUserId: owner.Id,
            unit: "szt.");

        // Act
        using var response = await adminClient.PostAsJsonAsync($"/api/admin/catalog-products/{customProduct.Id}/promote", new
        {
            name = promotedName,
            categoryId,
            defaultUnit = "pcs",
            defaultShelfLifeDays = 14,
            translations = new Dictionary<string, string?> { ["en"] = "Promoted Official Product" }
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(promotedName, dto.GetProperty("name").GetString());
        Assert.True(
            !dto.TryGetProperty("createdByUserId", out var ownerProp) || ownerProp.ValueKind == JsonValueKind.Null);

        var persisted = await Persistence.QueryAsync(db =>
            db.Products.AsNoTracking().SingleAsync(p => p.Id == customProduct.Id));
        Assert.Null(persisted.CreatedByUserId);
        Assert.Equal(promotedName, persisted.Name);
        Assert.Equal("pcs", persisted.Unit);
    }

    /// <summary>
    /// Promocja bez przesłania opcjonalnych pól (pusty obiekt JSON) zachowuje oryginalną nazwę i jednostkę produktu.
    /// </summary>
    [Fact]
    public async Task PromoteCustomProduct_EmptyPayload_PreservesExistingMetadataAndPromotes()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, owner) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var originalName = $"KeepMeta_{Guid.NewGuid():N}"[..16];
        var customProduct = await Data.CreateProductAsync(
            categoryId,
            name: originalName,
            createdByUserId: owner.Id,
            unit: "kg");

        // Act
        using var response = await adminClient.PostAsJsonAsync($"/api/admin/catalog-products/{customProduct.Id}/promote", new { });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var persisted = await Persistence.QueryAsync(db =>
            db.Products.AsNoTracking().SingleAsync(p => p.Id == customProduct.Id));
        Assert.Null(persisted.CreatedByUserId);
        Assert.Equal(originalName, persisted.Name);
        Assert.Equal("kg", persisted.Unit);
    }

    /// <summary>
    /// Zwykły użytkownik bez roli Administrator otrzymuje 403 Auth.Forbidden przy próbie promocji produktu.
    /// </summary>
    [Fact]
    public async Task PromoteCustomProduct_UserRole_Return403()
    {
        // Arrange
        var (userClient, owner) = await CreateUserClientAsync();
        var customProduct = await Data.CreateProductAsync(createdByUserId: owner.Id);

        // Act
        using var response = await userClient.PostAsJsonAsync($"/api/admin/catalog-products/{customProduct.Id}/promote", new
        {
            name = customProduct.Name,
            categoryId = customProduct.CategoryId,
            defaultUnit = "pcs",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

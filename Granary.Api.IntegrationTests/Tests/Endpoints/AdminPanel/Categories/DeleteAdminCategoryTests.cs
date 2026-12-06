using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Categories;

public sealed class DeleteAdminCategoryTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator usuwa nieużywaną kategorię (bez przypisanych produktów), a rekord znika z bazy wraz z powiązaną ikoną w storage.
    /// </summary>
    [Fact]
    public async Task DeleteAdminCategory_UnreferencedCategoryWithIcon_Returns200DeletesRowAndStorageIcon()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            "del-cat.png",
            TestMediaBytes.TinyPng,
            "image/png",
            ("Name", $"DelKat_{Guid.NewGuid():N}"[..16]),
            ("DisplayOrder", "985"),
            ("IsPantryStaple", "false"));
        using var createResp = await adminClient.PostAsync("/api/admin/categories", form);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = System.Text.Json.JsonElement.Parse(await createResp.Content.ReadAsStringAsync());
        var categoryId = created.GetProperty("id").GetGuid();
        var uploadedUrl = created.GetProperty("imageUrl").GetString()!;
        TrackCategory(categoryId);

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/categories/{categoryId}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Persistence.AssertEntityDeletedAsync<Category>(categoryId);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => uploadedUrl.EndsWith(p, StringComparison.Ordinal));
    }

    /// <summary>
    /// Próba usunięcia kategorii posiadającej przypisane produkty zwraca 409 Category.HasProducts i zachowuje kategorię w bazie.
    /// </summary>
    [Fact]
    public async Task DeleteAdminCategory_CategoryWithAssignedProducts_Returns409()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync(name: $"BusyKat_{Guid.NewGuid():N}"[..16], displayOrder: 986);
        await Data.CreateProductAsync(categoryId: category.Id, name: $"ProdBusy_{Guid.NewGuid():N}"[..16]);

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/categories/{category.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Category.HasProducts");
    }

    /// <summary>
    /// Próba usunięcia domyślnej kategorii fallback ("Inne") zwraca 409 Category.CannotDeleteDefault.
    /// </summary>
    [Fact]
    public async Task DeleteAdminCategory_DefaultFallbackCategoryInne_Returns409()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var inneId = await Persistence.QueryAsync(db =>
            db.Categories.Where(c => c.Name == "Inne").Select(c => c.Id).SingleAsync());

        // Act
        using var response = await adminClient.DeleteAsync($"/api/admin/categories/{inneId}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Category.CannotDeleteDefault");
    }

    /// <summary>
    /// Zwykły użytkownik bez roli Administrator otrzymuje 403 Auth.Forbidden przy próbie usunięcia kategorii.
    /// </summary>
    [Fact]
    public async Task DeleteAdminCategory_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var category = await Data.CreateCategoryAsync(name: $"ForbDel_{Guid.NewGuid():N}"[..16], displayOrder: 987);

        // Act
        using var response = await userClient.DeleteAsync($"/api/admin/categories/{category.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

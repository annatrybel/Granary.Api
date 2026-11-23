using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Categories;

public sealed class UpdateCategoryFormTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przesłanie nowej ikony przez multipart zapisuje plik w folderze categories i usuwa poprzedni zarządzany URL.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryForm_ValidImageUpload_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var oldUrl = $"{FakeFileStorageService.PublicBaseUrl}/storage/v1/object/public/{FakeFileStorageService.BucketName}/categories/old.png";
        var category = await Data.CreateCategoryAsync(imageUrl: oldUrl);
        using var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            "icon.png",
            TestMediaBytes.TinyPng,
            "image/png",
            ("Name", "Kategoria z ikoną"),
            ("DisplayOrder", "50"),
            ("IsPantryStaple", "false"));

        // Act
        using var response = await adminClient.PutAsync($"/api/admin/categories/{category.Id}", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var newUrl = dto.GetProperty("imageUrl").GetString();
        Assert.False(string.IsNullOrWhiteSpace(newUrl));
        Assert.NotEqual(oldUrl, newUrl);
        Assert.Single(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("categories/", StringComparison.Ordinal));
        Assert.Contains("categories/old.png", Factory.FileStorage.DeletedPaths);
    }

    /// <summary>
    /// Pusty plik lub plik o typie innym niż image/* zostaje odrzucony kodem 400.
    /// </summary>
    [Theory]
    [InlineData("empty.png", "image/png", false, "Category.ImageEmpty")]
    [InlineData("notes.txt", "text/plain", true, "Category.InvalidImageType")]
    public async Task UpdateCategoryForm_InvalidImageFile_Return400(
        string fileName,
        string contentType,
        bool nonEmpty,
        string expectedCode)
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync();
        byte[] bytes = nonEmpty ? [0x41, 0x42, 0x43] : [];
        using var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            fileName,
            bytes,
            contentType,
            ("Name", "Kategoria testowa"),
            ("DisplayOrder", "1"));

        // Act
        using var response = await adminClient.PutAsync($"/api/admin/categories/{category.Id}", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            expectedCode);
    }

    /// <summary>
    /// Próba wysłania formularza dla nieistniejącej kategorii zwraca 404 Category.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryForm_UnknownCategory_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            "icon.png",
            TestMediaBytes.TinyPng,
            "image/png",
            ("Name", "Nieznana"),
            ("DisplayOrder", "1"));

        // Act
        using var response = await adminClient.PutAsync($"/api/admin/categories/{Guid.NewGuid()}", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Category.NotFound");
    }

    /// <summary>
    /// Użytkownik bez uprawnień administratora nie może wysłać formularza kategorii (403 Auth.Forbidden).
    /// </summary>
    [Fact]
    public async Task UpdateCategoryForm_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateFieldsOnly(("Name", "Zablokowana"), ("DisplayOrder", "1"));

        // Act
        using var response = await userClient.PutAsync($"/api/admin/categories/{Guid.NewGuid()}", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }

    /// <summary>
    /// Ikona kategorii zawierająca kod SVG zamaskowany jako image/png zostaje odrzucona kodem 400 Category.InvalidImageType.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryForm_SvgSpoofedAsPng_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            "icon.png",
            TestMediaBytes.SvgPayload,
            "image/png",
            ("Name", "Kategoria SVG"),
            ("DisplayOrder", "1"));

        // Act
        using var response = await adminClient.PutAsync($"/api/admin/categories/{category.Id}", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Category.InvalidImageType");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Ikona kategorii przekraczająca 5 MB zostaje odrzucona kodem 400 Category.ImageTooLarge.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryForm_OversizedImage_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            "huge.png",
            TestMediaBytes.CreateOversizedPng(),
            "image/png",
            ("Name", "Kategoria Big"),
            ("DisplayOrder", "1"));

        // Act
        using var response = await adminClient.PutAsync($"/api/admin/categories/{category.Id}", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Category.ImageTooLarge");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Prawidłowe bajty PNG przesłane jako icon.svg zapisują plik w folderze categories z rozszerzeniem .png.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryForm_MisleadingExtension_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "ImageFile",
            "icon.svg",
            TestMediaBytes.TinyPng,
            "image/svg+xml",
            ("Name", "Kategoria PNG"),
            ("DisplayOrder", "1"));

        // Act
        using var response = await adminClient.PutAsync($"/api/admin/categories/{category.Id}", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var uploaded = Assert.Single(Factory.FileStorage.UploadedObjects);
        Assert.StartsWith("categories/", uploaded.StoragePath, StringComparison.Ordinal);
        Assert.EndsWith(".png", uploaded.StoragePath, StringComparison.Ordinal);
    }
}

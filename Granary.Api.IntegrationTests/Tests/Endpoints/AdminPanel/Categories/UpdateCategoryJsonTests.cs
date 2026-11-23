using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Categories;

public sealed class UpdateCategoryJsonTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Zmiana nazwy kategorii przez JSON usuwa nieaktualne tłumaczenia CategoryTranslations i zapisuje nowy adres obrazu.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryJson_ValidRenameAndImage_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync(name: "Stara kategoria", displayOrder: 90);
        var enLangId = await Data.GetLanguageIdAsync("en");
        await Data.AddCategoryTranslationAsync(category.Id, enLangId, "Old Category");

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/categories/{category.Id}", new
        {
            name = "Nowa kategoria",
            displayOrder = 95,
            imageUrl = "https://cdn.granary.test/cat.png",
            isPantryStaple = true
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Nowa kategoria", dto.GetProperty("name").GetString());
        Assert.True(dto.GetProperty("isPantryStaple").GetBoolean());

        var translationCount = await Persistence.QueryAsync(db =>
            db.CategoryTranslations.CountAsync(t => t.CategoryId == category.Id));
        Assert.Equal(0, translationCount);
    }

    /// <summary>
    /// Błędne dane (pusta nazwa, ujemna kolejność lub niepoprawny URL obrazu) zwracają 400 ProblemDetails.
    /// </summary>
    [Theory]
    [InlineData("   ", 1, null, "Category.InvalidName")]
    [InlineData("Nabiał", -1, null, "Category.InvalidDisplayOrder")]
    [InlineData("Nabiał", 1, "ftp://bad.example/img.png", "Category.InvalidImageUrl")]
    [InlineData("Nabiał", 1, "http://insecure.example/img.png", "Category.InvalidImageUrl")]
    [InlineData("Nabiał", 1, "javascript:alert(1)", "Category.InvalidImageUrl")]
    public async Task UpdateCategoryJson_InvalidFields_Return400(
        string name,
        int displayOrder,
        string? imageUrl,
        string expectedCode)
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var category = await Data.CreateCategoryAsync();

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/categories/{category.Id}", new
        {
            name,
            displayOrder,
            imageUrl,
            isPantryStaple = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            expectedCode);
    }

    /// <summary>
    /// Próba edycji nieistniejącej kategorii zwraca 404 Category.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryJson_UnknownCategory_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PutAsJsonAsync($"/api/admin/categories/{Guid.NewGuid()}", new
        {
            name = "Nieistniejąca",
            displayOrder = 1,
            isPantryStaple = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Category.NotFound");
    }

    /// <summary>
    /// Użytkownik bez roli Administrator otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task UpdateCategoryJson_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PutAsJsonAsync($"/api/admin/categories/{Guid.NewGuid()}", new
        {
            name = "Zablokowana",
            displayOrder = 1,
            isPantryStaple = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Categories;

public sealed class CreateAdminCategoryTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator tworzy nową kategorię wraz z tłumaczeniami, a rekord zostaje utrwalony w bazie.
    /// </summary>
    [Fact]
    public async Task CreateAdminCategory_ValidRequest_Returns201AndPersistsCategoryWithTranslations()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var name = $"NowaKat_{Guid.NewGuid():N}"[..16];

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/categories", new
        {
            name,
            displayOrder = 980,
            isPantryStaple = true,
            translations = new Dictionary<string, string?> { ["en"] = "New Test Category" }
        });

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var createdId = dto.GetProperty("id").GetGuid();
        TrackCategory(createdId);

        var persisted = await Persistence.QueryAsync(db =>
            db.Categories.Include(c => c.Translations).AsNoTracking().SingleAsync(c => c.Id == createdId));
        Assert.Equal(name, persisted.Name);
        Assert.True(persisted.IsPantryStaple);
        Assert.Contains(persisted.Translations, t => t.Name == "New Test Category");
    }

    /// <summary>
    /// Próba utworzenia kategorii o nazwie istniejącej już w katalogu zwraca 409 Conflict.
    /// </summary>
    [Fact]
    public async Task CreateAdminCategory_DuplicateName_Returns409()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var existing = await Data.CreateCategoryAsync(name: $"DupKat_{Guid.NewGuid():N}"[..16], displayOrder: 981);

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/admin/categories", new
        {
            name = existing.Name,
            displayOrder = 982,
            isPantryStaple = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Category.AlreadyExists");
    }

    /// <summary>
    /// Zwykły użytkownik bez roli Administrator nie może utworzyć kategorii i otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task CreateAdminCategory_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsJsonAsync("/api/admin/categories", new
        {
            name = $"ForbKat_{Guid.NewGuid():N}"[..16],
            displayOrder = 983,
            isPantryStaple = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

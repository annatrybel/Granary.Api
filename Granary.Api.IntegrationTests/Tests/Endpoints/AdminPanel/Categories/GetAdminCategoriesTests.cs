using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Categories;

public sealed class GetAdminCategoriesTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator pobiera listę kategorii posortowaną według DisplayOrder z polami ImageUrl oraz IsPantryStaple.
    /// </summary>
    [Fact]
    public async Task GetAdminCategories_OrderedList_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var staple = await Data.CreateCategoryAsync(name: "Przyprawy Test", displayOrder: 999, isPantryStaple: true);

        // Act
        using var response = await adminClient.GetAsync("/api/admin/categories");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.NotEmpty(items);
        var orders = items.Select(c => c.GetProperty("displayOrder").GetInt32()).ToList();
        Assert.Equal(orders.OrderBy(o => o).ToList(), orders);
        var returnedStaple = Assert.Single(items, c => c.GetProperty("id").GetGuid() == staple.Id);
        Assert.True(returnedStaple.GetProperty("isPantryStaple").GetBoolean());
    }

    /// <summary>
    /// Anonimowe pobranie kategorii panelu administratora zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetAdminCategories_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/admin/categories");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Zwykły użytkownik bez uprawnień administratora otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task GetAdminCategories_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync("/api/admin/categories");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

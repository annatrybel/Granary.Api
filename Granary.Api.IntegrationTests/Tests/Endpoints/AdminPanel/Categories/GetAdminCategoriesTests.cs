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
        using var response = await adminClient.GetAsync("/api/admin/categories?pageSize=100");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .GetProperty("items")
            .EnumerateArray()
            .ToList();
        Assert.NotEmpty(items);
        var orders = items.Select(c => c.GetProperty("displayOrder").GetInt32()).ToList();
        Assert.Equal(orders.OrderBy(o => o).ToList(), orders);
        var returnedStaple = Assert.Single(items, c => c.GetProperty("id").GetGuid() == staple.Id);
        Assert.True(returnedStaple.GetProperty("isPantryStaple").GetBoolean());
    }

    /// <summary>
    /// Pobranie kategorii w panelu administratora z nagłówkiem Accept-Language: en zwraca zlokalizowaną angielską nazwę kategorii.
    /// </summary>
    [Fact]
    public async Task GetAdminCategories_EnglishAcceptLanguage_ReturnsLocalizedCategoryName()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var tag = $"CATEN_{Guid.NewGuid():N}"[..10];
        var category = await Data.CreateCategoryAsync(name: $"{tag} Pieczywo", displayOrder: 998);
        await Data.AddCategoryTranslationAsync(category.Id, enLangId, $"{tag} Bakery");

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/admin/categories?search={Uri.EscapeDataString(tag)}");
        request.Headers.AcceptLanguage.ParseAdd("en");

        // Act
        using var response = await adminClient.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        var list = root.GetProperty("items").EnumerateArray().ToList();

        var returned = Assert.Single(list, c => c.GetProperty("id").GetGuid() == category.Id);
        Assert.Equal($"{tag} Bakery", returned.GetProperty("localizedName").GetString());
        Assert.Equal($"{tag} Pieczywo", returned.GetProperty("name").GetString());
    }

    /// <summary>
    /// Lista kategorii panelu administratora obsługuje stronicowanie oraz wyszukiwanie po nazwie i zwraca obiekt PagedResult (items, totalCount, page, pageSize).
    /// </summary>
    [Fact]
    public async Task GetAdminCategories_WithPaginationAndSearch_ReturnsPagedResult()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var tag = $"PGCAT_{Guid.NewGuid():N}"[..12];
        await Data.CreateCategoryAsync(name: $"{tag}_1", displayOrder: 901);
        await Data.CreateCategoryAsync(name: $"{tag}_2", displayOrder: 902);
        await Data.CreateCategoryAsync(name: $"{tag}_3", displayOrder: 903);

        // Act
        using var response = await adminClient.GetAsync(
            $"/api/admin/categories?search={Uri.EscapeDataString(tag)}&page=1&pageSize=2");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        Assert.Equal(3, root.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, root.GetProperty("page").GetInt32());
        Assert.Equal(2, root.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, root.GetProperty("items").GetArrayLength());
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

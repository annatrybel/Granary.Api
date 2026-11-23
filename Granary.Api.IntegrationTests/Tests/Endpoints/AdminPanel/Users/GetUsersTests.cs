using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class GetUsersTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wyszukiwanie użytkowników poprawnie eskejpuje znaki specjalne LIKE (% oraz _) w zapytaniu EF.Functions.ILike przed projekcją DTO.
    /// </summary>
    [Fact]
    public async Task GetUsers_EscapedWildcardSearchAndSort_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var wildcardToken = $"usr_pct%50_{Guid.NewGuid():N}"[..20];
        var decoyToken = wildcardToken.Replace("_pct%50_", "XpctABCX", StringComparison.Ordinal);
        var (_, targetUser) = await Data.CreateUserAsync(email: $"{wildcardToken}@granary.test");
        var (_, decoyUser) = await Data.CreateUserAsync(email: $"{decoyToken}@granary.test");

        // Act
        using var response = await adminClient.GetAsync(
            $"/api/adminPanel/users/get-all-users?search={Uri.EscapeDataString(wildcardToken)}&sortBy=email&sortDirection=desc&page=1&pageSize=10");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .GetProperty("items")
            .EnumerateArray()
            .Select(u => Guid.Parse(u.GetProperty("userId").GetString()!))
            .ToList();
        Assert.Contains(targetUser.Id, items);
        Assert.DoesNotContain(decoyUser.Id, items);
    }

    /// <summary>
    /// Anonimowe pobranie listy użytkowników zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetUsers_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/adminPanel/users/get-all-users");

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
    public async Task GetUsers_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync("/api/adminPanel/users/get-all-users");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

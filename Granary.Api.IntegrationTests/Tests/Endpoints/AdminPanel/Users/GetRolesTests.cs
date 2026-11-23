using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class GetRolesTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator pobiera słownik ról zawierający co najmniej role Administrator i User.
    /// </summary>
    [Fact]
    public async Task GetRoles_AdminRequest_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.GetAsync("/api/adminPanel/users/roles");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var roleNames = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .EnumerateArray()
            .Select(r => r.GetProperty("name").GetString())
            .ToList();
        Assert.Contains("Administrator", roleNames);
        Assert.Contains("User", roleNames);
    }

    /// <summary>
    /// Anonimowe pobranie ról systemowych zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetRoles_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/adminPanel/users/roles");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Zwykły użytkownik bez roli Administrator otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task GetRoles_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync("/api/adminPanel/users/roles");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

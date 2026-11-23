using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class GetUserByIdTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator pobiera szczegóły istniejącego użytkownika wraz z przypisaną rolą.
    /// </summary>
    [Fact]
    public async Task GetUserById_ExistingUser_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, targetUser) = await CreateUserClientAsync();

        // Act
        using var response = await adminClient.GetAsync($"/api/adminPanel/users/get-user-by-id?userId={targetUser.Id}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(targetUser.Id.ToString(), json.GetProperty("userId").GetString());
        Assert.Equal(targetUser.Email, json.GetProperty("email").GetString());
        Assert.Equal("User", json.GetProperty("roleName").GetString());
    }

    /// <summary>
    /// Pusty lub niepoprawny format GUID parametru userId zwraca 400 ProblemDetails.
    /// </summary>
    [Theory]
    [InlineData("", "UserMgmt.UserIdRequired")]
    [InlineData("not-a-guid", "UserMgmt.InvalidUserId")]
    public async Task GetUserById_InvalidOrMissingId_Return400(string userId, string expectedCode)
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.GetAsync($"/api/adminPanel/users/get-user-by-id?userId={Uri.EscapeDataString(userId)}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            expectedCode);
    }

    /// <summary>
    /// Nieistniejący identyfikator GUID zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task GetUserById_UnknownUser_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.GetAsync($"/api/adminPanel/users/get-user-by-id?userId={Guid.NewGuid()}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }

    /// <summary>
    /// Zwykły użytkownik próbujący pobrać dane innego konta w panelu admina otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task GetUserById_UserRole_Return403()
    {
        // Arrange
        var (userClient, targetUser) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.GetAsync($"/api/adminPanel/users/get-user-by-id?userId={targetUser.Id}");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

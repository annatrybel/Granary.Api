using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class LockUserTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Zablokowanie użytkownika ustawia LockoutEnd w przyszłości i unieważnia jego aktywne tokeny odświeżania.
    /// </summary>
    [Fact]
    public async Task LockUser_TargetUser_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, targetUser) = await CreateUserClientAsync();
        var originalStamp = targetUser.SecurityStamp;
        var activeToken = await Data.CreateRefreshTokenAsync(targetUser.Id);

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/lock-user/{targetUser.Id}", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var persisted = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == targetUser.Id).Select(u => new { u.LockoutEnd, u.SecurityStamp }).SingleAsync());
        Assert.NotNull(persisted.LockoutEnd);
        Assert.True(persisted.LockoutEnd > DateTimeOffset.UtcNow);
        Assert.NotEqual(originalStamp, persisted.SecurityStamp);

        var revoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == activeToken.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(revoked);
    }

    /// <summary>
    /// Próba zablokowania własnego konta przez administratora zostaje odrzucona kodem 400 UserMgmt.SelfAction.
    /// </summary>
    [Fact]
    public async Task LockUser_SelfLockout_Return400()
    {
        // Arrange
        var (adminClient, adminUser) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/lock-user/{adminUser.Id}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "UserMgmt.SelfAction");
    }

    /// <summary>
    /// Próba zablokowania nieistniejącego użytkownika zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task LockUser_UnknownUser_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/lock-user/{Guid.NewGuid()}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }

    /// <summary>
    /// Użytkownik z rolą User nie może wywołać blokady konta i otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task LockUser_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var (_, targetUser) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsync($"/api/adminPanel/users/lock-user/{targetUser.Id}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

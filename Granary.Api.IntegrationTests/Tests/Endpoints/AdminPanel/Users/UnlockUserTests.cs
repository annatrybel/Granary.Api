using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class UnlockUserTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Odblokowanie użytkownika czyści datę LockoutEnd w bazie danych.
    /// </summary>
    [Fact]
    public async Task UnlockUser_LockedUser_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var lockedUser = await Data.CreatePasswordUserAsync("TestPass123!", lockedOut: true);

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/unlock-user/{lockedUser.Id}", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lockoutEnd = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == lockedUser.Id).Select(u => u.LockoutEnd).SingleAsync());
        Assert.Null(lockoutEnd);
    }

    /// <summary>
    /// Próba odblokowania nieistniejącego użytkownika zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task UnlockUser_UnknownUser_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/unlock-user/{Guid.NewGuid()}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }

    /// <summary>
    /// Anonimowe żądanie odblokowania użytkownika zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UnlockUser_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsync($"/api/adminPanel/users/unlock-user/{Guid.NewGuid()}", null);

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
    public async Task UnlockUser_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsync($"/api/adminPanel/users/unlock-user/{Guid.NewGuid()}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

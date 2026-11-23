using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class LogoutTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Zalogowany użytkownik z rolą User wylogowuje się poprawnie ze statusem 200 OK.
    /// </summary>
    [Fact]
    public async Task Logout_AuthenticatedUser_Return200()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsync("/api/authentication/logout", content: null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// Zalogowany administrator wylogowuje się poprawnie ze statusem 200 OK.
    /// </summary>
    [Fact]
    public async Task Logout_AuthenticatedAdmin_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsync("/api/authentication/logout", content: null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// Anonimowe wywołanie wylogowania bez tokena Bearer zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task Logout_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsync("/api/authentication/logout", content: null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Wylogowanie unieważnia aktywne RefreshTokeny użytkownika w bazie i rotuje jego SecurityStamp.
    /// </summary>
    [Fact]
    public async Task Logout_RevokesActiveRefreshTokensAndRotatesStamp_Return200()
    {
        // Arrange
        var (userClient, user) = await CreateUserClientAsync();
        var originalStamp = user.SecurityStamp;
        var activeToken = await Data.CreateRefreshTokenAsync(user.Id);

        // Act
        using var response = await userClient.PostAsync("/api/authentication/logout", content: null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var isRevoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == activeToken.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(isRevoked);

        var updatedStamp = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync());
        Assert.NotEqual(originalStamp, updatedStamp);
    }
}

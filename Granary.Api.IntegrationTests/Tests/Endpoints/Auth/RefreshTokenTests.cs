using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class RefreshTokenTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poprawny Refresh Token zostaje zrotowany: stary jest oznaczany jako unieważniony, a nowy zapisany w bazie jako hash SHA-256.
    /// </summary>
    [Fact]
    public async Task RefreshToken_ValidToken_Return200()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        var seededToken = await Data.CreateRefreshTokenAsync(user.Id);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = seededToken.RawToken
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var newRefreshToken = json.RootElement.GetProperty("refreshToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(newRefreshToken));
        Assert.NotEqual(seededToken.RawToken, newRefreshToken);

        var oldRevoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == seededToken.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(oldRevoked);

        var expectedHash = AuthService.ComputeRefreshTokenHash(newRefreshToken!);
        var storedHashes = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.UserId == user.Id && !t.IsRevoked).Select(t => t.Token).ToListAsync());
        var activeHash = Assert.Single(storedHashes);
        Assert.Equal(expectedHash, activeHash);
        Assert.NotEqual(newRefreshToken, activeHash);
    }

    /// <summary>
    /// Próba ponownego użycia unieważnionego Refresh Tokena (Reuse Detection) zwraca 400 Auth.RefreshTokenReused i unieważnia pozostałe sesje użytkownika.
    /// </summary>
    [Fact]
    public async Task RefreshToken_ReusedRevokedToken_Return400()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        var revokedToken = await Data.CreateRefreshTokenAsync(user.Id, isRevoked: true);
        var activeSibling = await Data.CreateRefreshTokenAsync(user.Id, isRevoked: false);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = revokedToken.RawToken
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenReused");

        var siblingRevoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == activeSibling.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(siblingRevoked);
    }

    /// <summary>
    /// Wygasły Refresh Token zostaje odrzucony kodem 400 Auth.RefreshTokenExpired.
    /// </summary>
    [Fact]
    public async Task RefreshToken_ExpiredToken_Return400()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        var expiredToken = await Data.CreateRefreshTokenAsync(user.Id, expiryDate: DateTime.UtcNow.AddMinutes(-5));
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = expiredToken.RawToken
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenExpired");
    }

    /// <summary>
    /// Wykrycie ponownego użycia unieważnionego Refresh Tokena (Reuse Detection) rotuje również SecurityStamp użytkownika, natychmiast unieważniając aktywne tokeny dostępowe JWT (401).
    /// </summary>
    [Fact]
    public async Task RefreshToken_ReusedRevokedToken_RotatesSecurityStampAndInvalidatesActiveAccessToken()
    {
        // Arrange
        var (activeClient, user) = await CreateUserClientAsync();
        var originalStamp = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync());
        var revokedToken = await Data.CreateRefreshTokenAsync(user.Id, isRevoked: true);
        using var anonymousClient = CreateAnonymousClient();

        // Act
        using var response = await anonymousClient.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = revokedToken.RawToken
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenReused");

        var updatedStamp = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync());
        Assert.NotEqual(originalStamp, updatedStamp);

        using var profileResp = await activeClient.GetAsync("/api/profile/me");
        using var __ = await ProblemDetailsAssert.ReadAndAssertAsync(
            profileResp,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Pusty lub nieznany Refresh Token zwraca odpowiedni błąd walidacji 400.
    /// </summary>
    [Theory]
    [InlineData("   ", "Validation.Failed")]
    [InlineData("unknown-refresh-token", "Auth.InvalidRefreshToken")]
    public async Task RefreshToken_MissingOrUnknownToken_Return400(string tokenValue, string expectedErrorCode)
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = tokenValue
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            expectedErrorCode);
    }
}

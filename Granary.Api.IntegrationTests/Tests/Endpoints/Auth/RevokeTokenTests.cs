using System.Net;
using System.Net.Http.Json;
using System.Text;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class RevokeTokenTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Unieważnienie aktywnego Refresh Tokena oznacza go w bazie jako IsRevoked = true.
    /// </summary>
    [Fact]
    public async Task RevokeToken_ActiveToken_Return200()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        var seededToken = await Data.CreateRefreshTokenAsync(user.Id);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/revoke-token", new
        {
            refreshToken = seededToken.RawToken
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var isRevoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == seededToken.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(isRevoked);
    }

    /// <summary>
    /// Odwołanie nieistniejącego tokena kończy się idempotentnie statusem 200 OK.
    /// </summary>
    [Fact]
    public async Task RevokeToken_UnknownToken_Return200()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/revoke-token", new
        {
            refreshToken = "non-existent-token"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// Niepoprawne ciało żądania JSON zostaje odrzucone przez model binding kodem 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task RevokeToken_InvalidJsonBody_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        using var content = new StringContent("{ invalid", Encoding.UTF8, "application/json");

        // Act
        using var response = await client.PostAsync("/api/authentication/revoke-token", content);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response);
    }
}

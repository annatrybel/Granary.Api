using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class AdminLoginTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poprawne logowanie administratora wystawia token JWT oraz 4-godzinny Refresh Token dla sesji panelu admina.
    /// </summary>
    [Fact]
    public async Task AdminLogin_ValidAdminCredentials_Return200()
    {
        // Arrange
        var admin = await Data.CreatePasswordUserAsync("AdminPass123!", role: "Administrator");
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/admin-login", new
        {
            identifier = admin.Email,
            password = "AdminPass123!"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var refreshToken = json.RootElement.GetProperty("refreshToken").GetString()!;
        var tokenHash = AuthService.ComputeRefreshTokenHash(refreshToken);
        var tokenRow = await Persistence.QueryAsync(db =>
            db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Token == tokenHash));
        Assert.NotEqual(refreshToken, tokenRow.Token);
        Assert.InRange((tokenRow.ExpiryDate - tokenRow.CreationDate).TotalHours, 3.9, 4.1);
    }

    /// <summary>
    /// Zwykły użytkownik bez roli Administrator otrzymuje 400 Auth.InvalidCredentials, aby nie ujawniać istnienia roli.
    /// </summary>
    [Fact]
    public async Task AdminLogin_NonAdminUser_Return400()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("UserPass123!", role: "User");
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/admin-login", new
        {
            identifier = user.Email,
            password = "UserPass123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.InvalidCredentials");
    }

    /// <summary>
    /// Nieaktywowane konto administratora zostaje odrzucone kodem 400 Auth.AccountNotConfirmed.
    /// </summary>
    [Fact]
    public async Task AdminLogin_UnconfirmedAdmin_Return400()
    {
        // Arrange
        var admin = await Data.CreatePasswordUserAsync("AdminPass123!", role: "Administrator", emailConfirmed: false);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/admin-login", new
        {
            identifier = admin.Email,
            password = "AdminPass123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.AccountNotConfirmed");
    }

    /// <summary>
    /// Zablokowane konto administratora otrzymuje błąd 400 Auth.AccountLocked.
    /// </summary>
    [Fact]
    public async Task AdminLogin_LockedAdmin_Return400()
    {
        // Arrange
        var admin = await Data.CreatePasswordUserAsync("AdminPass123!", role: "Administrator", lockedOut: true);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/admin-login", new
        {
            identifier = admin.Email,
            password = "AdminPass123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.AccountLocked");
    }
}

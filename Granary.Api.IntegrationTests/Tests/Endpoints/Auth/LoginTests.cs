using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class LoginTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poprawne logowanie nazwą użytkownika lub adresem e-mail wystawia token JWT oraz 14-dniowy Refresh Token.
    /// </summary>
    [Fact]
    public async Task Login_ValidCredentials_Return200()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("TestPass123!");
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.UserName,
            password = "TestPass123!"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("token").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("refreshToken").GetString()));
    }

    /// <summary>
    /// Błędne hasło lub nieznany identyfikator zwraca jednolity błąd 400 Auth.InvalidCredentials.
    /// </summary>
    [Fact]
    public async Task Login_WrongPassword_Return400()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("TestPass123!");
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password = "WrongPassword123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.InvalidCredentials");
    }

    /// <summary>
    /// Nieaktywowane konto nie może się zalogować i otrzymuje błąd 400 Auth.AccountNotConfirmed.
    /// </summary>
    [Fact]
    public async Task Login_UnconfirmedAccount_Return400()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("TestPass123!", emailConfirmed: false);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password = "TestPass123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.AccountNotConfirmed");
    }

    /// <summary>
    /// Tymczasowo zablokowane konto otrzymuje błąd 400 Auth.AccountLocked.
    /// </summary>
    [Fact]
    public async Task Login_LockedAccount_Return400()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("TestPass123!", lockedOut: true);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password = "TestPass123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.AccountLocked");
    }
}

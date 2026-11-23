using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class ExternalLoginTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wyzwolenie Google OAuth bez jawnego parametru returnUrl przekierowuje (302) do Google z domyślnym originem aplikacji użytkownika.
    /// </summary>
    [Fact]
    public async Task ExternalLogin_DefaultReturnUrl_Return302()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/authentication/external-login?provider=Google");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.StartsWith("https://accounts.google.com/", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Wyzwolenie Google OAuth z dozwolonym adresem powrotnym panelu admina zwraca przekierowanie 302 do dostawcy OAuth.
    /// </summary>
    [Fact]
    public async Task ExternalLogin_AllowedAdminReturnUrl_Return302()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        var returnUrl = Uri.EscapeDataString("https://admin.granary.test/callback");

        // Act
        using var response = await client.GetAsync($"/api/authentication/external-login?provider=Google&returnUrl={returnUrl}");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.StartsWith("https://accounts.google.com/", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Niezaufany adres powrotny returnUrl zostaje zablokowany przed wyzwaniem OAuth kodem 400 Auth.DisallowedOrigin.
    /// </summary>
    [Fact]
    public async Task ExternalLogin_DisallowedReturnUrl_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/authentication/external-login?provider=Google&returnUrl=https://evil.example.com");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.DisallowedOrigin");
    }
}

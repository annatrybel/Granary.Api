using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class ExternalLoginCallbackTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Parametr remoteError przekierowuje użytkownika (302) na dozwoloną stronę logowania z komunikatem błędu zakodowanym zgodnie z RFC 3986 (%20).
    /// </summary>
    [Fact]
    public async Task ExternalLoginCallback_RemoteError_Return302()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync(
            "/api/authentication/external-login-callback?returnUrl=https://app.granary.test&remoteError=access%20denied");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(
            "https://app.granary.test/login?error=access%20denied",
            response.Headers.Location?.OriginalString);
    }

    /// <summary>
    /// Callback wywołany bez zewnętrznego ciasteczka OAuth przekierowuje (302) do frontendu z informacją o błędzie logowania.
    /// </summary>
    [Fact]
    public async Task ExternalLoginCallback_MissingExternalCookie_Return302()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync(
            "/api/authentication/external-login-callback?returnUrl=https://admin.granary.test");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.StartsWith("https://admin.granary.test/login?error=", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Próba przekierowania callbacku OAuth na niezaufany returnUrl kończy się błędem 400 Auth.DisallowedOrigin.
    /// </summary>
    [Fact]
    public async Task ExternalLoginCallback_DisallowedReturnUrl_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync(
            "/api/authentication/external-login-callback?returnUrl=https://evil.example.com");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.DisallowedOrigin");
    }

    /// <summary>
    /// Zweryfikowane logowanie Google dla niepotwierdzonego konta lokalnego potwierdza EmailConfirmed, wiąże login i przekazuje tokeny wyłącznie w #fragment.
    /// </summary>
    [Fact]
    public async Task ExternalLoginCallback_VerifiedUnconfirmedUser_Return302()
    {
        // Arrange
        var authState = new FakeExternalAuthState();
        await using var oauthFactory = CreateOAuthFactory(authState);
        var (_, user) = await Data.CreateUserAsync(emailConfirmed: false);
        var providerKey = $"google-{Guid.NewGuid():N}";
        authState.SetNextPrincipal(providerKey, user.Email!, emailVerified: true);
        using var client = oauthFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        GranaryApiFactory.AttachDistinctIp(client);

        // Act
        using var response = await client.GetAsync(
            "/api/authentication/external-login-callback?returnUrl=https://app.granary.test");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith("https://app.granary.test/login-success#", location.ToString(), StringComparison.Ordinal);
        Assert.True(string.IsNullOrEmpty(location.Query));
        Assert.Contains("token=", location.Fragment, StringComparison.Ordinal);
        Assert.Contains("refreshToken=", location.Fragment, StringComparison.Ordinal);

        var persisted = await Persistence.QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id));
        Assert.True(persisted.EmailConfirmed);
        var hasLogin = await Persistence.QueryAsync(db =>
            db.UserLogins.AnyAsync(l => l.UserId == user.Id && l.LoginProvider == "Google" && l.ProviderKey == providerKey));
        Assert.True(hasLogin);
        var hasRefreshToken = await Persistence.QueryAsync(db => db.RefreshTokens.AnyAsync(t => t.UserId == user.Id));
        Assert.True(hasRefreshToken);
    }

    /// <summary>
    /// Zablokowany użytkownik (zarówno powiązany już z Google, jak i dopasowany po e-mailu) zostaje odrzucony przekierowaniem błędu bez wystawienia tokenów.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExternalLoginCallback_LockedUser_Return302(bool alreadyLinked)
    {
        // Arrange
        var authState = new FakeExternalAuthState();
        await using var oauthFactory = CreateOAuthFactory(authState);
        var lockedUser = await Data.CreatePasswordUserAsync("StrongPass123!", lockedOut: true);
        var providerKey = $"google-{Guid.NewGuid():N}";
        if (alreadyLinked)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var reloaded = await userManager.FindByIdAsync(lockedUser.Id.ToString());
            await userManager.AddLoginAsync(reloaded!, new UserLoginInfo("Google", providerKey, "Google"));
        }

        authState.SetNextPrincipal(providerKey, lockedUser.Email!, emailVerified: true);
        using var client = oauthFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        GranaryApiFactory.AttachDistinctIp(client);

        // Act
        using var response = await client.GetAsync(
            "/api/authentication/external-login-callback?returnUrl=https://app.granary.test");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith("https://app.granary.test/login?error=", location, StringComparison.Ordinal);
        Assert.DoesNotContain("token=", location, StringComparison.OrdinalIgnoreCase);
        Assert.False(await Persistence.QueryAsync(db => db.RefreshTokens.AnyAsync(t => t.UserId == lockedUser.Id)));
    }

    /// <summary>
    /// Zewnętrzne konto bez potwierdzonego claimu email_verified = true nie może powiązać się z istniejącym kontem lokalnym.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task ExternalLoginCallback_UnverifiedExternalEmail_Return302(bool? emailVerified)
    {
        // Arrange
        var authState = new FakeExternalAuthState();
        await using var oauthFactory = CreateOAuthFactory(authState);
        var (_, user) = await Data.CreateUserAsync(emailConfirmed: false);
        var providerKey = $"google-{Guid.NewGuid():N}";
        authState.SetNextPrincipal(providerKey, user.Email!, emailVerified: emailVerified);
        using var client = oauthFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        GranaryApiFactory.AttachDistinctIp(client);

        // Act
        using var response = await client.GetAsync(
            "/api/authentication/external-login-callback?returnUrl=https://app.granary.test");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith("https://app.granary.test/login?error=", location, StringComparison.Ordinal);
        Assert.False(await Persistence.QueryAsync(db =>
            db.UserLogins.AnyAsync(l => l.UserId == user.Id)));
        Assert.False(await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.EmailConfirmed).SingleAsync()));
    }

    /// <summary>
    /// Rejestracja nowego konta przez Google OAuth z nagłówkiem Accept-Language: en zapisuje User.Language = "en".
    /// </summary>
    [Fact]
    public async Task ExternalLoginCallback_NewUserWithEnglishAcceptLanguage_SetsUserLanguage()
    {
        // Arrange
        var authState = new FakeExternalAuthState();
        await using var oauthFactory = CreateOAuthFactory(authState);
        var email = $"oauth-en-{Guid.NewGuid():N}@granary.test";
        var providerKey = $"google-{Guid.NewGuid():N}";
        authState.SetNextPrincipal(providerKey, email, emailVerified: true);
        using var client = oauthFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        GranaryApiFactory.AttachDistinctIp(client);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/authentication/external-login-callback?returnUrl=https://app.granary.test");
        request.Headers.AcceptLanguage.ParseAdd("en-US,en;q=0.9");

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var persisted = await Persistence.QueryAsync(db =>
            db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.Equal("en", persisted.Language);
    }

    private WebApplicationFactory<Program> CreateOAuthFactory(FakeExternalAuthState authState)
    {
        return Factory.WithSettings(
            new Dictionary<string, string?>(),
            services =>
            {
                services.AddSingleton(authState);
                services.AddTransient<FakeExternalAuthenticationHandler>();
                services.PostConfigure<AuthenticationOptions>(options =>
                {
                    if (options.SchemeMap.TryGetValue(IdentityConstants.ExternalScheme, out var schemeBuilder))
                    {
                        schemeBuilder.HandlerType = typeof(FakeExternalAuthenticationHandler);
                    }
                });
            });
    }
}

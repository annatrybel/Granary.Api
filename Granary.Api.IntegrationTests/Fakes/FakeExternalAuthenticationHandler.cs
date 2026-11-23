using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Granary.Api.IntegrationTests.Fakes;

public sealed class FakeExternalAuthState
{
    private readonly Lock _sync = new();
    private AuthenticationTicket? _nextTicket;

    public void SetNextPrincipal(string providerKey, string email, bool? emailVerified, string provider = "Google")
    {
        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, providerKey),
            new(ClaimTypes.Email, email)
        ];

        if (emailVerified.HasValue)
        {
            claims.Add(new Claim("email_verified", emailVerified.Value ? "true" : "false"));
        }

        var identity = new ClaimsIdentity(claims, provider);
        var principal = new ClaimsPrincipal(identity);
        var properties = new AuthenticationProperties();
        properties.Items["LoginProvider"] = provider;

        lock (_sync)
        {
            _nextTicket = new AuthenticationTicket(principal, properties, IdentityConstants.ExternalScheme);
        }
    }

    public AuthenticationTicket? ConsumeTicket()
    {
        lock (_sync)
        {
            var ticket = _nextTicket;
            _nextTicket = null;
            return ticket;
        }
    }
}

public sealed class FakeExternalAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    FakeExternalAuthState state)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder), IAuthenticationSignOutHandler
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var ticket = state.ConsumeTicket();
        return Task.FromResult(ticket is null
            ? AuthenticateResult.NoResult()
            : AuthenticateResult.Success(ticket));
    }

    public Task SignOutAsync(AuthenticationProperties? properties) => Task.CompletedTask;
}

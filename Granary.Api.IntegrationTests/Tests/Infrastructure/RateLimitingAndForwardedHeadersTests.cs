using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class RateLimitingAndForwardedHeadersTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Gdy ForwardedHeaders:TrustAllProxies ma wartość false, fałszowanie X-Forwarded-For przez niezaufanego klienta jest ignorowane i 6. próba logowania zwraca 429 RateLimit.Exceeded.
    /// </summary>
    [Fact]
    public async Task ForwardedHeaders_UntrustedProxySpoofedHeader_Returns429OnSixthAttempt()
    {
        // Arrange
        await using var strictFactory = Factory.WithSettings(
            new Dictionary<string, string?>
            {
                ["ForwardedHeaders:TrustAllProxies"] = "false"
            },
            services => services.AddTransient<IStartupFilter>(_ => new UntrustedPeerStartupFilter(IPAddress.Parse("198.51.100.50"))));
        using var client = strictFactory.CreateClient();

        // Act & Assert
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/authentication/login")
            {
                Content = JsonContent.Create(new
                {
                    identifier = $"spoof-{attempt}-{Guid.NewGuid():N}@granary.test",
                    password = "WrongPassword123!"
                })
            };
            req.Headers.Add("X-Forwarded-For", $"203.0.113.{attempt}");

            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        using var blockedReq = new HttpRequestMessage(HttpMethod.Post, "/api/authentication/login")
        {
            Content = JsonContent.Create(new
            {
                identifier = $"spoof-6-{Guid.NewGuid():N}@granary.test",
                password = "WrongPassword123!"
            })
        };
        blockedReq.Headers.Add("X-Forwarded-For", "203.0.113.99");

        using var blockedResp = await client.SendAsync(blockedReq);
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            blockedResp,
            HttpStatusCode.TooManyRequests,
            "RateLimit.Exceeded");
    }

    /// <summary>
    /// Limit identyfikatora blokuje powyżej 5 prób logowania na ten sam adres e-mail nawet przy zmianie X-Forwarded-For w każdym żądaniu.
    /// </summary>
    [Fact]
    public async Task AuthIdentifierLimiter_RotatingIpsSameEmail_Returns429OnSixthAttempt()
    {
        // Arrange
        await using var isolatedFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:TrustAllProxies"] = "true"
        });
        var targetEmail = $"victim-{Guid.NewGuid():N}@granary.test";

        // Act
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var client = isolatedFactory.CreateClient();
            GranaryApiFactory.AttachDistinctIp(client);
            using var resp = await client.PostAsJsonAsync("/api/authentication/login", new
            {
                identifier = targetEmail,
                password = "WrongPassword123!"
            });
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        using var sixthClient = isolatedFactory.CreateClient();
        GranaryApiFactory.AttachDistinctIp(sixthClient);
        using var blockedResp = await sixthClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = targetEmail.ToUpperInvariant(),
            password = "WrongPassword123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            blockedResp,
            HttpStatusCode.TooManyRequests,
            "RateLimit.Exceeded");

        // Another account from a fresh IP is unaffected
        using var otherClient = isolatedFactory.CreateClient();
        GranaryApiFactory.AttachDistinctIp(otherClient);
        using var otherResp = await otherClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = $"other-{Guid.NewGuid():N}@granary.test",
            password = "WrongPassword123!"
        });
        Assert.Equal(HttpStatusCode.BadRequest, otherResp.StatusCode);
    }

    /// <summary>
    /// Polityka OutboundEmailPolicy ogranicza liczbę wiadomości wysyłanych przez jednego użytkownika do 5 na 15 minut (6. żądanie zwraca 429 RateLimit.Exceeded).
    /// </summary>
    [Fact]
    public async Task OutboundEmailPolicy_SixthRequestBySameUser_Returns429ProblemDetails()
    {
        // Arrange
        await using var isolatedFactory = Factory.WithSettings(new Dictionary<string, string?>());
        var (_, user) = await CreateUserClientAsync();
        using var client = CreateClientForUser(user, "User", isolatedFactory);

        // Act
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var resp = await client.PostAsJsonAsync("/api/profile/invite-member", new
            {
                recipientEmail = $"friend-{attempt}-{Guid.NewGuid():N}@granary.test",
                pantryName = "Domowa Spiżarnia"
            });
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        using var blockedResp = await client.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = $"friend-6-{Guid.NewGuid():N}@granary.test",
            pantryName = "Domowa Spiżarnia"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            blockedResp,
            HttpStatusCode.TooManyRequests,
            "RateLimit.Exceeded");
    }

    private sealed class UntrustedPeerStartupFilter(IPAddress peerIp) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(async (context, nxt) =>
                {
                    context.Connection.RemoteIpAddress = peerIp;
                    await nxt();
                });
                next(app);
            };
        }
    }
}

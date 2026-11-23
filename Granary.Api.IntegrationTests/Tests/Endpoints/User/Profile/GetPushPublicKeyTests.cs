using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class GetPushPublicKeyTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Gdy klucze VAPID są skonfigurowane, endpoint zwraca 200 OK z kluczem publicznym.
    /// </summary>
    [Fact]
    public async Task GetPushPublicKey_ConfiguredVapid_Return200()
    {
        // Arrange
        await using var configuredFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["Vapid:PublicKey"] = "test-vapid-public-key-123",
            ["Vapid:PrivateKey"] = "test-vapid-private-key-456"
        });
        var (_, user) = await CreateUserClientAsync();
        using var client = CreateClientForUser(user, "User", configuredFactory);

        // Act
        using var response = await client.GetAsync("/api/profile/push-public-key");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("test-vapid-public-key-123", json.RootElement.GetProperty("publicKey").GetString());
    }

    /// <summary>
    /// Brak skonfigurowanego klucza VAPID skutkuje odpowiedzią 404 WebPush.NotConfigured.
    /// </summary>
    [Fact]
    public async Task GetPushPublicKey_UnconfiguredVapid_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.GetAsync("/api/profile/push-public-key");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "WebPush.NotConfigured");
    }

    /// <summary>
    /// Anonimowe zapytanie o klucz publiczny VAPID zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetPushPublicKey_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/profile/push-public-key");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

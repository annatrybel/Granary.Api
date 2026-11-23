using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class SavePushSubscriptionTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Ponowne zapisanie subskrypcji WebPush dla tego samego endpointu wykonuje idempotentny upsert zamiast tworzyć duplikat.
    /// </summary>
    [Fact]
    public async Task SavePushSubscription_ValidUpsert_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var endpoint = $"https://push.granary.test/sub/{Guid.NewGuid():N}";
        await Data.CreatePushSubscriptionAsync(user.Id, endpoint: endpoint, p256dh: "old-key", auth: "old-auth");

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/push-subscription", new
        {
            endpoint,
            p256dh = "new-key",
            auth = "new-auth"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var subs = await Persistence.QueryAsync(db =>
            db.DevicePushSubscriptions.Where(s => s.UserId == user.Id && s.Endpoint == endpoint).ToListAsync());
        var updated = Assert.Single(subs);
        Assert.Equal("new-key", updated.P256dh);
        Assert.Equal("new-auth", updated.Auth);
    }

    /// <summary>
    /// Puste pola Endpoint, P256dh lub Auth zostają odrzucone kodem 400 WebPush.InvalidSubscription.
    /// </summary>
    [Theory]
    [InlineData("   ", "key1", "auth1")]
    [InlineData("https://push.granary.test/sub/1", "", "auth1")]
    [InlineData("https://push.granary.test/sub/1", "key1", " \t ")]
    public async Task SavePushSubscription_BlankRequiredField_Return400(string endpoint, string p256dh, string auth)
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/push-subscription", new
        {
            endpoint,
            p256dh,
            auth
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "WebPush.InvalidSubscription");
    }

    /// <summary>
    /// Anonimowe zapisanie subskrypcji WebPush zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task SavePushSubscription_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/push-subscription", new
        {
            endpoint = "https://push.granary.test/sub/anon",
            p256dh = "k1",
            auth = "a1"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Dozwolony host przeglądarkowego dostawcy WebPush (np. fcm.googleapis.com) zostaje zapisany ze statusem 200 OK.
    /// </summary>
    [Fact]
    public async Task SavePushSubscription_AllowedBrowserPushHost_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var endpoint = $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}";

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/push-subscription", new
        {
            endpoint,
            p256dh = "k1",
            auth = "a1"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// Niebezpieczne lub nieznane adresy Endpoint WebPush (HTTP, niestandardowy port, IP literal, nieznana domena) zwracają 400 WebPush.InvalidSubscription.
    /// </summary>
    [Theory]
    [InlineData("http://fcm.googleapis.com/fcm/send/1")]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/1")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://evil.example.com/push/1")]
    [InlineData("https://user:pass@fcm.googleapis.com/fcm/send/1")]
    public async Task SavePushSubscription_DisallowedEndpointUrl_Return400(string endpoint)
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/push-subscription", new
        {
            endpoint,
            p256dh = "k1",
            auth = "a1"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "WebPush.InvalidSubscription");
    }
}

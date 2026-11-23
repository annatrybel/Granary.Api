using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class MarkNotificationAsReadTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Właściciel powiadomienia oznacza je jako odczytane (IsRead = true).
    /// </summary>
    [Fact]
    public async Task MarkNotificationAsRead_OwnedNotification_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var notification = await Data.CreateNotificationAsync(user.Id, isRead: false);

        // Act
        using var response = await client.PatchAsync($"/api/profile/notifications/{notification.Id}/read", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var isRead = await Persistence.QueryAsync(db =>
            db.Notifications.Where(n => n.Id == notification.Id).Select(n => n.IsRead).SingleAsync());
        Assert.True(isRead);
    }

    /// <summary>
    /// Próba oznaczenia nieistniejącego lub cudzego powiadomienia jako odczytane zwraca 404 Notification.NotFound (ochrona prywatności ADR 0001).
    /// </summary>
    [Fact]
    public async Task MarkNotificationAsRead_OtherUsersOrMissingNotification_Return404()
    {
        // Arrange
        var (_, owner) = await CreateUserClientAsync();
        var (otherClient, _) = await CreateUserClientAsync();
        var ownersNotification = await Data.CreateNotificationAsync(owner.Id, isRead: false);

        // Act
        using var response = await otherClient.PatchAsync($"/api/profile/notifications/{ownersNotification.Id}/read", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Notification.NotFound");
    }

    /// <summary>
    /// Anonimowe oznaczenie powiadomienia jako odczytane zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task MarkNotificationAsRead_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PatchAsync($"/api/profile/notifications/{Guid.NewGuid()}/read", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

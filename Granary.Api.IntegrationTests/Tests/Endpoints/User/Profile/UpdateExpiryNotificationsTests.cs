using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class UpdateExpiryNotificationsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przełączenie ustawienia powiadomień o terminach ważności trwale aktualizuje pole ExpiryNotifications w bazie.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateExpiryNotifications_ValidFlag_Return200(bool enabled)
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync(expiryNotifications: !enabled);

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/notifications-settings", new
        {
            expiryNotifications = enabled
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var persisted = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.ExpiryNotifications).SingleAsync());
        Assert.Equal(enabled, persisted);
    }

    /// <summary>
    /// Anonimowe żądanie zmiany ustawień powiadomień zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UpdateExpiryNotifications_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/notifications-settings", new
        {
            expiryNotifications = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Token JWT wystawiony dla nieistniejącego użytkownika zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateExpiryNotifications_MissingUserAccount_Return404()
    {
        // Arrange
        var ghostJwt = GranaryApiFactory.MintUserJwt(new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "ghost@granary.test",
            UserName = "ghost"
        });
        using var client = Factory.CreateClientWithBearer(ghostJwt);

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/notifications-settings", new
        {
            expiryNotifications = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }
}

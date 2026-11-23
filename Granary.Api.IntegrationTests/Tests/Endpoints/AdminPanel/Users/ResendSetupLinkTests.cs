using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class ResendSetupLinkTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Nieaktywowane konto otrzymuje nowy e-mail z linkiem konfiguracji hasła.
    /// </summary>
    [Fact]
    public async Task ResendSetupLink_UnconfirmedUser_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, pendingUser) = await Data.CreateUserAsync(emailConfirmed: false);

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/resend-setup-link/{pendingUser.Id}", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == pendingUser.Email);
        Assert.Contains("https://app.granary.test/reset-password?", sent.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Niepoprawny format GUID w ścieżce zwraca 400 UserMgmt.InvalidUserId.
    /// </summary>
    [Fact]
    public async Task ResendSetupLink_InvalidUserId_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsync("/api/adminPanel/users/resend-setup-link/not-a-guid", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "UserMgmt.InvalidUserId");
    }

    /// <summary>
    /// Próba wysłania linku dla nieistniejącego użytkownika zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task ResendSetupLink_UnknownUser_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/resend-setup-link/{Guid.NewGuid()}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }

    /// <summary>
    /// Konto już aktywowane (EmailConfirmed = true) zwraca konflikt 409 User.Conflict.
    /// </summary>
    [Fact]
    public async Task ResendSetupLink_AlreadyConfirmedUser_Return409()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, confirmedUser) = await CreateUserClientAsync();

        // Act
        using var response = await adminClient.PostAsync($"/api/adminPanel/users/resend-setup-link/{confirmedUser.Id}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "User.Conflict");
    }

    /// <summary>
    /// Zwykły użytkownik bez uprawnień administratora otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task ResendSetupLink_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsync($"/api/adminPanel/users/resend-setup-link/{Guid.NewGuid()}", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

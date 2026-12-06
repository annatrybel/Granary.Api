using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class SetPasswordTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Użytkownik bez ustawionego hasła (np. po rejestracji przez Google) może ustawić hasło w profilu, co zmienia HasPassword na true i odblokowuje logowanie hasłem.
    /// </summary>
    [Fact]
    public async Task SetPassword_PasswordlessUser_Returns200SetsHasPasswordAndAllowsLogin()
    {
        // Arrange — CreateUserClientAsync tworzy konto z PasswordHash == null (tak jak konto Google OAuth)
        var (client, user) = await CreateUserClientAsync();
        const string newPassword = "GoogleUserPass123!";

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/set-password", new
        {
            newPassword
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var profileResp = await client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);
        var profile = JsonElement.Parse(await profileResp.Content.ReadAsStringAsync());
        Assert.True(profile.GetProperty("hasPassword").GetBoolean());

        using var anonClient = CreateAnonymousClient();
        using var loginResp = await anonClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password = newPassword
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
    }

    /// <summary>
    /// Użytkownik posiadający już ustawione hasło nie może nadpisać go endpointem set-password (400/409 Profile.PasswordAlreadySet).
    /// </summary>
    [Fact]
    public async Task SetPassword_UserAlreadyHavingPassword_ReturnsConflictOrBadRequest()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("ExistingPass123!");
        using var client = CreateClientForUser(user);

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/set-password", new
        {
            newPassword = "AnotherStrongPass123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Profile.PasswordAlreadySet");
    }

    /// <summary>
    /// Anonimowe wywołanie ustawienia hasła zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task SetPassword_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/set-password", new
        {
            newPassword = "StrongPassword123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

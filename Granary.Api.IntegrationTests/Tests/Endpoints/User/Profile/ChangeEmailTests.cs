using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Web;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class ChangeEmailTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Dwuetapowa zmiana adresu e-mail dla konta z hasłem wysyła link potwierdzający na nowy adres, a po potwierdzeniu aktualizuje e-mail i unieważnia stare sesje.
    /// </summary>
    [Fact]
    public async Task ChangeEmail_ValidPasswordAndToken_UpdatesEmailAndRevokesSessions()
    {
        // Arrange
        const string password = "StrongPassword123!";
        var user = await Data.CreatePasswordUserAsync(password);
        using var client = CreateClientForUser(user);
        var activeRefresh = await Data.CreateRefreshTokenAsync(user.Id);
        var newEmail = $"changed-{Guid.NewGuid():N}@granary.test";

        // Verify profile reports HasPassword = true
        using var profileResp = await client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);
        var profileJson = JsonElement.Parse(await profileResp.Content.ReadAsStringAsync());
        Assert.True(profileJson.GetProperty("hasPassword").GetBoolean());

        // Act — Step 1: Request email change
        using var requestResp = await client.PostAsJsonAsync("/api/profile/request-email-change", new
        {
            newEmail,
            currentPassword = password
        });

        // Assert — Step 1: Confirmation email sent to new address, old email still unchanged
        Assert.Equal(HttpStatusCode.OK, requestResp.StatusCode);
        var emailStillOld = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.Email).SingleAsync());
        Assert.Equal(user.Email, emailStillOld);

        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == newEmail);
        var tokenMatch = System.Text.RegularExpressions.Regex.Match(
            sent.HtmlBody,
            @"https://app\.granary\.test/confirm-email-change\?[^""<\s]+");
        Assert.True(tokenMatch.Success, "Expected confirmation URL in email body.");
        var decodedUrl = WebUtility.HtmlDecode(tokenMatch.Value);
        var query = HttpUtility.ParseQueryString(new Uri(decodedUrl).Query);
        var token = query["token"]!;

        // Act — Step 2: Confirm email change anonymously (e.g. from another browser)
        using var anonClient = CreateAnonymousClient();
        using var confirmResp = await anonClient.PostAsJsonAsync("/api/profile/confirm-email-change", new
        {
            userId = user.Id,
            newEmail,
            token
        });

        // Assert — Step 2: Email updated, confirmed, old refresh token revoked
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
        var updatedUser = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => new { u.Email, u.EmailConfirmed }).SingleAsync());
        Assert.Equal(newEmail, updatedUser.Email);
        Assert.True(updatedUser.EmailConfirmed);

        var tokenRevoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == activeRefresh.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(tokenRevoked);
    }

    /// <summary>
    /// Konto bez hasła (np. utworzone wyłącznie przez Google OAuth) zgłasza HasPassword=false i nie może zmienić adresu e-mail (400 Profile.EmailChangeRequiresPassword).
    /// </summary>
    [Fact]
    public async Task RequestEmailChange_GoogleOnlyUserWithoutPassword_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        using var profileResp = await client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);
        var profileJson = JsonElement.Parse(await profileResp.Content.ReadAsStringAsync());
        Assert.False(profileJson.GetProperty("hasPassword").GetBoolean());

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/request-email-change", new
        {
            newEmail = $"new-{Guid.NewGuid():N}@granary.test",
            currentPassword = "AnyPassword123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.EmailChangeRequiresPassword");
        Assert.Empty(Factory.EmailSender.SentEmails);
    }

    /// <summary>
    /// Niepoprawne aktualne hasło odrzuca prośbę o zmianę adresu e-mail kodem 400 Profile.InvalidCurrentPassword.
    /// </summary>
    [Fact]
    public async Task RequestEmailChange_WrongCurrentPassword_Return400()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("CorrectPassword123!");
        using var client = CreateClientForUser(user);

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/request-email-change", new
        {
            newEmail = $"new-{Guid.NewGuid():N}@granary.test",
            currentPassword = "WrongPassword123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.InvalidCurrentPassword");
        Assert.Empty(Factory.EmailSender.SentEmails);
    }

    /// <summary>
    /// Próba zmiany na adres e-mail należący już do innego użytkownika zwraca 409 Auth.UserExists.
    /// </summary>
    [Fact]
    public async Task RequestEmailChange_AlreadyTakenEmail_Return409()
    {
        // Arrange
        const string password = "StrongPassword123!";
        var user = await Data.CreatePasswordUserAsync(password);
        var (_, otherUser) = await CreateUserClientAsync();
        using var client = CreateClientForUser(user);

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/request-email-change", new
        {
            newEmail = otherUser.Email,
            currentPassword = password
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Auth.UserExists");
    }

    /// <summary>
    /// Niepoprawny token potwierdzający zmianę adresu e-mail zwraca 400 Profile.EmailChangeFailed nawet gdy docelowy e-mail należy już do innego konta (brak enumeracji).
    /// </summary>
    [Fact]
    public async Task ConfirmEmailChange_InvalidTokenEvenWithExistingEmail_Return400()
    {
        // Arrange
        var user = await Data.CreatePasswordUserAsync("StrongPassword123!");
        var (_, existingOtherUser) = await CreateUserClientAsync();
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/confirm-email-change", new
        {
            userId = user.Id,
            newEmail = existingOtherUser.Email,
            token = "forged-token"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.EmailChangeFailed");
    }

    /// <summary>
    /// Gdy UserName użytkownika było równe jego staremu adresowi e-mail (np. konto utworzone przez Google z dodanym hasłem), potwierdzenie zmiany e-maila aktualizuje również UserName.
    /// </summary>
    [Fact]
    public async Task ConfirmEmailChange_WhenUserNameEqualsOldEmail_UpdatesUserNameAsWell()
    {
        // Arrange
        const string password = "StrongPassword123!";
        var oldEmail = $"google-like-{Guid.NewGuid():N}@granary.test";
        var newEmail = $"google-new-{Guid.NewGuid():N}@granary.test";
        var user = await Data.CreatePasswordUserAsync(password, email: oldEmail, userName: oldEmail);
        using var client = CreateClientForUser(user);

        using var requestResp = await client.PostAsJsonAsync("/api/profile/request-email-change", new
        {
            newEmail,
            currentPassword = password
        });
        Assert.Equal(HttpStatusCode.OK, requestResp.StatusCode);

        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == newEmail);
        var tokenMatch = System.Text.RegularExpressions.Regex.Match(
            sent.HtmlBody,
            @"https://app\.granary\.test/confirm-email-change\?[^""<\s]+");
        var query = HttpUtility.ParseQueryString(new Uri(WebUtility.HtmlDecode(tokenMatch.Value)).Query);
        var token = query["token"]!;

        using var anonClient = CreateAnonymousClient();

        // Act
        using var confirmResp = await anonClient.PostAsJsonAsync("/api/profile/confirm-email-change", new
        {
            userId = user.Id,
            newEmail,
            token
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
        var updated = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => new { u.Email, u.UserName }).SingleAsync());
        Assert.Equal(newEmail, updated.Email);
        Assert.Equal(newEmail, updated.UserName);
    }
}

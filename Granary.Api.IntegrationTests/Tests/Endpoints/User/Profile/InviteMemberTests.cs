using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class InviteMemberTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Zaproszenie istniejącego użytkownika wysyła wiadomość z linkiem /join/{inviterId}.
    /// </summary>
    [Fact]
    public async Task InviteMember_ExistingRecipient_Return200()
    {
        // Arrange
        var (inviterClient, inviter) = await CreateUserClientAsync();
        var (_, existingRecipient) = await CreateUserClientAsync();

        // Act
        using var response = await inviterClient.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = existingRecipient.Email,
            pantryName = "Domowa Spiżarnia"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == existingRecipient.Email);
        Assert.Contains($"https://app.granary.test/join/{inviter.Id}", sent.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Znaki nowej linii (CR/LF) w nazwie spiżarni są usuwane z tematu wiadomości zaproszenia.
    /// </summary>
    [Fact]
    public async Task InviteMember_CrLfInPantryName_Return200()
    {
        // Arrange
        var (inviterClient, _) = await CreateUserClientAsync();
        var targetEmail = $"invite-crlf-{Guid.NewGuid():N}@granary.test";

        // Act
        using var response = await inviterClient.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = targetEmail,
            pantryName = "Spiżarnia\r\nBcc: leak@evil.test"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == targetEmail);
        Assert.DoesNotContain("\r", sent.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", sent.Subject, StringComparison.Ordinal);
    }

    /// <summary>
    /// Zaproszenie niezarejestrowanego adresu e-mail również wysyła wiadomość z linkiem zaproszenia.
    /// </summary>
    [Fact]
    public async Task InviteMember_NewEmailRecipient_Return200()
    {
        // Arrange
        var (inviterClient, inviter) = await CreateUserClientAsync();
        var newEmail = $"new-friend-{Guid.NewGuid():N}@granary.test";

        // Act
        using var response = await inviterClient.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = newEmail,
            pantryName = "Domowa Spiżarnia"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == newEmail);
        Assert.Contains($"https://app.granary.test/join/{inviter.Id}", sent.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Brak wymaganego adresu e-mail odbiorcy w żądaniu zwraca błąd walidacji 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task InviteMember_MissingRecipientEmail_Return400()
    {
        // Arrange
        var (inviterClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await inviterClient.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = (string?)null,
            pantryName = "Domowa Spiżarnia"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "RecipientEmail");
    }

    /// <summary>
    /// Anonimowe wysłanie zaproszenia do spiżarni zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task InviteMember_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = "friend@granary.test",
            pantryName = "Domowa Spiżarnia"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Token JWT nieistniejącego nadawcy zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task InviteMember_MissingInviterAccount_Return404()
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
        using var response = await client.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = "friend@granary.test",
            pantryName = "Domowa Spiżarnia"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }
}

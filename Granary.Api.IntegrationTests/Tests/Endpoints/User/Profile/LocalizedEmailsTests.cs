using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class LocalizedEmailsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Reset hasła wybiera szablon HTML oraz temat wiadomości zgodnie z preferowanym językiem odbiorcy (User.Language).
    /// </summary>
    [Fact]
    public async Task ForgotPassword_SelectsLocalizedTemplateAndSubject_ByUserLanguage()
    {
        // Arrange
        var (_, enUser) = await CreateUserClientAsync(language: "en");
        var (_, plUser) = await CreateUserClientAsync(language: "pl");
        using var anonClient = CreateAnonymousClient();

        // Act
        using var enResp = await anonClient.PostAsJsonAsync("/api/authentication/forgot-password", new { email = enUser.Email });
        using var plResp = await anonClient.PostAsJsonAsync("/api/authentication/forgot-password", new { email = plUser.Email });

        // Assert
        Assert.Equal(HttpStatusCode.OK, enResp.StatusCode);
        Assert.Equal(HttpStatusCode.OK, plResp.StatusCode);

        var enMail = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == enUser.Email);
        Assert.Equal("Password reset – Granary", enMail.Subject);
        Assert.Contains("lang=\"en\"", enMail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Reset my password", enMail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("/icons/icon-192.png", enMail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Granary", enMail.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Smart Pantry", enMail.HtmlBody, StringComparison.OrdinalIgnoreCase);

        var plMail = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == plUser.Email);
        Assert.Equal("Reset hasła – Granary", plMail.Subject);
        Assert.Contains("lang=\"pl\"", plMail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Zresetuj moje hasło", plMail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("/icons/icon-192.png", plMail.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Smart Pantry", plMail.HtmlBody, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Rejestracja z nagłówkiem Accept-Language: en wysyła angielski e-mail aktywacyjny i zapisuje język użytkownika.
    /// </summary>
    [Fact]
    public async Task Register_WithEnglishAcceptLanguage_SendsEnglishActivationEmail()
    {
        // Arrange
        using var anonClient = CreateAnonymousClient();
        var email = $"en-reg-{Guid.NewGuid():N}@granary.test";
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/authentication/register")
        {
            Content = JsonContent.Create(new { email })
        };
        req.Headers.AcceptLanguage.ParseAdd("en-US,en;q=0.9");

        // Act
        using var response = await anonClient.SendAsync(req);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == email);
        Assert.Equal("Activate your account – Granary", sent.Subject);
        Assert.Contains("Set password and activate account", sent.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("/icons/icon-192.png", sent.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Smart Pantry", sent.HtmlBody, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Zaproszenie do wspólnej spiżarni używa języka odbiorcy, gdy odbiorca ma już konto.
    /// </summary>
    [Fact]
    public async Task InviteMember_ExistingEnglishRecipient_SendsEnglishInvitation()
    {
        // Arrange
        var (plInviterClient, _) = await CreateUserClientAsync(language: "pl");
        var (_, enRecipient) = await CreateUserClientAsync(language: "en");

        // Act
        using var response = await plInviterClient.PostAsJsonAsync("/api/profile/invite-member", new
        {
            recipientEmail = enRecipient.Email,
            pantryName = "Kitchen"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == enRecipient.Email);
        Assert.Contains("invited you to the shared pantry 'Kitchen'", sent.Subject, StringComparison.Ordinal);
        Assert.Contains("Join pantry", sent.HtmlBody, StringComparison.Ordinal);
    }
}

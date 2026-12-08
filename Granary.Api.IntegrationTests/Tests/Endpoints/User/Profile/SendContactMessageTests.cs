using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class SendContactMessageTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poprawna wiadomość kontaktowa wysyła zgłoszenie na adres administratora oraz potwierdzenie wyłącznie na zweryfikowany adres konta wywołującego.
    /// </summary>
    [Fact]
    public async Task SendContactMessage_ValidPayload_Return200()
    {
        // Arrange
        var emailFake = new FakeEmailSender();
        await using var configuredFactory = Factory.WithSettings(
            new Dictionary<string, string?>
            {
                ["EmailConfiguration:AdminEmail"] = "support@granary.test",
                ["EmailConfiguration:From"] = "noreply@granary.test"
            },
            services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emailFake);
            });
        var (_, user) = await CreateUserClientAsync();
        using var client = CreateClientForUser(user, "User", configuredFactory);

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/contact", new
        {
            name = "Jan Kowalski",
            email = "thirdparty-victim@external.test",
            subject = "Pytanie o spiżarnię\r\nBcc: leak@evil.test",
            message = "Czy można eksportować listę zakupów?"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var adminMail = Assert.Single(emailFake.SentEmails, m => m.To == "support@granary.test");
        Assert.DoesNotContain("\r", adminMail.Subject, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", adminMail.Subject, StringComparison.Ordinal);
        Assert.Contains(emailFake.SentEmails, m => m.To == user.Email);
        var confirmationMail = Assert.Single(emailFake.SentEmails, m => m.To == user.Email);
        Assert.Contains("Dziękujemy za kontakt!", confirmationMail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Jan Kowalski", confirmationMail.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain(emailFake.SentEmails, m => m.To == "thirdparty-victim@external.test");
    }

    /// <summary>
    /// Potwierdzenie wiadomości kontaktowej korzysta ze zlokalizowanego szablonu HTML zgodnie z językiem użytkownika.
    /// </summary>
    [Fact]
    public async Task SendContactMessage_EnglishUser_UsesEnglishConfirmationTemplate()
    {
        // Arrange
        var emailFake = new FakeEmailSender();
        await using var configuredFactory = Factory.WithSettings(
            new Dictionary<string, string?>
            {
                ["EmailConfiguration:AdminEmail"] = "support@granary.test",
                ["EmailConfiguration:From"] = "noreply@granary.test"
            },
            services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emailFake);
            });
        var (_, user) = await CreateUserClientAsync(language: "en");
        using var client = CreateClientForUser(user, "User", configuredFactory);

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/contact", new
        {
            name = "Jane Doe",
            email = user.Email,
            subject = "Pantry help",
            message = "Need assistance."
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var confirmationMail = Assert.Single(emailFake.SentEmails, m => m.To == user.Email);
        Assert.Equal("We received your message – Granary", confirmationMail.Subject);
        Assert.Contains("Thank you for contacting us!", confirmationMail.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("Jane Doe", confirmationMail.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Pusta treść lub błędny adres e-mail w formularzu kontaktowym zwraca 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task SendContactMessage_EmptyMessageOrInvalidEmail_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/contact", new
        {
            email = "not-an-email",
            message = ""
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response);
    }

    /// <summary>
    /// Anonimowe wysłanie formularza kontaktowego zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task SendContactMessage_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/profile/contact", new
        {
            email = "jan@granary.test",
            message = "Cześć!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

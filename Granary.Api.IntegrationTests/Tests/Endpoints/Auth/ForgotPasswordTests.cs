using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class ForgotPasswordTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Dla istniejącego użytkownika i zaufanego originu wysyłany jest e-mail z linkiem resetu hasła wskazującym na ten origin.
    /// </summary>
    [Fact]
    public async Task ForgotPassword_ExistingUserAllowedOrigin_Return200()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/forgot-password", new
        {
            email = user.Email,
            frontendOrigin = "https://admin.granary.test/login"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == user.Email);
        Assert.Contains("https://admin.granary.test/reset-password?", sent.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("24 godziny", sent.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Dla nieaktywowanego konta żądanie resetu hasła wysyła wiadomość aktywacyjną z linkiem ustawienia hasła.
    /// </summary>
    [Fact]
    public async Task ForgotPassword_UnconfirmedUser_SendsActivationEmailAndReturn200()
    {
        // Arrange
        var (_, user) = await Data.CreateUserAsync(emailConfirmed: false);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/forgot-password", new
        {
            email = user.Email,
            frontendOrigin = "https://app.granary.test"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == user.Email);
        Assert.Contains("Aktywuj swoje konto", sent.Subject, StringComparison.Ordinal);
        Assert.Contains("https://app.granary.test/reset-password?", sent.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Nieznany adres e-mail zwraca 200 OK bez wysyłania wiadomości (ochrona przed enumeracją kont).
    /// </summary>
    [Fact]
    public async Task ForgotPassword_UnknownEmail_Return200()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/forgot-password", new
        {
            email = $"missing-{Guid.NewGuid():N}@granary.test",
            frontendOrigin = "https://app.granary.test"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(Factory.EmailSender.SentEmails);
    }

    /// <summary>
    /// Niedozwolony adres FrontendOrigin zostaje odrzucony kodem 400 Auth.DisallowedOrigin bez wysyłki e-maila.
    /// </summary>
    [Fact]
    public async Task ForgotPassword_DisallowedOrigin_Return400()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/forgot-password", new
        {
            email = user.Email,
            frontendOrigin = "https://evil.example.com"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.DisallowedOrigin");
        Assert.Empty(Factory.EmailSender.SentEmails);
    }

    /// <summary>
    /// Niepoprawny format adresu e-mail zwraca błąd walidacji modelu 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task ForgotPassword_InvalidEmail_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/forgot-password", new
        {
            email = "invalid-email",
            frontendOrigin = "https://app.granary.test"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Email");
    }
}

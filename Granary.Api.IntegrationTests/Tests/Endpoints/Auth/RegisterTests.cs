using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class RegisterTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Rejestracja nowego adresu e-mail powinna utworzyć nieaktywne konto w roli User oraz wysłać wiadomość aktywacyjną.
    /// </summary>
    [Fact]
    public async Task Register_NewEmail_Return200()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var email = $"reg-{suffix}@granary.test";

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/register", new
        {
            email,
            username = $"user_{suffix}"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var createdUser = await Persistence.QueryAsync(db =>
            db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email));
        Assert.NotNull(createdUser);
        TrackUser(createdUser.Id);
        Assert.False(createdUser.EmailConfirmed);

        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == email);
        Assert.Contains("https://app.granary.test/reset-password?", sent.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Dla istniejącego już potwierdzonego konta endpoint stosuje Silent Flow: zwraca 200 OK bez wysyłania e-maila.
    /// </summary>
    [Fact]
    public async Task Register_ExistingConfirmedEmail_Return200()
    {
        // Arrange
        var (_, existingUser) = await CreateUserClientAsync();
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/register", new
        {
            email = existingUser.Email
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(Factory.EmailSender.SentEmails);
    }

    /// <summary>
    /// Ponowna rejestracja nieaktywnego konta wysyła ponownie link aktywacyjny i zwraca 200 OK.
    /// </summary>
    [Fact]
    public async Task Register_ExistingUnconfirmedEmail_Return200()
    {
        // Arrange
        var (_, unconfirmedUser) = await Data.CreateUserAsync(emailConfirmed: false);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/register", new
        {
            email = unconfirmedUser.Email
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(Factory.EmailSender.SentEmails, m => m.To == unconfirmedUser.Email);
    }

    /// <summary>
    /// Nieprawidłowy format adresu e-mail zostaje odrzucony walidacją modelu z kodem 400 ProblemDetails.
    /// </summary>
    [Fact]
    public async Task Register_InvalidEmailFormat_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/register", new
        {
            email = "not-an-email"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response, "Email");
    }
}

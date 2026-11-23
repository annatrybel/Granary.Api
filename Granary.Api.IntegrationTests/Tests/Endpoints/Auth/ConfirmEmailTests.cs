using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Auth;

public sealed class ConfirmEmailTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poprawny token potwierdzenia adresu e-mail aktywuje konto w bazie danych.
    /// </summary>
    [Fact]
    public async Task ConfirmEmail_ValidToken_Return200()
    {
        // Arrange
        var (_, user) = await Data.CreateUserAsync(emailConfirmed: false);
        string token;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var trackedUser = await userManager.FindByIdAsync(user.Id.ToString());
            token = await userManager.GenerateEmailConfirmationTokenAsync(trackedUser!);
        }

        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/confirm-email", new
        {
            email = user.Email,
            token
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var confirmed = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.EmailConfirmed).FirstAsync());
        Assert.True(confirmed);
    }

    /// <summary>
    /// Niepoprawny lub sfałszowany token aktywacyjny powinien zwrócić 400 Auth.InvalidActivationToken.
    /// </summary>
    [Fact]
    public async Task ConfirmEmail_InvalidToken_Return400()
    {
        // Arrange
        var (_, user) = await Data.CreateUserAsync(emailConfirmed: false);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/confirm-email", new
        {
            email = user.Email,
            token = "invalid-token"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.InvalidActivationToken");
    }

    /// <summary>
    /// Nieistniejący adres e-mail z poprawnym formatem zwraca 400 Auth.InvalidActivationLink.
    /// </summary>
    [Fact]
    public async Task ConfirmEmail_UnknownEmail_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/confirm-email", new
        {
            email = $"missing-{Guid.NewGuid():N}@granary.test",
            token = "some-token"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.InvalidActivationLink");
    }

    /// <summary>
    /// Puste parametry e-mail lub token zostają odrzucone walidacją modelu z kodem 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task ConfirmEmail_BlankParameters_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/confirm-email", new
        {
            email = "   ",
            token = ""
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response);
    }
}

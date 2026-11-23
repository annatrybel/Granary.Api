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

public sealed class ResetPasswordTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poprawny token resetu ustawia nowe hasło, aktualizuje opcjonalny login i automatycznie potwierdza adres e-mail.
    /// </summary>
    [Fact]
    public async Task ResetPassword_ValidTokenAndUsername_Return200()
    {
        // Arrange
        var (_, user) = await Data.CreateUserAsync(emailConfirmed: false);
        var token = await GeneratePasswordResetTokenAsync(user.Id);
        var updatedUsername = $"renamed_{Guid.NewGuid():N}"[..16];
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/reset-password", new
        {
            email = user.Email,
            token,
            newPassword = "StrongPassword123!",
            username = updatedUsername
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var persisted = await Persistence.QueryAsync(db =>
            db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id));
        Assert.True(persisted.EmailConfirmed);
        Assert.Equal(updatedUsername, persisted.UserName);
        Assert.False(string.IsNullOrWhiteSpace(persisted.PasswordHash));
    }

    /// <summary>
    /// Niepoprawny token resetu hasła zwraca 400 Auth.PasswordResetFailed.
    /// </summary>
    [Fact]
    public async Task ResetPassword_InvalidToken_Return400()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/reset-password", new
        {
            email = user.Email,
            token = "tampered-reset-token",
            newPassword = "StrongPassword123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.PasswordResetFailed");
    }

    /// <summary>
    /// Próba resetu hasła dla nieistniejącego adresu e-mail kończy się błędem 400 Request.BadRequest.
    /// </summary>
    [Fact]
    public async Task ResetPassword_UnknownEmail_Return400()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/reset-password", new
        {
            email = $"missing-{Guid.NewGuid():N}@granary.test",
            token = "some-token",
            newPassword = "StrongPassword123!"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Request.BadRequest");
    }

    /// <summary>
    /// Wybranie loginu zajętego przez innego użytkownika (bez rozróżniania wielkości liter) zwraca 409 Auth.UsernameTaken.
    /// </summary>
    [Fact]
    public async Task ResetPassword_DuplicateUsername_Return409()
    {
        // Arrange
        var (_, otherUser) = await CreateUserClientAsync();
        var (_, targetUser) = await Data.CreateUserAsync(emailConfirmed: false);
        var token = await GeneratePasswordResetTokenAsync(targetUser.Id);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/reset-password", new
        {
            email = targetUser.Email,
            token,
            newPassword = "StrongPassword123!",
            username = otherUser.UserName!.ToUpperInvariant()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Auth.UsernameTaken");
    }

    /// <summary>
    /// Poprawny reset hasła unieważnia wszystkie aktywne tokeny odświeżania i rotuje SecurityStamp konta.
    /// </summary>
    [Fact]
    public async Task ResetPassword_RevokesActiveRefreshTokensAndRotatesStamp_Return200()
    {
        // Arrange
        var (_, user) = await Data.CreateUserAsync(emailConfirmed: true);
        var originalStamp = user.SecurityStamp;
        var activeToken = await Data.CreateRefreshTokenAsync(user.Id);
        var token = await GeneratePasswordResetTokenAsync(user.Id);
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsJsonAsync("/api/authentication/reset-password", new
        {
            email = user.Email,
            token,
            newPassword = "NewStrongPassword123!"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var isRevoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == activeToken.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(isRevoked);

        var updatedStamp = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.SecurityStamp).SingleAsync());
        Assert.NotEqual(originalStamp, updatedStamp);
    }

    private async Task<string> GeneratePasswordResetTokenAsync(Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        return await userManager.GeneratePasswordResetTokenAsync(user!);
    }
}

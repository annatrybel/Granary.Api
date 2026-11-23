using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class UpdateUserTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Aktualizacja użytkownika atomowo zmienia nazwę, e-mail oraz przypisaną rolę Identity.
    /// </summary>
    [Fact]
    public async Task UpdateUser_ValidFieldsAndRoleSwap_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, targetUser) = await CreateUserClientAsync();
        var adminRoleId = await Data.GetRoleIdAsync("Administrator");
        var newName = $"upd_{Guid.NewGuid():N}"[..14];
        var newEmail = $"upd-{Guid.NewGuid():N}@granary.test";

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = targetUser.Id.ToString(),
            userName = newName,
            email = newEmail,
            roleId = adminRoleId.ToString()
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var scope = Factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var reloaded = await userManager.FindByIdAsync(targetUser.Id.ToString());
        Assert.NotNull(reloaded);
        Assert.Equal(newName, reloaded.UserName);
        Assert.Equal(newEmail, reloaded.Email);
        Assert.True(await userManager.IsInRoleAsync(reloaded, "Administrator"));
    }

    /// <summary>
    /// Niepoprawny identyfikator roli przy edycji użytkownika zwraca 400 UserMgmt.InvalidRoleId.
    /// </summary>
    [Fact]
    public async Task UpdateUser_InvalidRoleId_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, targetUser) = await CreateUserClientAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = targetUser.Id.ToString(),
            userName = targetUser.UserName,
            email = targetUser.Email,
            roleId = "bad-role-guid"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "UserMgmt.InvalidRoleId");
    }

    /// <summary>
    /// Próba aktualizacji nieistniejącego użytkownika zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateUser_MissingUser_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = Guid.NewGuid().ToString(),
            userName = "ghost",
            email = "ghost@granary.test",
            roleId = userRoleId.ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }

    /// <summary>
    /// Zmiana adresu e-mail na adres należący do innego użytkownika zwraca 409 Auth.UserExists.
    /// </summary>
    [Fact]
    public async Task UpdateUser_DuplicateEmail_Return409()
    {
        // Arrange
        var (adminClient, otherUser) = await CreateAdminClientAsync();
        var (_, targetUser) = await CreateUserClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = targetUser.Id.ToString(),
            userName = targetUser.UserName,
            email = otherUser.Email,
            roleId = userRoleId.ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Auth.UserExists");
    }

    /// <summary>
    /// Zwykły użytkownik próbujący zaktualizować konto w panelu admina otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task UpdateUser_UserRole_Return403()
    {
        // Arrange
        var (userClient, targetUser) = await CreateUserClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await userClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = targetUser.Id.ToString(),
            userName = "hacked",
            email = targetUser.Email,
            roleId = userRoleId.ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }

    /// <summary>
    /// Zmiana roli użytkownika (np. degradacja Administratora do Usera) unieważnia aktywne RefreshTokeny i rotuje SecurityStamp.
    /// </summary>
    [Fact]
    public async Task UpdateUser_RoleDemotion_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, targetAdmin) = await CreateAdminClientAsync();
        var originalStamp = targetAdmin.SecurityStamp;
        var activeToken = await Data.CreateRefreshTokenAsync(targetAdmin.Id);
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = targetAdmin.Id.ToString(),
            userName = targetAdmin.UserName,
            email = targetAdmin.Email,
            roleId = userRoleId.ToString()
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var isRevoked = await Persistence.QueryAsync(db =>
            db.RefreshTokens.Where(t => t.Id == activeToken.Row.Id).Select(t => t.IsRevoked).SingleAsync());
        Assert.True(isRevoked);

        var updatedStamp = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == targetAdmin.Id).Select(u => u.SecurityStamp).SingleAsync());
        Assert.NotEqual(originalStamp, updatedStamp);
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class AuthSessionRevocationE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Wylogowanie, reset hasła oraz zmiana roli administratora natychmiast unieważniają dotychczasowy Access Token (401) i Refresh Token (400).
    /// </summary>
    [Fact]
    public async Task SessionRevocation_LogoutPasswordResetAndRoleDemotion_ImmediatelyInvalidateJwtAndRefreshToken()
    {
        // Arrange — 1. Logout flow via real HTTP login
        const string password = "StrongPassword123!";
        var user = await Data.CreatePasswordUserAsync(password, role: "User");
        using var loginClient = CreateAnonymousClient();
        using var loginResp = await loginClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        using var loginJson = JsonDocument.Parse(await loginResp.Content.ReadAsStringAsync());
        var accessToken1 = loginJson.RootElement.GetProperty("token").GetString()!;
        var refreshToken1 = loginJson.RootElement.GetProperty("refreshToken").GetString()!;

        using var authedClient1 = CreateAnonymousClient();
        authedClient1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken1);
        using var profileBeforeLogout = await authedClient1.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.OK, profileBeforeLogout.StatusCode);

        // Act — Logout
        using var logoutResp = await authedClient1.PostAsync("/api/authentication/logout", content: null);
        Assert.Equal(HttpStatusCode.OK, logoutResp.StatusCode);

        // Assert — Pre-logout JWT -> 401, pre-logout RefreshToken -> 400
        using var profileAfterLogout = await authedClient1.GetAsync("/api/profile/me");
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            profileAfterLogout,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");

        using var refreshAfterLogout = await loginClient.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = refreshToken1
        });
        using var __ = await ProblemDetailsAssert.ReadAndAssertAsync(
            refreshAfterLogout,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenReused");

        // Arrange — 2. Password reset flow via real HTTP login
        using var loginResp2 = await loginClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password
        });
        Assert.Equal(HttpStatusCode.OK, loginResp2.StatusCode);
        using var loginJson2 = JsonDocument.Parse(await loginResp2.Content.ReadAsStringAsync());
        var accessToken2 = loginJson2.RootElement.GetProperty("token").GetString()!;
        var refreshToken2 = loginJson2.RootElement.GetProperty("refreshToken").GetString()!;

        string resetToken;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<Granary.Api.Models.DatabaseModels.ApplicationUser>>();
            var reloaded = await userManager.FindByIdAsync(user.Id.ToString());
            resetToken = await userManager.GeneratePasswordResetTokenAsync(reloaded!);
        }

        // Act — Reset password
        using var resetResp = await loginClient.PostAsJsonAsync("/api/authentication/reset-password", new
        {
            email = user.Email,
            token = resetToken,
            newPassword = "NewStrongPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

        // Assert — Pre-reset JWT -> 401, pre-reset RefreshToken -> 400
        using var authedClient2 = CreateAnonymousClient();
        authedClient2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken2);
        using var profileAfterReset = await authedClient2.GetAsync("/api/profile/me");
        using var ___ = await ProblemDetailsAssert.ReadAndAssertAsync(
            profileAfterReset,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");

        using var refreshAfterReset = await loginClient.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = refreshToken2
        });
        using var ____ = await ProblemDetailsAssert.ReadAndAssertAsync(
            refreshAfterReset,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenReused");

        // Arrange — 3. Admin role demotion flow via real HTTP admin-login
        var demotedAdmin = await Data.CreatePasswordUserAsync(password, role: "Administrator");
        using var adminLoginResp = await loginClient.PostAsJsonAsync("/api/authentication/admin-login", new
        {
            identifier = demotedAdmin.Email,
            password
        });
        Assert.Equal(HttpStatusCode.OK, adminLoginResp.StatusCode);
        using var adminLoginJson = JsonDocument.Parse(await adminLoginResp.Content.ReadAsStringAsync());
        var adminJwt = adminLoginJson.RootElement.GetProperty("token").GetString()!;
        var adminRefresh = adminLoginJson.RootElement.GetProperty("refreshToken").GetString()!;

        var (superAdminClient, _) = await CreateAdminClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act — Demote Administrator -> User
        using var demoteResp = await superAdminClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = demotedAdmin.Id.ToString(),
            userName = demotedAdmin.UserName,
            email = demotedAdmin.Email,
            roleId = userRoleId.ToString()
        });
        Assert.Equal(HttpStatusCode.OK, demoteResp.StatusCode);

        // Assert — Pre-demotion admin JWT -> 401, pre-demotion RefreshToken -> 400
        using var staleAdminClient = CreateAnonymousClient();
        staleAdminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt);
        using var adminCallAfterDemotion = await staleAdminClient.GetAsync("/api/admin/categories");
        using var _____ = await ProblemDetailsAssert.ReadAndAssertAsync(
            adminCallAfterDemotion,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");

        using var refreshAfterDemotion = await loginClient.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = adminRefresh
        });
        using var ______ = await ProblemDetailsAssert.ReadAndAssertAsync(
            refreshAfterDemotion,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenReused");
    }
}

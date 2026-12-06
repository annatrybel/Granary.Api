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
    /// Odwołanie tokenu na jednym urządzeniu unieważnia wskazany Refresh Token, natomiast reset hasła i degradacja roli administratora natychmiast unieważniają dotychczasowy Access Token (401) i wszystkie Refresh Tokeny (400).
    /// </summary>
    [Fact]
    public async Task SessionRevocation_RevokeTokenPasswordResetAndRoleDemotion_InvalidateExpectedTokens()
    {
        // Arrange — 1. Single-device logout via revoke-token (second device remains active)
        const string password = "StrongPassword123!";
        var user = await Data.CreatePasswordUserAsync(password, role: "User");
        using var loginClient = CreateAnonymousClient();
        using var device1LoginResp = await loginClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password
        });
        Assert.Equal(HttpStatusCode.OK, device1LoginResp.StatusCode);
        using var device1Json = JsonDocument.Parse(await device1LoginResp.Content.ReadAsStringAsync());
        var device1Refresh = device1Json.RootElement.GetProperty("refreshToken").GetString()!;

        using var device2LoginResp = await loginClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password
        });
        Assert.Equal(HttpStatusCode.OK, device2LoginResp.StatusCode);
        using var device2Json = JsonDocument.Parse(await device2LoginResp.Content.ReadAsStringAsync());
        var device2Access = device2Json.RootElement.GetProperty("token").GetString()!;
        var device2Refresh = device2Json.RootElement.GetProperty("refreshToken").GetString()!;

        // Act — Revoke device 1 refresh token
        using var revokeResp = await loginClient.PostAsJsonAsync("/api/authentication/revoke-token", new
        {
            refreshToken = device1Refresh
        });

        // Assert — Device 2 stays authorized; refreshing device 2 succeeds; reusing device 1 token triggers reuse detection
        Assert.Equal(HttpStatusCode.OK, revokeResp.StatusCode);

        using var device2Client = CreateAnonymousClient();
        device2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", device2Access);
        using var device2Profile = await device2Client.GetAsync("/api/profile/me");
        Assert.Equal(HttpStatusCode.OK, device2Profile.StatusCode);

        using var device2RefreshResp = await loginClient.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = device2Refresh
        });
        Assert.Equal(HttpStatusCode.OK, device2RefreshResp.StatusCode);

        using var revokedRefreshResp = await loginClient.PostAsJsonAsync("/api/authentication/refresh-token", new
        {
            refreshToken = device1Refresh
        });
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            revokedRefreshResp,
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

    /// <summary>
    /// Przepływ E2E wykrycia kradzieży / ponownego użycia Refresh Tokena (Reuse Detection): unieważnia nie tylko pozostałe Refresh Tokeny, ale natychmiast odcina również aktywny Access Token JWT na drugim urządzeniu (401).
    /// </summary>
    [Fact]
    public async Task RefreshTokenReuseDetection_RevokesAllRefreshTokensAndInvalidatesActiveAccessTokens()
    {
        // Arrange
        const string password = "StrongPassword123!";
        var user = await Data.CreatePasswordUserAsync(password, role: "User");
        using var anonClient = CreateAnonymousClient();

        using var device1Login = await anonClient.PostAsJsonAsync("/api/authentication/login", new { identifier = user.Email, password });
        Assert.Equal(HttpStatusCode.OK, device1Login.StatusCode);
        using var d1Json = JsonDocument.Parse(await device1Login.Content.ReadAsStringAsync());
        var d1RefreshOriginal = d1Json.RootElement.GetProperty("refreshToken").GetString()!;

        using var device2Login = await anonClient.PostAsJsonAsync("/api/authentication/login", new { identifier = user.Email, password });
        Assert.Equal(HttpStatusCode.OK, device2Login.StatusCode);
        using var d2Json = JsonDocument.Parse(await device2Login.Content.ReadAsStringAsync());
        var d2Access = d2Json.RootElement.GetProperty("token").GetString()!;
        var d2Refresh = d2Json.RootElement.GetProperty("refreshToken").GetString()!;

        // Rotate device 1 legitimately
        using var rotateResp = await anonClient.PostAsJsonAsync("/api/authentication/refresh-token", new { refreshToken = d1RefreshOriginal });
        Assert.Equal(HttpStatusCode.OK, rotateResp.StatusCode);

        // Act — Replay revoked original token from device 1
        using var replayResp = await anonClient.PostAsJsonAsync("/api/authentication/refresh-token", new { refreshToken = d1RefreshOriginal });

        // Assert — Reuse detected, device 2 refresh token revoked, AND device 2 active JWT immediately rejected with 401
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            replayResp,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenReused");

        using var d2RefreshAfterReplay = await anonClient.PostAsJsonAsync("/api/authentication/refresh-token", new { refreshToken = d2Refresh });
        using var __ = await ProblemDetailsAssert.ReadAndAssertAsync(
            d2RefreshAfterReplay,
            HttpStatusCode.BadRequest,
            "Auth.RefreshTokenReused");

        using var d2Client = CreateAnonymousClient();
        d2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", d2Access);
        using var d2ProfileAfterReplay = await d2Client.GetAsync("/api/profile/me");
        using var ___ = await ProblemDetailsAssert.ReadAndAssertAsync(
            d2ProfileAfterReplay,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

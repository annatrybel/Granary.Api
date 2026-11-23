using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class AdminUsersCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl administracyjny użytkownika po HTTP: odczyt ról, utworzenie konta, odczyt szczegółów, ponowne wysłanie linku, edycja z zamianą roli oraz blokada i odblokowanie.
    /// </summary>
    [Fact]
    public async Task AdminUsers_FullHttpLifecycle_CreatesUpdatesLocksAndUnlocksUser()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..10];
        var email = $"lifecycle-usr-{uniqueSuffix}@granary.test";

        // Act & Assert
        using var rolesResp = await adminClient.GetAsync("/api/adminPanel/users/roles");
        Assert.Equal(HttpStatusCode.OK, rolesResp.StatusCode);
        var roles = JsonElement.Parse(await rolesResp.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var userRoleId = roles.First(r => r.GetProperty("name").GetString() == "User").GetProperty("id").GetString()!;
        var adminRoleId = roles.First(r => r.GetProperty("name").GetString() == "Administrator").GetProperty("id").GetString()!;

        using var createResp = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email,
            userName = $"lc_{uniqueSuffix}",
            roleId = userRoleId
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var createdUserId = Guid.Parse(JsonElement.Parse(await createResp.Content.ReadAsStringAsync()).GetProperty("userId").GetString()!);
        TrackUser(createdUserId);

        using var getByIdResp = await adminClient.GetAsync($"/api/adminPanel/users/get-user-by-id?userId={createdUserId}");
        Assert.Equal(HttpStatusCode.OK, getByIdResp.StatusCode);
        Assert.Equal("User", JsonElement.Parse(await getByIdResp.Content.ReadAsStringAsync()).GetProperty("roleName").GetString());

        using var listResp = await adminClient.GetAsync($"/api/adminPanel/users/get-all-users?search={Uri.EscapeDataString(email)}");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        Assert.Single(JsonElement.Parse(await listResp.Content.ReadAsStringAsync()).GetProperty("items").EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/adminPanel/users/resend-setup-link/{createdUserId}", null)).StatusCode);
        Assert.Equal(2, Factory.EmailSender.SentEmails.Count(m => m.To == email));

        var updatedName = $"lc_adm_{uniqueSuffix}";
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync("/api/adminPanel/users/update-user", new
        {
            userId = createdUserId.ToString(),
            userName = updatedName,
            email,
            roleId = adminRoleId
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/adminPanel/users/lock-user/{createdUserId}", null)).StatusCode);
        using (var lockedResp = await adminClient.GetAsync($"/api/adminPanel/users/get-user-by-id?userId={createdUserId}"))
        {
            var lockedJson = JsonElement.Parse(await lockedResp.Content.ReadAsStringAsync());
            Assert.True(lockedJson.GetProperty("isLocked").GetBoolean());
            Assert.Equal("Administrator", lockedJson.GetProperty("roleName").GetString());
            Assert.Equal(updatedName, lockedJson.GetProperty("userName").GetString());
        }

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/adminPanel/users/unlock-user/{createdUserId}", null)).StatusCode);
        using (var unlockedResp = await adminClient.GetAsync($"/api/adminPanel/users/get-user-by-id?userId={createdUserId}"))
        {
            var unlockedJson = JsonElement.Parse(await unlockedResp.Content.ReadAsStringAsync());
            Assert.False(unlockedJson.GetProperty("isLocked").GetBoolean());
        }
    }
}

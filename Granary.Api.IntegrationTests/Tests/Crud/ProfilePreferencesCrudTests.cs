using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Crud;

public sealed class ProfilePreferencesCrudTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pełny cykl życia preferencji profilu po HTTP: odczyt startowy, zmiany trybu ciemnego, języka, diety, powiadomień, subskrypcji push oraz wymiana awatara.
    /// </summary>
    [Fact]
    public async Task ProfilePreferences_FullHttpLifecycle_UpdatesAllPreferencesAndReplacesAvatar()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync(language: "pl");
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var newUsername = $"chef_{Guid.NewGuid():N}"[..16];

        // Act & Assert
        using (var initialResp = await client.GetAsync("/api/profile/me"))
        {
            Assert.Equal(HttpStatusCode.OK, initialResp.StatusCode);
            var initial = JsonElement.Parse(await initialResp.Content.ReadAsStringAsync());
            Assert.False(initial.GetProperty("darkMode").GetBoolean());
            Assert.Equal("pl", initial.GetProperty("language").GetString());
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/profile/dark-mode", new { darkMode = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/profile/language", new { language = "en" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/profile/dietary-preference", new { dietId = veganDietId })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/profile/notifications-settings", new { expiryNotifications = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/profile/push-subscription", new
        {
            endpoint = $"https://push.granary.test/sub/{Guid.NewGuid():N}",
            p256dh = "p256dh-v1",
            auth = "auth-v1"
        })).StatusCode);

        string firstAvatarUrl;
        using (var avatarForm1 = MultipartContentUtils.CreateImageUpload(
            "avatar",
            "avatar1.png",
            TestMediaBytes.TinyPng,
            "image/png",
            ("username", newUsername)))
        using (var avatarResp1 = await client.PutAsync("/api/profile/update-profile", avatarForm1))
        {
            Assert.Equal(HttpStatusCode.OK, avatarResp1.StatusCode);
            firstAvatarUrl = JsonElement.Parse(await avatarResp1.Content.ReadAsStringAsync())
                .GetProperty("avatarUrl").GetString()!;
        }

        string secondAvatarUrl;
        using (var avatarForm2 = MultipartContentUtils.CreateImageUpload(
            "avatar",
            "avatar2.png",
            TestMediaBytes.TinyPng,
            "image/png"))
        using (var avatarResp2 = await client.PutAsync("/api/profile/update-profile", avatarForm2))
        {
            Assert.Equal(HttpStatusCode.OK, avatarResp2.StatusCode);
            secondAvatarUrl = JsonElement.Parse(await avatarResp2.Content.ReadAsStringAsync())
                .GetProperty("avatarUrl").GetString()!;
        }

        using (var finalResp = await client.GetAsync("/api/profile/me"))
        {
            Assert.Equal(HttpStatusCode.OK, finalResp.StatusCode);
            var finalProfile = JsonElement.Parse(await finalResp.Content.ReadAsStringAsync());
            Assert.True(finalProfile.GetProperty("darkMode").GetBoolean());
            Assert.Equal("en", finalProfile.GetProperty("language").GetString());
            Assert.Equal(veganDietId, finalProfile.GetProperty("dietId").GetGuid());
            Assert.Equal("vegan", finalProfile.GetProperty("diet").GetProperty("code").GetString());
            Assert.False(finalProfile.GetProperty("expiryNotifications").GetBoolean());
            Assert.Equal(newUsername, finalProfile.GetProperty("userName").GetString());
            Assert.Equal(secondAvatarUrl, finalProfile.GetProperty("avatarUrl").GetString());
        }

        Assert.NotEqual(firstAvatarUrl, secondAvatarUrl);
        Assert.Contains(Factory.FileStorage.DeletedPaths, p => firstAvatarUrl.EndsWith(p, StringComparison.Ordinal));
    }
}

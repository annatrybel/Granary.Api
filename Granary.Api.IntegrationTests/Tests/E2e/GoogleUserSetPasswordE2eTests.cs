using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class GoogleUserSetPasswordE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Użytkownik zarejestrowany bez hasła (Google OAuth) ustawia hasło w profilu, co ustawia HasPassword=true, umożliwia logowanie hasłem oraz odblokowuje żądanie zmiany adresu e-mail.
    /// </summary>
    [Fact]
    public async Task GoogleUser_SetPasswordInProfile_EnablesPasswordLoginAndEmailChange()
    {
        // Arrange — konto bez hasła (PasswordHash == null)
        var (client, user) = await CreateUserClientAsync();
        const string newPassword = "GoogleSetPass123!";
        var nextEmail = $"changed-{Guid.NewGuid():N}@granary.test";

        using (var beforeProfile = await client.GetAsync("/api/profile/me"))
        {
            Assert.Equal(HttpStatusCode.OK, beforeProfile.StatusCode);
            var json = JsonElement.Parse(await beforeProfile.Content.ReadAsStringAsync());
            Assert.False(json.GetProperty("hasPassword").GetBoolean());
        }

        // Act 1 — Ustawienie hasła w profilu
        using var setPassResp = await client.PostAsJsonAsync("/api/profile/set-password", new
        {
            newPassword
        });
        Assert.Equal(HttpStatusCode.OK, setPassResp.StatusCode);

        // Assert 1 — Profil raportuje HasPassword = true
        using (var afterProfile = await client.GetAsync("/api/profile/me"))
        {
            Assert.Equal(HttpStatusCode.OK, afterProfile.StatusCode);
            var json = JsonElement.Parse(await afterProfile.Content.ReadAsStringAsync());
            Assert.True(json.GetProperty("hasPassword").GetBoolean());
        }

        // Assert 2 — Klasyczne logowanie hasłem działa
        using var anonClient = CreateAnonymousClient();
        using var loginResp = await anonClient.PostAsJsonAsync("/api/authentication/login", new
        {
            identifier = user.Email,
            password = newPassword
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        // Assert 3 — Zmiana adresu e-mail (wymagająca hasła) zostaje odblokowana
        using var changeEmailResp = await client.PostAsJsonAsync("/api/profile/request-email-change", new
        {
            newEmail = nextEmail,
            currentPassword = newPassword
        });
        Assert.Equal(HttpStatusCode.OK, changeEmailResp.StatusCode);
    }
}

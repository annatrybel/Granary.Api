using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Translations;

public sealed class SyncCatalogTranslationsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Poprawny nagłówek X-Deploy-Secret pozwala na synchronizację kluczy UI bez tokena JWT.
    /// </summary>
    [Fact]
    public async Task SyncCatalogTranslations_ValidDeploySecret_Return200()
    {
        // Arrange
        const string secret = "deploy-secret-2026";
        var key = $"test.cat.{Guid.NewGuid():N}";
        TrackUiTranslationKey(key);

        await using var secretFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["DEPLOY_SECRET"] = secret
        });
        using var client = secretFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/translations/sync-catalog")
        {
            Content = JsonContent.Create(new
            {
                keys = new[] { new { key, defaultValue = "Nowy klucz" } },
                pruneStale = false
            })
        };
        request.Headers.Add("X-Deploy-Secret", secret);

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, dto.GetProperty("added").GetInt32());
    }

    /// <summary>
    /// Administrator z ważnym tokenem JWT może wywołać sync-catalog bez nagłówka X-Deploy-Secret.
    /// </summary>
    [Fact]
    public async Task SyncCatalogTranslations_AdminBearerToken_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var key = $"test.admcat.{Guid.NewGuid():N}";
        TrackUiTranslationKey(key);

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/translations/sync-catalog", new
        {
            keys = new[] { new { key, defaultValue = "Klucz admina" } },
            pruneStale = false
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, dto.GetProperty("added").GetInt32());
    }

    /// <summary>
    /// Uszkodzony lub pusty payload JSON zwraca 400 Validation.Failed.
    /// </summary>
    [Fact]
    public async Task SyncCatalogTranslations_InvalidJsonPayload_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        using var invalidContent = new StringContent("{ invalid", Encoding.UTF8, "application/json");

        // Act
        using var response = await adminClient.PostAsync("/api/translations/sync-catalog", invalidContent);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response);
    }

    /// <summary>
    /// Anonimowe żądanie bez ważnego sekretu wdrożeniowego zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task SyncCatalogTranslations_AnonymousWrongSecret_Return401()
    {
        // Arrange
        await using var secretFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["DEPLOY_SECRET"] = "real-secret"
        });
        using var client = secretFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/translations/sync-catalog")
        {
            Content = JsonContent.Create(new { keys = Array.Empty<object>(), pruneStale = false })
        };
        request.Headers.Add("X-Deploy-Secret", "wrong-secret");

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Zalogowany zwykły użytkownik bez roli Administrator i bez sekretu otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task SyncCatalogTranslations_UserRoleWithoutSecret_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsJsonAsync("/api/translations/sync-catalog", new
        {
            keys = Array.Empty<object>(),
            pruneStale = false
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

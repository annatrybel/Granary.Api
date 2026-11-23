using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Services.Results;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Translations;

public sealed class SyncAiTranslationsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Administrator uruchamiający sync-ai uzupełnia brakujące tłumaczenia przez Groq AI i odświeża pamięć podręczną słowników UI.
    /// </summary>
    [Fact]
    public async Task SyncAiTranslations_AdminWithMissingUiKey_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var plLangId = await Data.GetLanguageIdAsync("pl");
        var key = $"test.ai.{Guid.NewGuid():N}";
        TrackUiTranslationKey(key);

        await Persistence.ExecuteAsync(async db =>
        {
            db.UiTranslations.Add(new UiTranslation
            {
                Id = Guid.NewGuid(),
                LanguageId = plLangId,
                Key = key,
                Value = "Świeży chleb"
            });
            await db.SaveChangesAsync();
        });

        Factory.GroqClient.ChatResponder = req =>
        {
            if (req.UserPrompt.Contains(key, StringComparison.Ordinal))
            {
                return ServiceResult<string>.Success(
                    $$"""{"{{key}}":"Fresh bread"}""");
            }

            return ServiceResult<string>.Success("{}");
        };

        // Act
        using var response = await adminClient.PostAsync("/api/translations/sync-ai", null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(dto.GetProperty("success").GetBoolean());
        Assert.True(dto.GetProperty("uiCount").GetInt32() >= 1);

        using var enDictResp = await adminClient.GetAsync("/api/translations/en");
        var enDict = JsonElement.Parse(await enDictResp.Content.ReadAsStringAsync());
        Assert.Equal("Fresh bread", enDict.GetProperty(key).GetString());
    }

    /// <summary>
    /// Anonimowe wywołanie synchronizacji AI tłumaczeń zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task SyncAiTranslations_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsync("/api/translations/sync-ai", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Użytkownik z rolą User próbujący uruchomić sync-ai otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task SyncAiTranslations_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsync("/api/translations/sync-ai", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

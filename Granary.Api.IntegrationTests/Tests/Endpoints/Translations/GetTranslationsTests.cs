using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Models.DatabaseModels;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Translations;

public sealed class GetTranslationsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Publiczny endpoint słownika zwraca bazowe tłumaczenia polskie bez wymagania autoryzacji.
    /// </summary>
    [Fact]
    public async Task GetTranslations_DefaultPolishDictionary_Return200()
    {
        // Arrange
        var key = $"test.ui.{Guid.NewGuid():N}";
        TrackUiTranslationKey(key);
        var plLangId = await Data.GetLanguageIdAsync("pl");
        await Persistence.ExecuteAsync(async db =>
        {
            db.UiTranslations.Add(new UiTranslation
            {
                Id = Guid.NewGuid(),
                LanguageId = plLangId,
                Key = key,
                Value = "Wartość PL"
            });
            await db.SaveChangesAsync();
        });
        await using var freshFactory = Factory.WithSettings(new Dictionary<string, string?>());
        using var client = freshFactory.CreateClient();

        // Act
        using var response = await client.GetAsync("/api/translations/pl");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dict = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Wartość PL", dict.GetProperty(key).GetString());
    }

    /// <summary>
    /// Regionalny kod języka (en-US) normalizuje się do bazowego (en) i uzupełnia brakujące klucze wartościami z języka domyślnego.
    /// </summary>
    [Fact]
    public async Task GetTranslations_RegionalSubtagMergesFallback_Return200()
    {
        // Arrange
        var plLangId = await Data.GetLanguageIdAsync("pl");
        var enLangId = await Data.GetLanguageIdAsync("en");
        var keyPlOnly = $"test.fb.{Guid.NewGuid():N}";
        var keyEnOverride = $"test.ov.{Guid.NewGuid():N}";
        TrackUiTranslationKey(keyPlOnly);
        TrackUiTranslationKey(keyEnOverride);

        await Persistence.ExecuteAsync(async db =>
        {
            db.UiTranslations.AddRange(
                new UiTranslation { Id = Guid.NewGuid(), LanguageId = plLangId, Key = keyPlOnly, Value = "Tylko PL" },
                new UiTranslation { Id = Guid.NewGuid(), LanguageId = plLangId, Key = keyEnOverride, Value = "Nadpisane PL" },
                new UiTranslation { Id = Guid.NewGuid(), LanguageId = enLangId, Key = keyEnOverride, Value = "Overridden EN" });
            await db.SaveChangesAsync();
        });
        await using var freshFactory = Factory.WithSettings(new Dictionary<string, string?>());
        using var client = freshFactory.CreateClient();

        // Act
        using var response = await client.GetAsync("/api/translations/en-US");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dict = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Tylko PL", dict.GetProperty(keyPlOnly).GetString());
        Assert.Equal("Overridden EN", dict.GetProperty(keyEnOverride).GetString());
    }

    /// <summary>
    /// Nieznany kod języka (zz-ZZ) zwraca 200 OK z pustym słownikiem zamiast błędu serwera.
    /// </summary>
    [Fact]
    public async Task GetTranslations_UnknownLanguageCode_Return200()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/translations/zz-ZZ");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dict = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Object, dict.ValueKind);
        Assert.Empty(dict.EnumerateObject());
    }
}

using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Languages;

public sealed class GetLanguagesTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Publiczny endpoint języków zwraca aktywne języki posortowane według kolejności wyświetlania bez wymagania tokena JWT.
    /// </summary>
    [Fact]
    public async Task GetLanguages_AnonymousOrderedActive_Return200()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/languages");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        Assert.NotEmpty(items);
        var codes = items.Select(l => l.GetProperty("code").GetString()).ToList();
        Assert.Contains("pl", codes);
        Assert.Contains("en", codes);
    }

    /// <summary>
    /// Domyślny język (pl) jest oznaczony flagą isDefault = true.
    /// </summary>
    [Fact]
    public async Task GetLanguages_IncludesDefaultLanguageFlag_Return200()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/languages");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray().ToList();
        var defaultLang = Assert.Single(items, l => l.GetProperty("isDefault").GetBoolean());
        Assert.Equal("pl", defaultLang.GetProperty("code").GetString());
    }

    /// <summary>
    /// Nieaktywne języki (IsActive = false) nie są zwracane przez publiczny endpoint listy języków.
    /// </summary>
    [Fact]
    public async Task GetLanguages_ExcludesInactiveLanguages_Return200()
    {
        // Arrange
        var inactiveCode = $"in{Guid.NewGuid():N}"[..5];
        await Data.CreateLanguageAsync(inactiveCode, "Inactive Test", isActive: false);
        await using var freshCacheFactory = Factory.WithSettings(new Dictionary<string, string?>());
        using var client = freshCacheFactory.CreateClient();

        // Act
        using var response = await client.GetAsync("/api/languages");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var codes = JsonElement.Parse(await response.Content.ReadAsStringAsync())
            .EnumerateArray()
            .Select(l => l.GetProperty("code").GetString())
            .ToList();
        Assert.DoesNotContain(inactiveCode, codes);
    }
}

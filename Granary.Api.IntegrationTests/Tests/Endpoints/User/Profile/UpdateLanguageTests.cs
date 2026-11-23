using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class UpdateLanguageTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Regionalny kod języka (np. en-US) zostaje znormalizowany do aktywnego języka głównego (en) i zapisany w profilu.
    /// </summary>
    [Fact]
    public async Task UpdateLanguage_RegionalActiveCode_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync(language: "pl");

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/language", new { language = "en-US" });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var savedLanguage = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.Language).SingleAsync());
        Assert.Equal("en", savedLanguage);
    }

    /// <summary>
    /// Pusty kod języka zwraca 400 Profile.LanguageRequired.
    /// </summary>
    [Fact]
    public async Task UpdateLanguage_BlankCode_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/language", new { language = "   " });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.LanguageRequired");
    }

    /// <summary>
    /// Nieznany lub nieaktywny język zostaje odrzucony kodem 400 Profile.UnsupportedLanguage.
    /// </summary>
    [Fact]
    public async Task UpdateLanguage_InactiveOrUnknownCode_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var inactiveCode = $"z{Guid.NewGuid():N}"[..5];
        await Data.CreateLanguageAsync(inactiveCode, "Inactive Test Language", isActive: false);

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/language", new { language = inactiveCode });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.UnsupportedLanguage");
    }

    /// <summary>
    /// Anonimowe żądanie zmiany języka zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UpdateLanguage_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/language", new { language = "en" });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

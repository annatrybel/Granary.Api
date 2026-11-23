using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class UpdateDietaryPreferenceTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przypisanie istniejącej diety ze słownika zapisuje jej identyfikator w profilu użytkownika.
    /// </summary>
    [Fact]
    public async Task UpdateDietaryPreference_ValidDietId_Return200()
    {
        // Arrange
        var (client, user) = await CreateUserClientAsync();
        var veganDietId = await Data.GetDietIdAsync("vegan");

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/dietary-preference", new { dietId = veganDietId });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var savedDietId = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.DietId).SingleAsync());
        Assert.Equal(veganDietId, savedDietId);
    }

    /// <summary>
    /// Przesłanie dietId = null usuwa preferencję dietetyczną z konta użytkownika.
    /// </summary>
    [Fact]
    public async Task UpdateDietaryPreference_NullDietId_Return200()
    {
        // Arrange
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var (client, user) = await CreateUserClientAsync(dietId: veganDietId);

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/dietary-preference", new { dietId = (Guid?)null });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var savedDietId = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.DietId).SingleAsync());
        Assert.Null(savedDietId);
    }

    /// <summary>
    /// Nieistniejący identyfikator diety zwraca 404 Diet.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateDietaryPreference_UnknownDietId_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/dietary-preference", new { dietId = Guid.NewGuid() });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Diet.NotFound");
    }

    /// <summary>
    /// Anonimowe żądanie zmiany diety zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UpdateDietaryPreference_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/dietary-preference", new { dietId = (Guid?)null });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }
}

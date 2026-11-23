using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class GetMyProfileTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Pobranie profilu użytkownika zwraca jego preferencje oraz nazwę diety zlokalizowaną według wybranego języka (en).
    /// </summary>
    [Fact]
    public async Task GetMyProfile_WithLocalizedDiet_Return200()
    {
        // Arrange
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var (client, user) = await CreateUserClientAsync(language: "en", dietId: veganDietId);

        // Act
        using var response = await client.GetAsync("/api/profile/me");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(user.Email, root.GetProperty("email").GetString());
        Assert.Equal(user.UserName, root.GetProperty("userName").GetString());
        Assert.Equal("en", root.GetProperty("language").GetString());
        Assert.Equal(veganDietId, root.GetProperty("dietId").GetGuid());
        Assert.Equal("vegan", root.GetProperty("diet").GetProperty("code").GetString());
    }

    /// <summary>
    /// Anonimowe żądanie o profil użytkownika otrzymuje 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task GetMyProfile_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/profile/me");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Ważny token JWT wystawiony dla nieistniejącego użytkownika zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task GetMyProfile_MissingUserAccount_Return404()
    {
        // Arrange
        var ghostJwt = GranaryApiFactory.MintUserJwt(new Granary.Api.Models.DatabaseModels.ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "ghost@granary.test",
            UserName = "ghost"
        });
        using var client = Factory.CreateClientWithBearer(ghostJwt);

        // Act
        using var response = await client.GetAsync("/api/profile/me");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }
}

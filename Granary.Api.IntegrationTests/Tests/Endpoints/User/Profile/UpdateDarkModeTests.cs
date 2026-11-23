using System.Net;
using System.Net.Http.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class UpdateDarkModeTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przełączenie trybu ciemnego trwale zapisuje wartość DarkMode w bazie PostgreSQL.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UpdateDarkMode_ValidFlag_Return200(bool darkMode)
    {
        // Arrange
        var (client, user) = await Data.CreateUserAsync(darkMode: !darkMode);

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/dark-mode", new { darkMode });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.DarkMode).SingleAsync());
        Assert.Equal(darkMode, saved);
    }

    /// <summary>
    /// Anonimowe wywołanie aktualizacji trybu ciemnego zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UpdateDarkMode_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/dark-mode", new { darkMode = true });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Token JWT dla nieistniejącego konta zwraca 404 User.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateDarkMode_MissingUserAccount_Return404()
    {
        // Arrange
        var ghostJwt = GranaryApiFactory.MintUserJwt(new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "ghost@granary.test",
            UserName = "ghost"
        });
        using var client = Factory.CreateClientWithBearer(ghostJwt);

        // Act
        using var response = await client.PatchAsJsonAsync("/api/profile/dark-mode", new { darkMode = true });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "User.NotFound");
    }
}

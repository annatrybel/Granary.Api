using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.AdminPanel.Users;

public sealed class CreateUserTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Utworzenie konta z rolą Administrator wysyła link aktywacyjny wskazujący na origin panelu administratora.
    /// </summary>
    [Fact]
    public async Task CreateUser_ValidAdminRole_Return200()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var adminRoleId = await Data.GetRoleIdAsync("Administrator");
        var newEmail = $"created-adm-{Guid.NewGuid():N}@granary.test";

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = newEmail,
            userName = $"adm_{Guid.NewGuid():N}"[..14],
            roleId = adminRoleId.ToString()
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        TrackUser(Guid.Parse(created.GetProperty("userId").GetString()!));

        var sent = Assert.Single(Factory.EmailSender.SentEmails, m => m.To == newEmail);
        Assert.Contains("https://admin.granary.test/reset-password?", sent.HtmlBody, StringComparison.Ordinal);
    }

    /// <summary>
    /// Niepoprawny GUID roli w żądaniu tworzenia użytkownika zwraca 400 UserMgmt.InvalidRoleId.
    /// </summary>
    [Fact]
    public async Task CreateUser_InvalidRoleId_Return400()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = $"badrole-{Guid.NewGuid():N}@granary.test",
            userName = "bad_role_user",
            roleId = "not-a-guid"
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "UserMgmt.InvalidRoleId");
    }

    /// <summary>
    /// Próba utworzenia użytkownika dla nieistniejącej roli zwraca 404 UserMgmt.RoleNotFound.
    /// </summary>
    [Fact]
    public async Task CreateUser_UnknownRoleId_Return404()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = $"norole-{Guid.NewGuid():N}@granary.test",
            userName = "no_role_user",
            roleId = Guid.NewGuid().ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "UserMgmt.RoleNotFound");
    }

    /// <summary>
    /// Próba utworzenia konta z zajętym już adresem e-mail zwraca 409 Auth.UserExists.
    /// </summary>
    [Fact]
    public async Task CreateUser_DuplicateEmail_Return409()
    {
        // Arrange
        var (adminClient, existingAdmin) = await CreateAdminClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = existingAdmin.Email,
            userName = "dup_user",
            roleId = userRoleId.ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Auth.UserExists");
    }

    /// <summary>
    /// Próba utworzenia konta z zajętą nazwą użytkownika zwraca dedykowany błąd 409 Auth.UsernameTaken zamiast ogólnego UserMgmt.CreateFailed.
    /// </summary>
    [Fact]
    public async Task CreateUser_DuplicateUsername_Returns409UsernameTaken()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var (_, existingUser) = await CreateUserClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = $"unique-{Guid.NewGuid():N}@granary.test",
            userName = existingUser.UserName,
            roleId = userRoleId.ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Conflict,
            "Auth.UsernameTaken");
    }

    /// <summary>
    /// Próba utworzenia konta z niedozwolonymi znakami w nazwie użytkownika (np. spacja, polskie znaki) zwraca 400 Auth.InvalidUsername zamiast ogólnego UserMgmt.CreateFailed.
    /// </summary>
    [Fact]
    public async Task CreateUser_InvalidUsernameCharacters_Returns400InvalidUsername()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = $"invalid-name-{Guid.NewGuid():N}@granary.test",
            userName = "Jan Kowalski Ł",
            roleId = userRoleId.ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Auth.InvalidUsername");
    }

    /// <summary>
    /// Użytkownik bez roli Administrator nie może wywołać tworzenia konta i otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task CreateUser_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        var userRoleId = await Data.GetRoleIdAsync("User");

        // Act
        using var response = await userClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = $"forbidden-{Guid.NewGuid():N}@granary.test",
            userName = "forb_user",
            roleId = userRoleId.ToString()
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

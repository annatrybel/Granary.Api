using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class ProblemDetailsPipelineTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Anonimowe żądanie do chronionego endpointu musi zwrócić RFC 7807 ProblemDetails 401 z kodem Auth.Unauthorized, opisem oraz traceId.
    /// </summary>
    [Fact]
    public async Task Pipeline_AnonymousRequestToProtectedEndpoint_Returns401ProblemDetails()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/api/pantry/items");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Użytkownik z rolą User próbujący wywołać endpoint administratora musi otrzymać 403 ProblemDetails z kodem Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task Pipeline_UserRoleOnAdminEndpoint_Returns403ProblemDetails()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PutAsJsonAsync($"/api/admin/catalog-products/{Guid.NewGuid()}", new
        {
            name = "Test",
            categoryId = Guid.NewGuid(),
            defaultUnit = "szt.",
            defaultShelfLifeDays = 7
        });

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }

    /// <summary>
    /// Token JWT z niepoprawnym identyfikatorem użytkownika (nie-GUID) powinien zostać zamieniony przez GlobalExceptionHandler na 401 zamiast 500.
    /// </summary>
    [Fact]
    public async Task Pipeline_MalformedJwtSubClaim_Returns401ProblemDetails()
    {
        // Arrange
        var badJwt = GranaryApiFactory.MintJwt(
            new Claim(ClaimTypes.NameIdentifier, "not-a-valid-guid"),
            new Claim(ClaimTypes.Role, "User"));
        using var client = Factory.CreateClientWithBearer(badJwt);

        // Act
        using var response = await client.GetAsync("/api/pantry/items");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Token JWT podpisany dla obcego wystawcy (issuer) lub odbiorcy (audience) musi zostać odrzucony kodem 401 Auth.Unauthorized.
    /// </summary>
    [Theory]
    [InlineData("https://evil-issuer.test", GranaryApiFactory.TestJwtAudience)]
    [InlineData(GranaryApiFactory.TestJwtIssuer, "https://evil-audience.test")]
    public async Task Pipeline_InvalidJwtIssuerOrAudience_Returns401ProblemDetails(string issuer, string audience)
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        var key = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(GranaryApiFactory.TestJwtSecret));
        var creds = new Microsoft.IdentityModel.Tokens.SigningCredentials(
            key,
            Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Role, "User")
            ],
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: creds);

        using var client = CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            new JwtSecurityTokenHandler().WriteToken(jwt));

        // Act
        using var response = await client.GetAsync("/api/profile/me");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Błąd bindowania modelu lub uszkodzony JSON musi zwrócić 400 ValidationProblemDetails z polami errors, detail oraz traceId.
    /// </summary>
    [Fact]
    public async Task Pipeline_InvalidJsonModelBinding_Returns400ValidationProblemDetails()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();
        using var invalidContent = new StringContent("{ invalid json", Encoding.UTF8, "application/json");

        // Act
        using var response = await userClient.PostAsync("/api/shopping-lists", invalidContent);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadValidationAndAssertAsync(response);
    }

    /// <summary>
    /// Nieobsłużony wyjątek z portu zewnętrznego musi zostać zsanityzowany do 500 Server.InternalError bez wycieku szczegółów wyjątku ani nazw metod C#.
    /// </summary>
    [Fact]
    public async Task Pipeline_UnhandledPortException_ReturnsSanitized500ProblemDetails()
    {
        // Arrange
        await using var throwingFactory = Factory.WithSettings(
            new Dictionary<string, string?>(),
            services => services.AddScoped<IFileStorageService>(_ => new ThrowingFileStorageService()));
        var (_, user) = await CreateUserClientAsync();
        using var userClient = CreateClientForUser(user, "User", throwingFactory);

        // Act
        using var response = await userClient.PostAsJsonAsync("/api/pantry/items", new
        {
            customProductName = $"Awaria storage {Guid.NewGuid():N}",
            customImageUrl = TestMediaBytes.TinyPngDataUri,
            quantity = 1,
            location = "Fridge",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

        // Assert
        using var problem = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.InternalServerError,
            "Server.InternalError");
        var detail = problem.RootElement.GetProperty("detail").GetString() ?? string.Empty;
        var type = problem.RootElement.GetProperty("type").GetString() ?? string.Empty;
        Assert.DoesNotContain("SECRET_DB_PASSWORD_LEAK", detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ThrowingFileStorageService", detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Async", type, StringComparison.Ordinal);
    }

    /// <summary>
    /// Token JWT zawierający nieaktualny claim security_stamp musi zostać odrzucony w OnTokenValidated kodem 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task Pipeline_StaleSecurityStampJwt_Returns401ProblemDetails()
    {
        // Arrange
        var (_, user) = await CreateUserClientAsync();
        user.SecurityStamp = "stale-security-stamp-value";
        using var staleClient = CreateClientForUser(user, "User", includeSecurityStamp: true);

        // Act
        using var response = await staleClient.GetAsync("/api/profile/me");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Token JWT z poprawnym security_stamp należący do zablokowanego użytkownika musi zostać odrzucony w OnTokenValidated kodem 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task Pipeline_LockedUserWithStampJwt_Returns401ProblemDetails()
    {
        // Arrange
        var lockedUser = await Data.CreatePasswordUserAsync("StrongPass123!", lockedOut: true);
        using var lockedClient = CreateClientForUser(lockedUser, "User", includeSecurityStamp: true);

        // Act
        using var response = await lockedClient.GetAsync("/api/profile/me");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    private sealed class ThrowingFileStorageService : IFileStorageService
    {
        public Task<string?> SaveStreamAsync(
            Stream content,
            string contentType,
            string fileName,
            string subfolder = "avatars",
            CancellationToken ct = default)
            => throw new InvalidOperationException("SECRET_DB_PASSWORD_LEAK");

        public Task<ServiceResult<string>> SaveUploadedImageAsync(
            UploadedFile? file,
            string subfolder,
            string fileNamePrefix,
            ImageUploadErrorDescriptors errors,
            CancellationToken ct = default)
            => throw new InvalidOperationException("SECRET_DB_PASSWORD_LEAK");

        public Task<ServiceResult<string?>> ProcessImageAsync(
            string? newImageUrl,
            string? oldImageUrl = null,
            string subfolder = "images",
            CancellationToken ct = default)
            => throw new InvalidOperationException("SECRET_DB_PASSWORD_LEAK");

        public Task DeleteFileAsync(string? storagePathOrUrl, CancellationToken ct = default)
            => throw new InvalidOperationException("SECRET_DB_PASSWORD_LEAK");

        public bool IsManagedUrl(string? url) => false;
    }
}

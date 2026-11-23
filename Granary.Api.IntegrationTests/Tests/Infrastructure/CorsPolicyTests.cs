using System.Net;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class CorsPolicyTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Żądanie preflight OPTIONS z dozwolonego adresu aplikacji klienckiej powinno zwrócić nagłówek Access-Control-Allow-Origin z obsługą poświadczeń.
    /// </summary>
    [Fact]
    public async Task Cors_AllowedUserOriginPreflight_ReturnsAllowOriginAndCredentials()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/languages");
        request.Headers.Add("Origin", "https://app.granary.test");
        request.Headers.Add("Access-Control-Request-Method", "GET");

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("https://app.granary.test", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
    }

    /// <summary>
    /// Żądanie preflight OPTIONS z dozwolonego adresu panelu administratora powinno zostać zaakceptowane przez politykę CORS.
    /// </summary>
    [Fact]
    public async Task Cors_AllowedAdminOriginPreflight_ReturnsAllowOrigin()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/admin/categories");
        request.Headers.Add("Origin", "https://admin.granary.test");
        request.Headers.Add("Access-Control-Request-Method", "GET");

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("https://admin.granary.test", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    /// <summary>
    /// Żądanie CORS z niezaufanego adresu Origin nie może otrzymać nagłówka Access-Control-Allow-Origin.
    /// </summary>
    [Fact]
    public async Task Cors_UntrustedOriginPreflight_OmitsAllowOriginHeader()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/languages");
        request.Headers.Add("Origin", "https://evil.example.com");
        request.Headers.Add("Access-Control-Request-Method", "GET");

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}

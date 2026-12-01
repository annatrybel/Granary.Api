using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;

namespace Granary.Api.IntegrationTests.Tests.Infrastructure;

public sealed class OpenApiDocumentTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Dokument OpenAPI powinien być dostępny pod /swagger/v1/swagger.json i zawierać sekcję paths.
    /// </summary>
    [Fact]
    public async Task OpenApi_SwaggerJsonEndpoint_Returns200ValidDocument()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/swagger/v1/swagger.json");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var swagger = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Granary Api", swagger.RootElement.GetProperty("info").GetProperty("title").GetString());
        Assert.True(swagger.RootElement.TryGetProperty("paths", out var paths));
        Assert.True(paths.EnumerateObject().Any());
    }

    /// <summary>
    /// Komentarze XML &lt;summary&gt; generowane przez GenerateDocumentationFile muszą trafiać do opisów operacji w dokumencie Swagger.
    /// </summary>
    [Fact]
    public async Task OpenApi_XmlDocumentationSummaries_PopulatedOnOperations()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/swagger/v1/swagger.json");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var swagger = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = swagger.RootElement.GetProperty("paths");

        var usersSummary = paths
            .GetProperty("/api/adminPanel/users/get-all-users")
            .GetProperty("get")
            .GetProperty("summary")
            .GetString();
        var pantrySummary = paths
            .GetProperty("/api/pantry/items")
            .GetProperty("get")
            .GetProperty("summary")
            .GetString();

        Assert.False(string.IsNullOrWhiteSpace(usersSummary));
        Assert.False(string.IsNullOrWhiteSpace(pantrySummary));
    }

    /// <summary>
    /// Kontrakty OpenAPI muszą deklarować dokładne kody odpowiedzi HTTP oraz odwołania do schematu ProblemDetails dla błędów klienta.
    /// </summary>
    [Fact]
    public async Task OpenApi_DeclaredResponseCodesAndSchemas_MatchEndpointContracts()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.GetAsync("/swagger/v1/swagger.json");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var swagger = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = swagger.RootElement.GetProperty("paths");

        AssertHasResponses(paths, "/api/translations/sync-ai", "post", "202", "401", "403", "502");
        AssertHasResponses(paths, "/api/translations/sync-ai/status", "get", "200", "401", "403");
        AssertDoesNotHaveResponse(paths, "/api/translations/sync-ai", "post", "400");
        AssertHasResponses(paths, "/api/admin/catalog-products/{id}", "delete", "200", "401", "403", "404", "409");
        AssertHasResponses(paths, "/api/shopping-lists", "post", "201", "400", "401");
        AssertHasResponses(paths, "/api/shopping-lists/{listId}", "delete", "200", "401", "404", "409");
        AssertHasResponses(paths, "/api/authentication/external-login", "get", "302", "400");
        AssertHasResponses(paths, "/api/profile/push-public-key", "get", "200", "401", "404");

        AssertResponseSchemaRef(paths, "/api/adminPanel/users/lock-user/{userId}", "post", "400", "#/components/schemas/ProblemDetails");
        AssertResponseSchemaRef(paths, "/api/authentication/login", "post", "400", "#/components/schemas/ProblemDetails");
    }

    private static void AssertHasResponses(JsonElement paths, string path, string method, params string[] expectedCodes)
    {
        var pathEntry = paths.EnumerateObject()
            .FirstOrDefault(p => string.Equals(p.Name, path, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.IsNullOrEmpty(pathEntry.Name), $"Expected OpenAPI path '{path}' to exist.");

        var responses = pathEntry.Value.GetProperty(method).GetProperty("responses");
        foreach (var code in expectedCodes)
        {
            Assert.True(responses.TryGetProperty(code, out _), $"Expected {method.ToUpperInvariant()} {path} to declare HTTP {code}");
        }
    }

    private static void AssertDoesNotHaveResponse(JsonElement paths, string path, string method, string forbiddenCode)
    {
        var pathEntry = paths.EnumerateObject()
            .FirstOrDefault(p => string.Equals(p.Name, path, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.IsNullOrEmpty(pathEntry.Name), $"Expected OpenAPI path '{path}' to exist.");

        var responses = pathEntry.Value.GetProperty(method).GetProperty("responses");
        Assert.False(responses.TryGetProperty(forbiddenCode, out _), $"Expected {method.ToUpperInvariant()} {path} NOT to declare HTTP {forbiddenCode}");
    }

    private static void AssertResponseSchemaRef(JsonElement paths, string path, string method, string statusCode, string expectedSchemaRef)
    {
        var pathEntry = paths.EnumerateObject()
            .FirstOrDefault(p => string.Equals(p.Name, path, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.IsNullOrEmpty(pathEntry.Name), $"Expected OpenAPI path '{path}' to exist.");

        var response = pathEntry.Value.GetProperty(method).GetProperty("responses").GetProperty(statusCode);
        var content = response.GetProperty("content");
        var mediaType = content.EnumerateObject().First().Value;
        var schemaRef = mediaType.GetProperty("schema").GetProperty("$ref").GetString();
        Assert.Equal(expectedSchemaRef, schemaRef);
    }
}

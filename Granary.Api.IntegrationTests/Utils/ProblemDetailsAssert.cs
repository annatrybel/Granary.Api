using System.Net;
using System.Text.Json;

namespace Granary.Api.IntegrationTests.Utils;

public static class ProblemDetailsAssert
{
    public static async Task<JsonDocument> ReadAndAssertAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string? expectedType = null)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var raw = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        Assert.Equal((int)expectedStatus, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("detail").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));

        if (expectedType is not null)
        {
            Assert.Equal(expectedType, root.GetProperty("type").GetString());
        }

        return doc;
    }

    public static async Task<JsonDocument> ReadValidationAndAssertAsync(
        HttpResponseMessage response,
        string? expectedFieldKey = null,
        string? expectedType = "Validation.Failed")
    {
        var doc = await ReadAndAssertAsync(response, HttpStatusCode.BadRequest, expectedType);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("errors", out var errors), "Expected ValidationProblemDetails 'errors' object.");
        Assert.Equal(JsonValueKind.Object, errors.ValueKind);

        if (!string.IsNullOrWhiteSpace(expectedFieldKey))
        {
            var matched = errors.EnumerateObject()
                .Any(prop => string.Equals(prop.Name, expectedFieldKey, StringComparison.OrdinalIgnoreCase));
            Assert.True(matched, $"Expected validation error for field '{expectedFieldKey}'.");
        }

        return doc;
    }
}

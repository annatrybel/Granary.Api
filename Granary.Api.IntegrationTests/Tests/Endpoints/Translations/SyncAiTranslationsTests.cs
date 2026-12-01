using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Services.Results;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.Translations;

public sealed class SyncAiTranslationsTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    private static async Task<JsonElement> WaitForSyncCompletionAsync(HttpClient adminClient)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        JsonElement last = default;

        while (DateTime.UtcNow < deadline)
        {
            using var statusResp = await adminClient.GetAsync("/api/translations/sync-ai/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            last = JsonElement.Parse(await statusResp.Content.ReadAsStringAsync());
            var state = last.GetProperty("state").GetString();
            if (state is "Completed" or "CompletedWithErrors" or "Failed")
            {
                return last;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"AI translation sync did not reach a terminal state in time. Last status: {last}");
    }

    /// <summary>
    /// Administrator uruchamiający sync-ai otrzymuje 202 Accepted, a worker w tle uzupełnia brakujące tłumaczenia encji domenowych z obcięciem MaxLength i raportuje postęp pod /status.
    /// </summary>
    [Fact]
    public async Task SyncAiTranslations_AdminWithMissingProductTranslation_Returns202AndCompletesAsync()
    {
        // Arrange
        var (adminClient, _) = await CreateAdminClientAsync();
        var product = await Data.CreateProductAsync(name: $"ChlebAI_{Guid.NewGuid():N}"[..16]);
        var overlongCategory = await Data.CreateCategoryAsync(name: $"KatAI_{Guid.NewGuid():N}"[..14]);
        var longCategoryEn = new string('A', 130);
        string? observedPrompt = null;

        Factory.GroqClient.ChatResponder = req =>
        {
            if (req.UserPrompt.Contains(product.Id.ToString(), StringComparison.Ordinal))
            {
                observedPrompt = req.UserPrompt;
                return ServiceResult<string>.Success(
                    $$"""{"{{product.Id}}":"Fresh bread"}""");
            }

            if (req.UserPrompt.Contains(overlongCategory.Id.ToString(), StringComparison.Ordinal))
            {
                return ServiceResult<string>.Success(
                    $$"""{"{{overlongCategory.Id}}":"{{longCategoryEn}}"}""");
            }

            return ServiceResult<string>.Success("{}");
        };

        // Act
        using var response = await adminClient.PostAsync("/api/translations/sync-ai", null);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var queuedDto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotEqual(JsonValueKind.Null, queuedDto.GetProperty("jobId").ValueKind);

        var completedDto = await WaitForSyncCompletionAsync(adminClient);
        Assert.Equal("Completed", completedDto.GetProperty("state").GetString());
        Assert.True(completedDto.GetProperty("productsCount").GetInt32() >= 1);
        Assert.True(completedDto.GetProperty("categoriesCount").GetInt32() >= 1);
        Assert.Empty(completedDto.GetProperty("errors").EnumerateArray());
        Assert.Contains("Polski (pl)", observedPrompt);

        using var searchResp = await adminClient.GetAsync("/api/catalog-products?query=Fresh%20bread&lang=en");
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);
        Assert.Contains(
            JsonElement.Parse(await searchResp.Content.ReadAsStringAsync()).EnumerateArray(),
            p => p.GetProperty("id").GetGuid() == product.Id && p.GetProperty("name").GetString() == "Fresh bread");

        using var catResp = await adminClient.GetAsync("/api/catalog-products/categories?lang=en");
        Assert.Equal(HttpStatusCode.OK, catResp.StatusCode);
        var catDto = Assert.Single(
            JsonElement.Parse(await catResp.Content.ReadAsStringAsync()).EnumerateArray(),
            c => c.GetProperty("id").GetGuid() == overlongCategory.Id);
        Assert.Equal(100, catDto.GetProperty("name").GetString()!.Length);
    }

    /// <summary>
    /// Anonimowe wywołanie synchronizacji AI tłumaczeń lub odczytu statusu zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task SyncAiTranslations_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();

        // Act
        using var response = await client.PostAsync("/api/translations/sync-ai", null);
        using var statusResponse = await client.GetAsync("/api/translations/sync-ai/status");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
        using var __ = await ProblemDetailsAssert.ReadAndAssertAsync(
            statusResponse,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Użytkownik z rolą User próbujący uruchomić sync-ai lub sprawdzić status otrzymuje 403 Auth.Forbidden.
    /// </summary>
    [Fact]
    public async Task SyncAiTranslations_UserRole_Return403()
    {
        // Arrange
        var (userClient, _) = await CreateUserClientAsync();

        // Act
        using var response = await userClient.PostAsync("/api/translations/sync-ai", null);
        using var statusResponse = await userClient.GetAsync("/api/translations/sync-ai/status");

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
        using var __ = await ProblemDetailsAssert.ReadAndAssertAsync(
            statusResponse,
            HttpStatusCode.Forbidden,
            "Auth.Forbidden");
    }
}

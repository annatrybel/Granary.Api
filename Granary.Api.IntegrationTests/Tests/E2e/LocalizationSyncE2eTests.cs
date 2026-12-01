using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class LocalizationSyncE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przepływ asynchronicznej synchronizacji tłumaczeń encji domenowych: częściowy sukces (produkty zapisane mimo błędu na kategoriach -> CompletedWithErrors) oraz spójna obsługa en-US w katalogu.
    /// </summary>
    [Fact]
    public async Task LocalizationSync_PartialDomainResilience_PersistsTranslatedProducts()
    {
        // Arrange
        var category = await Data.CreateCategoryAsync(name: $"KatWF_{Guid.NewGuid():N}"[..16]);
        var product = await Data.CreateProductAsync(categoryId: category.Id, name: $"CebulaWF_{Guid.NewGuid():N}"[..16]);

        await using var workflowFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["GROQ_API_KEY"] = "test-groq-key"
        });
        var (_, admin) = await CreateAdminClientAsync();
        using var adminClient = CreateClientForUser(admin, "Administrator", workflowFactory);

        var groq = workflowFactory.Services.GetRequiredService<FakeGroqClient>();
        groq.ChatResponder = req =>
        {
            if (req.UserPrompt.Contains("grocery category names", StringComparison.Ordinal))
            {
                return ServiceResult<string>.Failure(ServiceError.External("Ai.UpstreamError", "Category chunk outage"));
            }

            if (req.UserPrompt.Contains(product.Id.ToString(), StringComparison.Ordinal))
            {
                return ServiceResult<string>.Success($$"""{"{{product.Id}}":"Onion WF"}""");
            }

            return ServiceResult<string>.Success("{}");
        };

        // Act
        using var syncAiResp = await adminClient.PostAsync("/api/translations/sync-ai", null);
        Assert.Equal(HttpStatusCode.Accepted, syncAiResp.StatusCode);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        JsonElement finalStatus = default;
        while (DateTime.UtcNow < deadline)
        {
            using var statusResp = await adminClient.GetAsync("/api/translations/sync-ai/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            finalStatus = JsonElement.Parse(await statusResp.Content.ReadAsStringAsync());
            if (finalStatus.GetProperty("state").GetString() is "Completed" or "CompletedWithErrors" or "Failed")
            {
                break;
            }

            await Task.Delay(25);
        }

        // Assert
        Assert.Equal("CompletedWithErrors", finalStatus.GetProperty("state").GetString());
        Assert.True(finalStatus.GetProperty("productsCount").GetInt32() >= 1);
        Assert.NotEmpty(finalStatus.GetProperty("errors").EnumerateArray());

        using var catalogSearchResp = await adminClient.GetAsync("/api/catalog-products?query=Onion&lang=en-US");
        Assert.Equal(HttpStatusCode.OK, catalogSearchResp.StatusCode);
        Assert.Contains(
            JsonElement.Parse(await catalogSearchResp.Content.ReadAsStringAsync()).EnumerateArray(),
            p => p.GetProperty("id").GetGuid() == product.Id && p.GetProperty("name").GetString() == "Onion WF");
    }
}

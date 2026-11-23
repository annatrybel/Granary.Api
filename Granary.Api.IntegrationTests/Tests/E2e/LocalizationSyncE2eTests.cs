using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class LocalizationSyncE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Przepływ synchronizacji tłumaczeń: częściowy sukces paczki (25 z 30 kluczy zapisanych mimo błędu 502 na drugiej paczce), natychmiastowe czyszczenie pamięci podręcznej UI oraz spójna obsługa en-US w katalogu i profilu.
    /// </summary>
    [Fact]
    public async Task LocalizationSync_PartialChunkResilienceAndCacheEviction_PersistsValidChunks()
    {
        // Arrange
        const string deploySecret = "workflow-sync-secret";
        var prefix = $"wf.loc.{Guid.NewGuid():N}"[..16];
        var keys = Enumerable.Range(0, 30).Select(i => $"{prefix}.k{i:D2}").ToList();
        foreach (var k in keys)
        {
            TrackUiTranslationKey(k);
        }

        var plLangId = await Data.GetLanguageIdAsync("pl");
        var enLangId = await Data.GetLanguageIdAsync("en");
        var product = await Data.CreateProductAsync(name: $"CebulaWF_{Guid.NewGuid():N}"[..16]);

        // Ensure pre-existing PL keys have EN values so our 30 keys split deterministically into 25 + 5
        var tempFilledIds = new List<Guid>();
        await Persistence.ExecuteAsync(async db =>
        {
            var existingPlKeys = await db.UiTranslations.Where(t => t.LanguageId == plLangId).Select(t => t.Key).ToListAsync();
            var existingEnKeys = (await db.UiTranslations.Where(t => t.LanguageId == enLangId).Select(t => t.Key).ToListAsync()).ToHashSet();
            foreach (var missingKey in existingPlKeys.Where(k => !existingEnKeys.Contains(k)))
            {
                var row = new UiTranslation { Id = Guid.NewGuid(), LanguageId = enLangId, Key = missingKey, Value = $"Pre {missingKey}" };
                tempFilledIds.Add(row.Id);
                db.UiTranslations.Add(row);
            }
            await db.SaveChangesAsync();
        });

        await using var workflowFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["DEPLOY_SECRET"] = deploySecret,
            ["GROQ_API_KEY"] = "test-groq-key"
        });
        var (_, admin) = await CreateAdminClientAsync();
        using var adminClient = CreateClientForUser(admin, "Administrator", workflowFactory);

        // Seed 30 keys via X-Deploy-Secret
        using var catalogReq = new HttpRequestMessage(HttpMethod.Post, "/api/translations/sync-catalog")
        {
            Content = JsonContent.Create(new
            {
                keys = keys.Select(k => new { key = k, defaultValue = $"Polski {k}" }).ToArray(),
                pruneStale = false
            })
        };
        catalogReq.Headers.Add("X-Deploy-Secret", deploySecret);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.SendAsync(catalogReq)).StatusCode);

        // Warm GET /api/translations/en-US cache before partial AI sync
        using var warmResp = await adminClient.GetAsync("/api/translations/en-US");
        Assert.Equal(HttpStatusCode.OK, warmResp.StatusCode);

        var translatedUiKeys = new HashSet<string>(StringComparer.Ordinal);
        var chunkCounter = 0;
        var groq = workflowFactory.Services.GetRequiredService<FakeGroqClient>();
        groq.ChatResponder = req =>
        {
            if (req.SystemPrompt.Contains("software localizer", StringComparison.Ordinal))
            {
                var jsonStart = req.UserPrompt.IndexOf('{');
                var jsonEnd = req.UserPrompt.LastIndexOf('}');
                var chunkMap = JsonSerializer.Deserialize<Dictionary<string, string>>(req.UserPrompt[jsonStart..(jsonEnd + 1)])!;
                var matching = chunkMap.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();
                if (matching.Count > 0)
                {
                    chunkCounter++;
                    if (chunkCounter == 1)
                    {
                        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
                        foreach (var k in matching)
                        {
                            translatedUiKeys.Add(k);
                            dict[k] = $"English {k}";
                        }

                        return ServiceResult<string>.Success(JsonSerializer.Serialize(dict));
                    }

                    return ServiceResult<string>.Failure(ServiceError.External("Ai.UpstreamError", "Chunk 2 outage"));
                }

                return ServiceResult<string>.Success("{}");
            }

            if (req.UserPrompt.Contains(product.Id.ToString(), StringComparison.Ordinal))
            {
                return ServiceResult<string>.Success($$"""{"{{product.Id}}":"Onion WF"}""");
            }

            return ServiceResult<string>.Success("{}");
        };

        // Act
        using var syncAiResp = await adminClient.PostAsync("/api/translations/sync-ai", null);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(syncAiResp, HttpStatusCode.BadGateway, "Ai.UpstreamError");
        Assert.Equal(25, translatedUiKeys.Count);

        using var postDictResp = await adminClient.GetAsync("/api/translations/en-US");
        var postDict = JsonElement.Parse(await postDictResp.Content.ReadAsStringAsync());
        foreach (var k in translatedUiKeys)
        {
            Assert.Equal($"English {k}", postDict.GetProperty(k).GetString());
        }

        using var catalogSearchResp = await adminClient.GetAsync($"/api/catalog-products?query=Onion&lang=en-US");
        Assert.Equal(HttpStatusCode.OK, catalogSearchResp.StatusCode);
        Assert.Contains(
            JsonElement.Parse(await catalogSearchResp.Content.ReadAsStringAsync()).EnumerateArray(),
            p => p.GetProperty("id").GetGuid() == product.Id && p.GetProperty("name").GetString() == "Onion WF");

        if (tempFilledIds.Count > 0)
        {
            await Persistence.ExecuteAsync(db =>
                db.UiTranslations.Where(t => tempFilledIds.Contains(t.Id)).ExecuteDeleteAsync());
        }
    }
}

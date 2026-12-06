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

    /// <summary>
    /// Gdy produkty i kategorie posiadają już angielskie tłumaczenia w bazie, listy panelu admina dla Accept-Language: en prezentują angielskie nazwy, a uruchomienie AI Sync raportuje 0 rekordów do dosynchronizowania dla tych encji.
    /// </summary>
    [Fact]
    public async Task AdminPanelLocalization_EnglishAcceptLanguage_DisplaysTranslatedProductAndCategoryNamesAndAiSyncIsZero()
    {
        // Arrange
        var enLangId = await Data.GetLanguageIdAsync("en");
        var tag = $"ADMLOC_{Guid.NewGuid():N}"[..10];
        var category = await Data.CreateCategoryAsync(name: $"{tag} Warzywa");
        await Data.AddCategoryTranslationAsync(category.Id, enLangId, $"{tag} Vegetables");
        var product = await Data.CreateProductAsync(categoryId: category.Id, name: $"{tag} Marchew");
        await Data.AddProductTranslationAsync(product.Id, enLangId, $"{tag} Carrot");

        await using var workflowFactory = Factory.WithSettings(new Dictionary<string, string?>
        {
            ["GROQ_API_KEY"] = "test-groq-key"
        });
        var (_, admin) = await CreateAdminClientAsync();
        using var adminClient = CreateClientForUser(admin, "Administrator", workflowFactory);

        var groq = workflowFactory.Services.GetRequiredService<FakeGroqClient>();
        var promptedIds = new List<string>();
        groq.ChatResponder = req =>
        {
            promptedIds.Add(req.UserPrompt);
            return ServiceResult<string>.Success("{}");
        };

        // Act — 1. Trigger AI Sync and wait until finished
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

        // Act — 2. Fetch admin products & categories with Accept-Language: en
        using var productsReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/admin/catalog-products?search={Uri.EscapeDataString(tag)}");
        productsReq.Headers.AcceptLanguage.ParseAdd("en");
        using var productsResp = await adminClient.SendAsync(productsReq);

        using var categoriesReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/admin/categories?search={Uri.EscapeDataString(tag)}");
        categoriesReq.Headers.AcceptLanguage.ParseAdd("en");
        using var categoriesResp = await adminClient.SendAsync(categoriesReq);

        // Assert — already-translated records are not sent to AI Sync and are shown in EN in admin panel
        Assert.Equal("Completed", finalStatus.GetProperty("state").GetString());
        Assert.DoesNotContain(promptedIds, p => p.Contains(product.Id.ToString(), StringComparison.Ordinal));
        Assert.DoesNotContain(promptedIds, p => p.Contains(category.Id.ToString(), StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, productsResp.StatusCode);
        var returnedProduct = Assert.Single(
            JsonElement.Parse(await productsResp.Content.ReadAsStringAsync()).GetProperty("items").EnumerateArray(),
            p => p.GetProperty("id").GetGuid() == product.Id);
        Assert.Equal($"{tag} Carrot", returnedProduct.GetProperty("localizedName").GetString());
        Assert.Equal($"{tag} Vegetables", returnedProduct.GetProperty("localizedCategoryName").GetString());

        Assert.Equal(HttpStatusCode.OK, categoriesResp.StatusCode);
        var returnedCategory = Assert.Single(
            JsonElement.Parse(await categoriesResp.Content.ReadAsStringAsync()).GetProperty("items").EnumerateArray(),
            c => c.GetProperty("id").GetGuid() == category.Id);
        Assert.Equal($"{tag} Vegetables", returnedCategory.GetProperty("localizedName").GetString());
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Translations;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Ai;

public sealed class AiTranslationService : IAiTranslationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly GranaryDbContext _context;
    private readonly IGroqClient _groqClient;
    private readonly ILocalizationService _localizationService;

    public AiTranslationService(
        GranaryDbContext context,
        IGroqClient groqClient,
        ILocalizationService localizationService)
    {
        _context = context;
        _groqClient = groqClient;
        _localizationService = localizationService;
    }

    public async Task<ServiceResult<AiTranslationSyncResultDto>> SyncMissingTranslationsWithAiAsync(
        CancellationToken ct = default)
    {
        if (!_groqClient.IsConfigured)
        {
            return ServiceResult<AiTranslationSyncResultDto>.Failure(
                ServiceError.External("Ai.NotConfigured", "Brak skonfigurowanego klucza API Groq."));
        }

        var defaultLang = await _localizationService.GetDefaultLanguageAsync(ct);
        if (defaultLang is null)
        {
            return ServiceResult<AiTranslationSyncResultDto>.Failure(
                ServiceError.Unexpected("Localization.DefaultLanguageMissing", "Brak zdefiniowanego języka domyślnego."));
        }

        var targetLanguages = await _context.Languages
            .AsNoTracking()
            .Where(l => l.IsActive && l.Id != defaultLang.Id)
            .OrderBy(l => l.DisplayOrder)
            .ToListAsync(ct);

        if (targetLanguages.Count == 0)
        {
            return ServiceResult<AiTranslationSyncResultDto>.Success(
                new AiTranslationSyncResultDto(true, 0, "Brak aktywnych języków docelowych."));
        }

        var uiOutcome = await SyncUiTranslationsAsync(defaultLang.Id, targetLanguages, ct);
        var productsOutcome = await SyncProductsAsync(targetLanguages, ct);
        var categoriesOutcome = await SyncCategoriesAsync(targetLanguages, ct);
        var dietsOutcome = await SyncDietsAsync(targetLanguages, ct);
        var recipesOutcome = await SyncRecipesAsync(targetLanguages, ct);

        if (uiOutcome.AddedCount > 0)
        {
            await _localizationService.InvalidateUiDictionariesAsync(ct);
        }

        var firstError = uiOutcome.FirstError
            ?? productsOutcome.FirstError
            ?? categoriesOutcome.FirstError
            ?? dietsOutcome.FirstError
            ?? recipesOutcome.FirstError;

        if (firstError is not null)
        {
            return ServiceResult<AiTranslationSyncResultDto>.Failure(firstError);
        }

        var total = uiOutcome.AddedCount
            + productsOutcome.AddedCount
            + categoriesOutcome.AddedCount
            + dietsOutcome.AddedCount
            + recipesOutcome.AddedCount;

        var message = $"Synchronizacja zakończona: UI ({uiOutcome.AddedCount}), Produkty ({productsOutcome.AddedCount}), Kategorie ({categoriesOutcome.AddedCount}), Diety ({dietsOutcome.AddedCount}), Przepisy ({recipesOutcome.AddedCount}). Łącznie: {total}.";

        return ServiceResult<AiTranslationSyncResultDto>.Success(new AiTranslationSyncResultDto(
            true,
            total,
            message,
            uiOutcome.AddedCount,
            productsOutcome.AddedCount,
            categoriesOutcome.AddedCount,
            dietsOutcome.AddedCount,
            recipesOutcome.AddedCount));
    }

    private async Task<SyncOutcome> SyncUiTranslationsAsync(
        Guid defaultLangId,
        List<Language> targetLanguages,
        CancellationToken ct)
    {
        var baseTranslations = await _context.UiTranslations
            .AsNoTracking()
            .Where(t => t.LanguageId == defaultLangId)
            .ToDictionaryAsync(t => t.Key, t => t.Value, ct);

        if (baseTranslations.Count == 0)
        {
            return SyncOutcome.Empty;
        }

        var totalAdded = 0;
        ServiceError? firstError = null;

        foreach (var targetLang in targetLanguages)
        {
            var existingKeys = await _context.UiTranslations
                .Where(t => t.LanguageId == targetLang.Id)
                .Select(t => t.Key)
                .ToHashSetAsync(ct);

            var missing = baseTranslations
                .Where(pair => !existingKeys.Contains(pair.Key))
                .ToList();

            foreach (var chunk in missing.Chunk(25))
            {
                var chunkDict = chunk.ToDictionary(pair => pair.Key, pair => pair.Value);
                var systemPrompt = "You are a professional software localizer. Output only a raw valid JSON object. Keep keys unchanged. No markdown, no explanations.";
                var userPrompt = $"Translate the values of this JSON dictionary from Polish to {targetLang.Name} ({targetLang.Code}):\n{JsonSerializer.Serialize(chunkDict, JsonOptions)}";

                var groqResult = await _groqClient.CompleteChatJsonAsync<Dictionary<string, string?>>(
                    systemPrompt,
                    userPrompt,
                    maxTokens: 4096,
                    upstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia fraz UI.",
                    ct: ct);

                if (groqResult.IsFailure)
                {
                    firstError ??= groqResult.Error;
                    continue;
                }

                var chunkKeys = chunk.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
                var insertedInChunk = new HashSet<string>(StringComparer.Ordinal);
                var chunkAdded = 0;

                foreach (var (key, value) in groqResult.Data)
                {
                    if (string.IsNullOrWhiteSpace(value)
                        || !chunkKeys.Contains(key)
                        || !insertedInChunk.Add(key))
                    {
                        continue;
                    }

                    _context.UiTranslations.Add(new UiTranslation
                    {
                        Id = Guid.NewGuid(),
                        LanguageId = targetLang.Id,
                        Key = key,
                        Value = value.Trim()
                    });
                    chunkAdded++;
                }

                if (chunkAdded > 0)
                {
                    await _context.SaveChangesAsync(ct);
                    totalAdded += chunkAdded;
                }
            }
        }

        return new SyncOutcome(totalAdded, firstError);
    }

    private async Task<SyncOutcome> SyncProductsAsync(List<Language> targetLanguages, CancellationToken ct)
    {
        var totalAdded = 0;
        ServiceError? firstError = null;

        foreach (var targetLang in targetLanguages)
        {
            var missing = await _context.Products
                .AsNoTracking()
                .Where(p => p.CreatedByUserId == null && !p.Translations.Any(t => t.LanguageId == targetLang.Id))
                .Select(p => new NamedEntity(p.Id, p.Name))
                .ToListAsync(ct);

            var outcome = await TranslateNamedEntitiesForLanguageAsync(
                targetLang,
                missing,
                chunkSize: 35,
                entityPromptLabel: "grocery item names",
                upstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia produktów.",
                addEntity: (productId, name) => _context.ProductTranslations.Add(new ProductTranslation
                {
                    Id = Guid.NewGuid(),
                    ProductId = productId,
                    LanguageId = targetLang.Id,
                    Name = name
                }),
                ct);

            totalAdded += outcome.AddedCount;
            firstError ??= outcome.FirstError;
        }

        return new SyncOutcome(totalAdded, firstError);
    }

    private async Task<SyncOutcome> SyncCategoriesAsync(List<Language> targetLanguages, CancellationToken ct)
    {
        var totalAdded = 0;
        ServiceError? firstError = null;

        foreach (var targetLang in targetLanguages)
        {
            var missing = await _context.Categories
                .AsNoTracking()
                .Where(c => !c.Translations.Any(t => t.LanguageId == targetLang.Id))
                .Select(c => new NamedEntity(c.Id, c.Name))
                .ToListAsync(ct);

            var outcome = await TranslateNamedEntitiesForLanguageAsync(
                targetLang,
                missing,
                chunkSize: 25,
                entityPromptLabel: "grocery category names",
                upstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia kategorii.",
                addEntity: (categoryId, name) => _context.CategoryTranslations.Add(new CategoryTranslation
                {
                    Id = Guid.NewGuid(),
                    CategoryId = categoryId,
                    LanguageId = targetLang.Id,
                    Name = name.Length > 100 ? name[..100] : name
                }),
                ct);

            totalAdded += outcome.AddedCount;
            firstError ??= outcome.FirstError;
        }

        return new SyncOutcome(totalAdded, firstError);
    }

    private async Task<SyncOutcome> SyncDietsAsync(List<Language> targetLanguages, CancellationToken ct)
    {
        var totalAdded = 0;
        ServiceError? firstError = null;

        foreach (var targetLang in targetLanguages)
        {
            var missing = await _context.Diets
                .AsNoTracking()
                .Where(d => !d.Translations.Any(t => t.LanguageId == targetLang.Id))
                .Select(d => new NamedEntity(d.Id, d.Name))
                .ToListAsync(ct);

            var outcome = await TranslateNamedEntitiesForLanguageAsync(
                targetLang,
                missing,
                chunkSize: 25,
                entityPromptLabel: "dietary preference names",
                upstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia diet.",
                addEntity: (dietId, name) => _context.DietTranslations.Add(new DietTranslation
                {
                    DietId = dietId,
                    LanguageId = targetLang.Id,
                    Name = name
                }),
                ct);

            totalAdded += outcome.AddedCount;
            firstError ??= outcome.FirstError;
        }

        return new SyncOutcome(totalAdded, firstError);
    }

    private async Task<SyncOutcome> SyncRecipesAsync(List<Language> targetLanguages, CancellationToken ct)
    {
        var totalAdded = 0;
        ServiceError? firstError = null;

        foreach (var targetLang in targetLanguages)
        {
            var missing = await _context.Recipes
                .AsNoTracking()
                .Where(r => r.CreatedByUserId == null && !r.Translations.Any(t => t.LanguageId == targetLang.Id))
                .Select(r => new { r.Id, r.Title, r.Instructions })
                .ToListAsync(ct);

            foreach (var chunk in missing.Chunk(3))
            {
                var chunkDict = chunk.ToDictionary(
                    r => r.Id.ToString(),
                    r => new RecipeTranslationPayload(r.Title, r.Instructions));
                var systemPrompt = "You are a professional culinary chef and translator. Output only raw valid JSON object. Keep the GUID keys and object structure exactly as provided. No markdown.";
                var userPrompt = $"Translate the Title and Instructions of these recipes from Polish to {targetLang.Name} ({targetLang.Code}):\n{JsonSerializer.Serialize(chunkDict, JsonOptions)}";

                var groqResult = await _groqClient.CompleteChatJsonAsync<Dictionary<string, RecipeTranslationPayload?>>(
                    systemPrompt,
                    userPrompt,
                    maxTokens: 4096,
                    upstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia przepisów.",
                    ct: ct);

                if (groqResult.IsFailure)
                {
                    firstError ??= groqResult.Error;
                    continue;
                }

                var chunkIds = chunk.Select(r => r.Id).ToHashSet();
                var insertedIds = new HashSet<Guid>();
                var chunkAdded = 0;

                foreach (var (guidStr, payload) in groqResult.Data)
                {
                    if (payload is null
                        || string.IsNullOrWhiteSpace(payload.Title)
                        || !Guid.TryParse(guidStr, out var recipeId)
                        || !chunkIds.Contains(recipeId)
                        || !insertedIds.Add(recipeId))
                    {
                        continue;
                    }

                    _context.RecipeTranslations.Add(new RecipeTranslation
                    {
                        Id = Guid.NewGuid(),
                        RecipeId = recipeId,
                        LanguageId = targetLang.Id,
                        Title = payload.Title.Trim(),
                        Instructions = payload.Instructions ?? string.Empty
                    });
                    chunkAdded++;
                }

                if (chunkAdded > 0)
                {
                    await _context.SaveChangesAsync(ct);
                    totalAdded += chunkAdded;
                }
            }
        }

        return new SyncOutcome(totalAdded, firstError);
    }

    private async Task<SyncOutcome> TranslateNamedEntitiesForLanguageAsync(
        Language targetLang,
        List<NamedEntity> missing,
        int chunkSize,
        string entityPromptLabel,
        string upstreamErrorMessage,
        Action<Guid, string> addEntity,
        CancellationToken ct)
    {
        if (missing.Count == 0)
        {
            return SyncOutcome.Empty;
        }

        var totalAdded = 0;
        ServiceError? firstError = null;

        foreach (var chunk in missing.Chunk(chunkSize))
        {
            var chunkDict = chunk.ToDictionary(item => item.Id.ToString(), item => item.Name);
            var systemPrompt = $"You are a culinary translator. Output only raw valid JSON object mapping input GUID keys to translated {entityPromptLabel}. No markdown formatting, no explanations.";
            var userPrompt = $"Translate these {entityPromptLabel} from Polish to {targetLang.Name} ({targetLang.Code}). Keep the GUID keys exactly as provided:\n{JsonSerializer.Serialize(chunkDict, JsonOptions)}";

            var groqResult = await _groqClient.CompleteChatJsonAsync<Dictionary<string, string?>>(
                systemPrompt,
                userPrompt,
                maxTokens: 4096,
                upstreamErrorMessage: upstreamErrorMessage,
                ct: ct);

            if (groqResult.IsFailure)
            {
                firstError ??= groqResult.Error;
                continue;
            }

            var chunkIds = chunk.Select(item => item.Id).ToHashSet();
            var insertedIds = new HashSet<Guid>();
            var chunkAdded = 0;

            foreach (var (guidStr, translatedName) in groqResult.Data)
            {
                if (string.IsNullOrWhiteSpace(translatedName)
                    || !Guid.TryParse(guidStr, out var entityId)
                    || !chunkIds.Contains(entityId)
                    || !insertedIds.Add(entityId))
                {
                    continue;
                }

                addEntity(entityId, translatedName.Trim());
                chunkAdded++;
            }

            if (chunkAdded > 0)
            {
                await _context.SaveChangesAsync(ct);
                totalAdded += chunkAdded;
            }
        }

        return new SyncOutcome(totalAdded, firstError);
    }

    private readonly record struct SyncOutcome(int AddedCount, ServiceError? FirstError)
    {
        public static SyncOutcome Empty => new(0, null);
    }

    private readonly record struct NamedEntity(Guid Id, string Name);

    [method: JsonConstructor]
    private sealed record RecipeTranslationPayload(string Title, string? Instructions);
}

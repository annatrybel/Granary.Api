using System.Collections.ObjectModel;
using System.Text.Json;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Languages;
using Granary.Api.Models.Dto.Translations;
using Granary.Api.Services.Ai;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Granary.Api.Services.Localization;

public sealed class LocalizationService : ILocalizationService
{
    private const string ActiveLanguagesCacheKey = "localization:active-languages";
    private const string MainShoppingListUiKey = "shopping.mainListName";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly GranaryDbContext _context;
    private readonly IMemoryCache _cache;
    private readonly IGroqClient _groqClient;

    public LocalizationService(
        GranaryDbContext context,
        IMemoryCache cache,
        IGroqClient groqClient)
    {
        _context = context;
        _cache = cache;
        _groqClient = groqClient;
    }

    public async Task<IReadOnlyList<LanguageDto>> GetActiveLanguagesAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(ActiveLanguagesCacheKey, out IReadOnlyList<LanguageDto>? cached) && cached is not null)
        {
            return cached;
        }

        var languages = await _context.Languages
            .AsNoTracking()
            .Where(l => l.IsActive)
            .OrderBy(l => l.DisplayOrder)
            .Select(l => new LanguageDto(l.Id, l.Code, l.Name, l.FlagEmoji, l.IsDefault))
            .ToListAsync(ct);

        IReadOnlyList<LanguageDto> result = languages.AsReadOnly();
        if (languages.Count > 0)
        {
            _cache.Set(ActiveLanguagesCacheKey, result, CacheDuration);
        }

        return result;
    }

    public async Task<ResolvedLanguage> ResolveLanguageAsync(string? langCode, CancellationToken ct = default)
    {
        var (matched, fallback) = await ResolveLanguageCoreAsync(langCode, ct);
        return matched ?? fallback;
    }

    public async Task<ResolvedLanguage?> TryResolveActiveLanguageAsync(string? langCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(langCode))
        {
            return null;
        }

        var (matched, _) = await ResolveLanguageCoreAsync(langCode, ct);
        return matched;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetUiDictionaryAsync(string? langCode, CancellationToken ct = default)
    {
        var hasExplicitInput = !string.IsNullOrWhiteSpace(langCode);
        var (matched, fallback) = await ResolveLanguageCoreAsync(langCode, ct);

        if (hasExplicitInput && matched is null)
        {
            return ReadOnlyDictionary<string, string>.Empty;
        }

        var target = matched ?? fallback;
        if (target.Id == Guid.Empty)
        {
            return ReadOnlyDictionary<string, string>.Empty;
        }

        var defaultLangId = fallback.Id != Guid.Empty ? fallback.Id : (Guid?)null;
        return await GetMergedUiDictionaryForLanguageIdAsync(target.Id, defaultLangId, ct);
    }

    public async Task<string> GetMainShoppingListNameAsync(ResolvedLanguage language, CancellationToken ct = default)
    {
        if (language.Id != Guid.Empty)
        {
            var dict = await GetRawUiDictionaryForLanguageIdAsync(language.Id, ct);
            if (dict.TryGetValue(MainShoppingListUiKey, out var localized) && !string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }
        }

        return language.Code.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? "Main List"
            : "Główna lista";
    }

    public async Task<ServiceResult<SyncTranslationsResultDto>> SyncUiCatalogKeysAsync(
        SyncTranslationsPayloadDto payload,
        CancellationToken ct = default)
    {
        if (payload is null)
        {
            return ServiceResult<SyncTranslationsResultDto>.Validation(
                "Localization.InvalidPayload",
                "Brak danych synchronizacji tłumaczeń.");
        }

        var defaultLang = await GetDefaultLanguageAsync(ct);
        if (defaultLang is null)
        {
            return ServiceResult<SyncTranslationsResultDto>.Failure(
                ServiceError.Unexpected("Localization.DefaultLanguageMissing", "Brak zdefiniowanego języka domyślnego w tabeli Languages."));
        }

        var incomingMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in (payload.Keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k.Key)))
        {
            var cleanKey = item.Key.Trim();
            if (!incomingMap.ContainsKey(cleanKey))
            {
                incomingMap[cleanKey] = (item.DefaultValue ?? string.Empty).Trim();
            }
        }

        var existingDefaultRows = await _context.UiTranslations
            .Where(t => t.LanguageId == defaultLang.Id)
            .ToDictionaryAsync(t => t.Key, t => t, ct);

        var added = 0;
        var changedKeys = new List<string>();

        foreach (var (cleanKey, cleanValue) in incomingMap)
        {
            if (existingDefaultRows.TryGetValue(cleanKey, out var existing))
            {
                if (!string.Equals(existing.Value, cleanValue, StringComparison.Ordinal))
                {
                    existing.Value = cleanValue;
                    changedKeys.Add(cleanKey);
                }
            }
            else
            {
                _context.UiTranslations.Add(new UiTranslation
                {
                    Id = Guid.NewGuid(),
                    LanguageId = defaultLang.Id,
                    Key = cleanKey,
                    Value = cleanValue
                });
                added++;
            }
        }

        if (changedKeys.Count > 0)
        {
            var staleForeignRows = await _context.UiTranslations
                .Where(t => changedKeys.Contains(t.Key) && t.LanguageId != defaultLang.Id)
                .ToListAsync(ct);

            if (staleForeignRows.Count > 0)
            {
                _context.UiTranslations.RemoveRange(staleForeignRows);
            }
        }

        var pruned = 0;
        if (payload.PruneStale)
        {
            var staleKeys = existingDefaultRows.Keys
                .Where(k => !incomingMap.ContainsKey(k))
                .ToList();

            if (staleKeys.Count > 0)
            {
                var obsoleteRows = await _context.UiTranslations
                    .Where(t => staleKeys.Contains(t.Key))
                    .ToListAsync(ct);

                _context.UiTranslations.RemoveRange(obsoleteRows);
                pruned = staleKeys.Count;
            }
        }

        await _context.SaveChangesAsync(ct);
        await InvalidateUiDictionariesAsync(ct);

        return ServiceResult<SyncTranslationsResultDto>.Success(new SyncTranslationsResultDto
        {
            Added = added,
            Updated = changedKeys.Count,
            Pruned = pruned
        });
    }

    public async Task<ServiceResult<AiTranslationSyncResultDto>> SyncMissingTranslationsWithAiAsync(
        CancellationToken ct = default)
    {
        if (!_groqClient.IsConfigured)
        {
            return ServiceResult<AiTranslationSyncResultDto>.Failure(
                ServiceError.External("Ai.NotConfigured", "Brak skonfigurowanego klucza API Groq."));
        }

        var defaultLang = await GetDefaultLanguageAsync(ct);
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

        var uiOutcome = await SyncUiWithAiAsync(defaultLang.Id, targetLanguages, ct);
        var productsOutcome = await SyncProductsWithAiAsync(targetLanguages, ct);
        var categoriesOutcome = await SyncCategoriesWithAiAsync(targetLanguages, ct);
        var dietsOutcome = await SyncDietsWithAiAsync(targetLanguages, ct);
        var recipesOutcome = await SyncRecipesWithAiAsync(targetLanguages, ct);

        if (uiOutcome.AddedCount > 0)
        {
            await InvalidateUiDictionariesAsync(ct);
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

        var uiCount = uiOutcome.AddedCount;
        var productsCount = productsOutcome.AddedCount;
        var categoriesCount = categoriesOutcome.AddedCount;
        var dietsCount = dietsOutcome.AddedCount;
        var recipesCount = recipesOutcome.AddedCount;
        var total = uiCount + productsCount + categoriesCount + dietsCount + recipesCount;

        return ServiceResult<AiTranslationSyncResultDto>.Success(new AiTranslationSyncResultDto(
            true,
            total,
            $"Synchronizacja zakończona: UI ({uiCount}), Produkty ({productsCount}), Kategorie ({categoriesCount}), Diety ({dietsCount}), Przepisy ({recipesCount}). Łącznie: {total}.",
            uiCount,
            productsCount,
            categoriesCount,
            dietsCount,
            recipesCount));
    }

    private async Task<DomainSyncOutcome> SyncUiWithAiAsync(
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
            return new DomainSyncOutcome(0, null);
        }

        return await RunAiTranslationChunksAsync(
            targetLanguages,
            new AiChunkJob<KeyValuePair<string, string>, string?>(
                ChunkSize: 25,
                UpstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia fraz UI.",
                LoadMissingAsync: async (lang, token) =>
                {
                    var existingKeys = await _context.UiTranslations
                        .Where(t => t.LanguageId == lang.Id)
                        .Select(t => t.Key)
                        .ToHashSetAsync(token);

                    return baseTranslations
                        .Where(p => !existingKeys.Contains(p.Key))
                        .ToList();
                },
                BuildPrompts: (targetLang, chunk) =>
                {
                    var chunkDict = chunk.ToDictionary(k => k.Key, v => v.Value);
                    var systemPrompt = "You are a professional software localizer. Output only a raw valid JSON object. Keep keys unchanged. No markdown, no explanations.";
                    var userPrompt = $@"Translate the values of this JSON dictionary from Polish to {targetLang.Name} ({targetLang.Code}):
{JsonSerializer.Serialize(chunkDict, JsonOptions)}";
                    return (systemPrompt, userPrompt);
                },
                ApplyChunkTranslations: (targetLang, chunk, translations) =>
                {
                    var chunkKeys = chunk.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
                    var insertedInChunk = new HashSet<string>(StringComparer.Ordinal);
                    var added = 0;

                    foreach (var (key, val) in translations)
                    {
                        if (string.IsNullOrWhiteSpace(val)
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
                            Value = val.Trim()
                        });
                        added++;
                    }

                    return added;
                }),
            ct);
    }

    private Task<DomainSyncOutcome> SyncProductsWithAiAsync(
        List<Language> targetLanguages,
        CancellationToken ct)
        => SyncGuidNamedTranslationsAsync(
            targetLanguages,
            new GuidTranslationSpec(
                ChunkSize: 35,
                EntityPromptLabel: "grocery item names",
                UpstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia produktów.",
                LoadMissingAsync: (langId, token) => _context.Products
                    .AsNoTracking()
                    .Where(p => p.CreatedByUserId == null && !p.Translations.Any(t => t.LanguageId == langId))
                    .Select(p => new GuidNamePair(p.Id, p.Name))
                    .ToListAsync(token),
                AddTranslation: (productId, langId, translatedName) =>
                    _context.ProductTranslations.Add(new ProductTranslation
                    {
                        Id = Guid.NewGuid(),
                        ProductId = productId,
                        LanguageId = langId,
                        Name = translatedName
                    })),
            ct);

    private Task<DomainSyncOutcome> SyncCategoriesWithAiAsync(
        List<Language> targetLanguages,
        CancellationToken ct)
        => SyncGuidNamedTranslationsAsync(
            targetLanguages,
            new GuidTranslationSpec(
                ChunkSize: 25,
                EntityPromptLabel: "grocery category names",
                UpstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia kategorii.",
                LoadMissingAsync: (langId, token) => _context.Categories
                    .AsNoTracking()
                    .Where(c => !c.Translations.Any(t => t.LanguageId == langId))
                    .Select(c => new GuidNamePair(c.Id, c.Name))
                    .ToListAsync(token),
                AddTranslation: (categoryId, langId, translatedName) =>
                    _context.CategoryTranslations.Add(new CategoryTranslation
                    {
                        Id = Guid.NewGuid(),
                        CategoryId = categoryId,
                        LanguageId = langId,
                        Name = translatedName.Length > 100 ? translatedName[..100] : translatedName
                    })),
            ct);

    private Task<DomainSyncOutcome> SyncDietsWithAiAsync(
        List<Language> targetLanguages,
        CancellationToken ct)
        => SyncGuidNamedTranslationsAsync(
            targetLanguages,
            new GuidTranslationSpec(
                ChunkSize: 25,
                EntityPromptLabel: "dietary preference names",
                UpstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia diet.",
                LoadMissingAsync: (langId, token) => _context.Diets
                    .AsNoTracking()
                    .Where(d => !d.Translations.Any(t => t.LanguageId == langId))
                    .Select(d => new GuidNamePair(d.Id, d.Name))
                    .ToListAsync(token),
                AddTranslation: (dietId, langId, translatedName) =>
                    _context.DietTranslations.Add(new DietTranslation
                    {
                        DietId = dietId,
                        LanguageId = langId,
                        Name = translatedName
                    })),
            ct);

    private Task<DomainSyncOutcome> SyncGuidNamedTranslationsAsync(
        List<Language> targetLanguages,
        GuidTranslationSpec spec,
        CancellationToken ct)
        => RunAiTranslationChunksAsync(
            targetLanguages,
            new AiChunkJob<GuidNamePair, string?>(
                ChunkSize: spec.ChunkSize,
                UpstreamErrorMessage: spec.UpstreamErrorMessage,
                LoadMissingAsync: (lang, token) => spec.LoadMissingAsync(lang.Id, token),
                BuildPrompts: (targetLang, chunk) =>
                {
                    var chunkDict = chunk.ToDictionary(item => item.Id.ToString(), item => item.Name);
                    var systemPrompt = $"You are a culinary translator. Output only raw valid JSON object mapping input GUID keys to translated {spec.EntityPromptLabel}. No markdown formatting, no explanations.";
                    var userPrompt = $@"Translate these {spec.EntityPromptLabel} from Polish to {targetLang.Name} ({targetLang.Code}). Keep the GUID keys exactly as provided:
{JsonSerializer.Serialize(chunkDict, JsonOptions)}";
                    return (systemPrompt, userPrompt);
                },
                ApplyChunkTranslations: (targetLang, chunk, translations) =>
                {
                    var chunkIds = chunk.Select(item => item.Id).ToHashSet();
                    var insertedIds = new HashSet<Guid>();
                    var added = 0;

                    foreach (var (guidStr, translatedName) in translations)
                    {
                        if (string.IsNullOrWhiteSpace(translatedName)
                            || !Guid.TryParse(guidStr, out var entityId)
                            || !chunkIds.Contains(entityId)
                            || !insertedIds.Add(entityId))
                        {
                            continue;
                        }

                        spec.AddTranslation(entityId, targetLang.Id, translatedName.Trim());
                        added++;
                    }

                    return added;
                }),
            ct);

    private Task<DomainSyncOutcome> SyncRecipesWithAiAsync(
        List<Language> targetLanguages,
        CancellationToken ct)
        => RunAiTranslationChunksAsync(
            targetLanguages,
            new AiChunkJob<RecipeSourcePair, RecipeTranslationPayload?>(
                ChunkSize: 3,
                UpstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia przepisów.",
                LoadMissingAsync: (lang, token) => _context.Recipes
                    .AsNoTracking()
                    .Where(r => r.CreatedByUserId == null && !r.Translations.Any(t => t.LanguageId == lang.Id))
                    .Select(r => new RecipeSourcePair(r.Id, r.Title, r.Instructions))
                    .ToListAsync(token),
                BuildPrompts: (targetLang, chunk) =>
                {
                    var chunkDict = chunk.ToDictionary(
                        r => r.Id.ToString(),
                        r => new RecipeTranslationPayload(r.Title, r.Instructions));
                    var systemPrompt = "You are a professional culinary chef and translator. Output only raw valid JSON object. Keep the GUID keys and object structure exactly as provided. No markdown.";
                    var userPrompt = $@"Translate the Title and Instructions of these recipes from Polish to {targetLang.Name} ({targetLang.Code}):
{JsonSerializer.Serialize(chunkDict, JsonOptions)}";
                    return (systemPrompt, userPrompt);
                },
                ApplyChunkTranslations: (targetLang, chunk, translations) =>
                {
                    var chunkIds = chunk.Select(r => r.Id).ToHashSet();
                    var insertedIds = new HashSet<Guid>();
                    var added = 0;

                    foreach (var (guidStr, payload) in translations)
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
                        added++;
                    }

                    return added;
                }),
            ct);

    private async Task<DomainSyncOutcome> RunAiTranslationChunksAsync<TItem, TResponse>(
        List<Language> targetLanguages,
        AiChunkJob<TItem, TResponse> job,
        CancellationToken ct)
    {
        var totalAdded = 0;
        ServiceError? firstError = null;

        foreach (var targetLang in targetLanguages)
        {
            var missing = await job.LoadMissingAsync(targetLang, ct);
            if (missing.Count == 0)
            {
                continue;
            }

            foreach (var chunk in missing.Chunk(job.ChunkSize))
            {
                var (systemPrompt, userPrompt) = job.BuildPrompts(targetLang, chunk);
                var groqResult = await _groqClient.CompleteChatJsonAsync<Dictionary<string, TResponse>>(
                    systemPrompt,
                    userPrompt,
                    maxTokens: 4096,
                    upstreamErrorMessage: job.UpstreamErrorMessage,
                    ct: ct);

                if (groqResult.IsFailure)
                {
                    firstError ??= groqResult.Error;
                    continue;
                }

                var chunkAdded = job.ApplyChunkTranslations(targetLang, chunk, groqResult.Data);
                if (chunkAdded > 0)
                {
                    await _context.SaveChangesAsync(ct);
                    totalAdded += chunkAdded;
                }
            }
        }

        return new DomainSyncOutcome(totalAdded, firstError);
    }

    private async Task<(ResolvedLanguage? Matched, ResolvedLanguage Fallback)> ResolveLanguageCoreAsync(
        string? langCode,
        CancellationToken ct)
    {
        var languages = await GetActiveLanguagesAsync(ct);
        if (languages.Count == 0)
        {
            return (null, new ResolvedLanguage(Guid.Empty, "pl", true));
        }

        var defaultDto = SelectDefaultLanguage(languages);
        var fallback = new ResolvedLanguage(defaultDto.Id, defaultDto.Code, defaultDto.IsDefault);

        if (string.IsNullOrWhiteSpace(langCode))
        {
            return (fallback, fallback);
        }

        var normalized = langCode.Trim().ToLowerInvariant();
        var exact = languages.FirstOrDefault(l =>
            string.Equals(l.Code.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return (new ResolvedLanguage(exact.Id, exact.Code, exact.IsDefault), fallback);
        }

        var requestedPrimary = ExtractPrimarySubtag(normalized);
        if (!string.IsNullOrEmpty(requestedPrimary))
        {
            var subtagMatch = languages.FirstOrDefault(l =>
                string.Equals(ExtractPrimarySubtag(l.Code.Trim()), requestedPrimary, StringComparison.OrdinalIgnoreCase));
            if (subtagMatch is not null)
            {
                return (new ResolvedLanguage(subtagMatch.Id, subtagMatch.Code, subtagMatch.IsDefault), fallback);
            }
        }

        return (null, fallback);
    }

    private async Task<IReadOnlyDictionary<string, string>> GetMergedUiDictionaryForLanguageIdAsync(
        Guid targetLanguageId,
        Guid? defaultLanguageId,
        CancellationToken ct)
    {
        var cacheKey = GetUiDictionaryCacheKey(targetLanguageId);
        if (_cache.TryGetValue(cacheKey, out IReadOnlyDictionary<string, string>? cached) && cached is not null)
        {
            return cached;
        }

        var merged = new Dictionary<string, string>(StringComparer.Ordinal);

        if (defaultLanguageId is { } defId && defId != Guid.Empty && defId != targetLanguageId)
        {
            var defaultEntries = await GetRawUiDictionaryForLanguageIdAsync(defId, ct);
            foreach (var entry in defaultEntries)
            {
                merged[entry.Key] = entry.Value;
            }
        }

        var targetEntries = await GetRawUiDictionaryForLanguageIdAsync(targetLanguageId, ct);
        foreach (var entry in targetEntries)
        {
            merged[entry.Key] = entry.Value;
        }

        IReadOnlyDictionary<string, string> readOnly = new ReadOnlyDictionary<string, string>(merged);
        _cache.Set(cacheKey, readOnly, CacheDuration);
        return readOnly;
    }

    private async Task<IReadOnlyDictionary<string, string>> GetRawUiDictionaryForLanguageIdAsync(
        Guid languageId,
        CancellationToken ct)
    {
        var cacheKey = GetRawUiDictionaryCacheKey(languageId);
        if (_cache.TryGetValue(cacheKey, out IReadOnlyDictionary<string, string>? cached) && cached is not null)
        {
            return cached;
        }

        var entries = await _context.UiTranslations
            .AsNoTracking()
            .Where(t => t.LanguageId == languageId)
            .Select(t => new { t.Key, t.Value })
            .ToListAsync(ct);

        var dict = new Dictionary<string, string>(entries.Count, StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            dict[entry.Key] = entry.Value;
        }

        IReadOnlyDictionary<string, string> readOnly = new ReadOnlyDictionary<string, string>(dict);
        _cache.Set(cacheKey, readOnly, CacheDuration);
        return readOnly;
    }

    private async Task InvalidateUiDictionariesAsync(CancellationToken ct)
    {
        var languageIds = await _context.Languages
            .AsNoTracking()
            .Select(l => l.Id)
            .ToListAsync(ct);

        foreach (var languageId in languageIds)
        {
            _cache.Remove(GetUiDictionaryCacheKey(languageId));
            _cache.Remove(GetRawUiDictionaryCacheKey(languageId));
        }
    }

    private async Task<ResolvedLanguage?> GetDefaultLanguageAsync(CancellationToken ct)
    {
        var active = await GetActiveLanguagesAsync(ct);
        if (active.Count > 0)
        {
            var dto = SelectDefaultLanguage(active);
            return new ResolvedLanguage(dto.Id, dto.Code, dto.IsDefault);
        }

        var fallbackEntity = await _context.Languages
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.IsDefault || l.Code == "pl", ct);

        return fallbackEntity is null
            ? null
            : new ResolvedLanguage(fallbackEntity.Id, fallbackEntity.Code, fallbackEntity.IsDefault);
    }

    private static LanguageDto SelectDefaultLanguage(IReadOnlyList<LanguageDto> languages)
        => languages.FirstOrDefault(l => l.IsDefault)
           ?? languages.FirstOrDefault(l => l.Code.Equals("pl", StringComparison.OrdinalIgnoreCase))
           ?? languages[0];

    private static string GetUiDictionaryCacheKey(Guid languageId)
        => $"localization:ui-dict:{languageId:N}";

    private static string GetRawUiDictionaryCacheKey(Guid languageId)
        => $"localization:ui-dict-raw:{languageId:N}";

    private static string ExtractPrimarySubtag(string normalizedCode)
    {
        var separatorIndex = normalizedCode.IndexOfAny(['-', '_']);
        return separatorIndex > 0 ? normalizedCode[..separatorIndex] : normalizedCode;
    }

    private sealed record DomainSyncOutcome(int AddedCount, ServiceError? FirstError);

    private sealed record AiChunkJob<TItem, TResponse>(
        int ChunkSize,
        string UpstreamErrorMessage,
        Func<Language, CancellationToken, Task<List<TItem>>> LoadMissingAsync,
        Func<Language, TItem[], (string SystemPrompt, string UserPrompt)> BuildPrompts,
        Func<Language, TItem[], Dictionary<string, TResponse>, int> ApplyChunkTranslations);

    private sealed record GuidTranslationSpec(
        int ChunkSize,
        string EntityPromptLabel,
        string UpstreamErrorMessage,
        Func<Guid, CancellationToken, Task<List<GuidNamePair>>> LoadMissingAsync,
        Action<Guid, Guid, string> AddTranslation);

    private sealed record GuidNamePair(Guid Id, string Name);

    private sealed record RecipeSourcePair(Guid Id, string Title, string? Instructions);

    [method: System.Text.Json.Serialization.JsonConstructor]
    private sealed record RecipeTranslationPayload(string Title, string? Instructions);
}

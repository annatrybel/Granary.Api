using System.Collections.ObjectModel;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Languages;
using Granary.Api.Models.Dto.Translations;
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

    private readonly GranaryDbContext _context;
    private readonly IMemoryCache _cache;

    public LocalizationService(GranaryDbContext context, IMemoryCache cache)
    {
        _context = context;
        _cache = cache;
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
        var languages = await GetActiveLanguagesAsync(ct);
        if (languages.Count == 0)
        {
            return new ResolvedLanguage(Guid.Empty, "pl", true);
        }

        if (!string.IsNullOrWhiteSpace(langCode))
        {
            var matched = FindMatchingLanguage(languages, langCode);
            if (matched is not null)
            {
                return ToResolvedLanguage(matched);
            }
        }

        return ToResolvedLanguage(SelectDefaultLanguage(languages));
    }

    public async Task<ResolvedLanguage?> TryResolveActiveLanguageAsync(string? langCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(langCode))
        {
            return null;
        }

        var languages = await GetActiveLanguagesAsync(ct);
        var matched = FindMatchingLanguage(languages, langCode);
        return matched is null ? null : ToResolvedLanguage(matched);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetUiDictionaryAsync(string? langCode, CancellationToken ct = default)
    {
        var languages = await GetActiveLanguagesAsync(ct);
        if (languages.Count == 0)
        {
            return ReadOnlyDictionary<string, string>.Empty;
        }

        var defaultLang = SelectDefaultLanguage(languages);
        LanguageDto? targetLang;

        if (string.IsNullOrWhiteSpace(langCode))
        {
            targetLang = defaultLang;
        }
        else
        {
            targetLang = FindMatchingLanguage(languages, langCode);
            if (targetLang is null)
            {
                return ReadOnlyDictionary<string, string>.Empty;
            }
        }

        return await GetMergedUiDictionaryForLanguageIdAsync(targetLang.Id, defaultLang.Id, ct);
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
            incomingMap.TryAdd(cleanKey, (item.DefaultValue ?? string.Empty).Trim());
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

    public async Task<ResolvedLanguage?> GetDefaultLanguageAsync(CancellationToken ct = default)
    {
        var active = await GetActiveLanguagesAsync(ct);
        if (active.Count > 0)
        {
            return ToResolvedLanguage(SelectDefaultLanguage(active));
        }

        var fallbackEntity = await _context.Languages
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.IsDefault || l.Code == "pl", ct);

        return fallbackEntity is null
            ? null
            : new ResolvedLanguage(fallbackEntity.Id, fallbackEntity.Code, fallbackEntity.IsDefault);
    }

    public async Task InvalidateUiDictionariesAsync(CancellationToken ct = default)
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

    private async Task<IReadOnlyDictionary<string, string>> GetMergedUiDictionaryForLanguageIdAsync(
        Guid targetLanguageId,
        Guid defaultLanguageId,
        CancellationToken ct)
    {
        var cacheKey = GetUiDictionaryCacheKey(targetLanguageId);
        if (_cache.TryGetValue(cacheKey, out IReadOnlyDictionary<string, string>? cached) && cached is not null)
        {
            return cached;
        }

        var merged = new Dictionary<string, string>(StringComparer.Ordinal);

        if (defaultLanguageId != Guid.Empty && defaultLanguageId != targetLanguageId)
        {
            var defaultEntries = await GetRawUiDictionaryForLanguageIdAsync(defaultLanguageId, ct);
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

    private static LanguageDto? FindMatchingLanguage(IReadOnlyList<LanguageDto> languages, string langCode)
    {
        var normalized = langCode.Trim().ToLowerInvariant();
        var exact = languages.FirstOrDefault(l =>
            string.Equals(l.Code.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var requestedPrimary = ExtractPrimarySubtag(normalized);
        if (string.IsNullOrEmpty(requestedPrimary))
        {
            return null;
        }

        return languages.FirstOrDefault(l =>
            string.Equals(ExtractPrimarySubtag(l.Code.Trim()), requestedPrimary, StringComparison.OrdinalIgnoreCase));
    }

    private static LanguageDto SelectDefaultLanguage(IReadOnlyList<LanguageDto> languages)
        => languages.FirstOrDefault(l => l.IsDefault)
           ?? languages.FirstOrDefault(l => l.Code.Equals("pl", StringComparison.OrdinalIgnoreCase))
           ?? languages[0];

    private static ResolvedLanguage ToResolvedLanguage(LanguageDto dto)
        => new(dto.Id, dto.Code, dto.IsDefault);

    private static string GetUiDictionaryCacheKey(Guid languageId)
        => $"localization:ui-dict:{languageId:N}";

    private static string GetRawUiDictionaryCacheKey(Guid languageId)
        => $"localization:ui-dict-raw:{languageId:N}";

    private static string ExtractPrimarySubtag(string normalizedCode)
    {
        var separatorIndex = normalizedCode.IndexOfAny(['-', '_']);
        return separatorIndex > 0 ? normalizedCode[..separatorIndex] : normalizedCode;
    }
}

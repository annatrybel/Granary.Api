using Granary.Api.Models;
using Granary.Api.Models.Dto.Languages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Granary.Api.Services.Localization;

public sealed class LocalizationService : ILocalizationService
{
    private const string ActiveLanguagesCacheKey = "localization:active-languages";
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

    public Task<string> GetMainShoppingListNameAsync(ResolvedLanguage language, CancellationToken ct = default)
        => Task.FromResult(BackendResources.ForLanguage(language.Code).MainShoppingListName);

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
            : new ResolvedLanguage(fallbackEntity.Id, fallbackEntity.Code, fallbackEntity.IsDefault, fallbackEntity.Name);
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
        => new(dto.Id, dto.Code, dto.IsDefault, dto.Name);

    private static string ExtractPrimarySubtag(string normalizedCode)
    {
        var separatorIndex = normalizedCode.IndexOfAny(['-', '_']);
        return separatorIndex > 0 ? normalizedCode[..separatorIndex] : normalizedCode;
    }
}

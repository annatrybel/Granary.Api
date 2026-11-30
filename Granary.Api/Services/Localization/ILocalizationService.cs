using Granary.Api.Models.Dto.Languages;
using Granary.Api.Models.Dto.Translations;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Localization;

public sealed record ResolvedLanguage(Guid Id, string Code, bool IsDefault);

public interface ILocalizationService
{
    Task<IReadOnlyList<LanguageDto>> GetActiveLanguagesAsync(CancellationToken ct = default);

    Task<ResolvedLanguage> ResolveLanguageAsync(string? langCode, CancellationToken ct = default);

    Task<ResolvedLanguage?> TryResolveActiveLanguageAsync(string? langCode, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, string>> GetUiDictionaryAsync(string? langCode, CancellationToken ct = default);

    Task<string> GetMainShoppingListNameAsync(ResolvedLanguage language, CancellationToken ct = default);

    Task<ServiceResult<SyncTranslationsResultDto>> SyncUiCatalogKeysAsync(
        SyncTranslationsPayloadDto payload,
        CancellationToken ct = default);

    Task<ResolvedLanguage?> GetDefaultLanguageAsync(CancellationToken ct = default);

    Task InvalidateUiDictionariesAsync(CancellationToken ct = default);
}

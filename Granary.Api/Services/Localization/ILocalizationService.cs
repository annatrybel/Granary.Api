using Granary.Api.Models.Dto.Languages;

namespace Granary.Api.Services.Localization;

public sealed record ResolvedLanguage(Guid Id, string Code, bool IsDefault, string Name = "Polski");

public interface ILocalizationService
{
    Task<IReadOnlyList<LanguageDto>> GetActiveLanguagesAsync(CancellationToken ct = default);

    Task<ResolvedLanguage> ResolveLanguageAsync(string? langCode, CancellationToken ct = default);

    Task<ResolvedLanguage?> TryResolveActiveLanguageAsync(string? langCode, CancellationToken ct = default);

    Task<string> GetMainShoppingListNameAsync(ResolvedLanguage language, CancellationToken ct = default);

    Task<ResolvedLanguage?> GetDefaultLanguageAsync(CancellationToken ct = default);
}

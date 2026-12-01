using Granary.Api.Models.Dto.Translations;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Ai;

public interface IAiTranslationService
{
    Task<ServiceResult<AiTranslationSyncResultDto>> SyncMissingTranslationsWithAiAsync(
        Action<AiTranslationSyncProgress>? onProgress = null,
        CancellationToken ct = default);
}

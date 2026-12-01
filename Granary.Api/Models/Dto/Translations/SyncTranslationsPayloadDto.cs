namespace Granary.Api.Models.Dto.Translations;

public enum AiTranslationSyncState
{
    Idle,
    Queued,
    Running,
    Completed,
    CompletedWithErrors,
    Failed
}

public sealed record AiTranslationSyncProgress(
    string Stage,
    int ProductsCount,
    int CategoriesCount,
    int DietsCount,
    int RecipesCount,
    IReadOnlyList<string> Errors);

public sealed record AiTranslationSyncResultDto(
    bool Success,
    int Count,
    string Message,
    int ProductsCount = 0,
    int CategoriesCount = 0,
    int DietsCount = 0,
    int RecipesCount = 0,
    IReadOnlyList<string>? Errors = null);

public sealed record AiTranslationSyncStatusDto(
    Guid? JobId,
    AiTranslationSyncState State,
    string? CurrentStage,
    int ProductsCount,
    int CategoriesCount,
    int DietsCount,
    int RecipesCount,
    int TotalCount,
    string? Message,
    IReadOnlyList<string> Errors,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc);

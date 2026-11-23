namespace Granary.Api.IntegrationTests.Base;

public sealed class EntityCleanupTracker
{
    public HashSet<Guid> UserIds { get; } = [];
    public HashSet<Guid> ProductIds { get; } = [];
    public HashSet<Guid> RecipeIds { get; } = [];
    public HashSet<Guid> CategoryIds { get; } = [];
    public HashSet<Guid> ShoppingListIds { get; } = [];
    public HashSet<Guid> LanguageIds { get; } = [];
    public HashSet<(Guid DietId, Guid LanguageId)> DietTranslations { get; } = [];
    public HashSet<(Guid CategoryId, Guid LanguageId)> CategoryTranslations { get; } = [];
    public HashSet<string> UiTranslationKeys { get; } = new(StringComparer.Ordinal);
}

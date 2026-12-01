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
    private const int ProductNameMaxLength = 200;
    private const int RecipeTitleMaxLength = 200;
    private const int CategoryNameMaxLength = 100;
    private const int DietNameMaxLength = 100;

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
        Action<AiTranslationSyncProgress>? onProgress = null,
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
                new AiTranslationSyncResultDto(true, 0, "Brak aktywnych języków docelowych.", Errors: []));
        }

        var state = new SyncAccumulator(onProgress);

        state.SetStage("products");
        await SyncProductsAsync(defaultLang, targetLanguages, state, ct);

        state.SetStage("categories");
        await SyncCategoriesAsync(defaultLang, targetLanguages, state, ct);

        state.SetStage("diets");
        await SyncDietsAsync(defaultLang, targetLanguages, state, ct);

        state.SetStage("recipes");
        await SyncRecipesAsync(defaultLang, targetLanguages, state, ct);

        var total = state.ProductsCount + state.CategoriesCount + state.DietsCount + state.RecipesCount;
        var hasErrors = state.Errors.Count > 0;
        var message = $"Synchronizacja zakończona: Produkty ({state.ProductsCount}), Kategorie ({state.CategoriesCount}), Diety ({state.DietsCount}), Przepisy ({state.RecipesCount}). Łącznie: {total}.";

        return ServiceResult<AiTranslationSyncResultDto>.Success(new AiTranslationSyncResultDto(
            !hasErrors,
            total,
            message,
            state.ProductsCount,
            state.CategoriesCount,
            state.DietsCount,
            state.RecipesCount,
            state.Errors.AsReadOnly()));
    }

    private async Task SyncProductsAsync(
        ResolvedLanguage sourceLang,
        List<Language> targetLanguages,
        SyncAccumulator state,
        CancellationToken ct)
    {
        foreach (var targetLang in targetLanguages)
        {
            var missing = await _context.Products
                .AsNoTracking()
                .Where(p => p.CreatedByUserId == null && !p.Translations.Any(t => t.LanguageId == targetLang.Id))
                .Select(p => new NamedEntity(p.Id, p.Name))
                .ToListAsync(ct);

            await TranslateNamedEntitiesForLanguageAsync(
                sourceLang,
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
                    Name = Truncate(name, ProductNameMaxLength)
                }),
                onChunkSaved: added => state.AddProducts(added),
                onError: err => state.AddError(err),
                ct);
        }
    }

    private async Task SyncCategoriesAsync(
        ResolvedLanguage sourceLang,
        List<Language> targetLanguages,
        SyncAccumulator state,
        CancellationToken ct)
    {
        foreach (var targetLang in targetLanguages)
        {
            var missing = await _context.Categories
                .AsNoTracking()
                .Where(c => !c.Translations.Any(t => t.LanguageId == targetLang.Id))
                .Select(c => new NamedEntity(c.Id, c.Name))
                .ToListAsync(ct);

            await TranslateNamedEntitiesForLanguageAsync(
                sourceLang,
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
                    Name = Truncate(name, CategoryNameMaxLength)
                }),
                onChunkSaved: added => state.AddCategories(added),
                onError: err => state.AddError(err),
                ct);
        }
    }

    private async Task SyncDietsAsync(
        ResolvedLanguage sourceLang,
        List<Language> targetLanguages,
        SyncAccumulator state,
        CancellationToken ct)
    {
        foreach (var targetLang in targetLanguages)
        {
            var missing = await _context.Diets
                .AsNoTracking()
                .Where(d => !d.Translations.Any(t => t.LanguageId == targetLang.Id))
                .Select(d => new NamedEntity(d.Id, d.Name))
                .ToListAsync(ct);

            await TranslateNamedEntitiesForLanguageAsync(
                sourceLang,
                targetLang,
                missing,
                chunkSize: 25,
                entityPromptLabel: "dietary preference names",
                upstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia diet.",
                addEntity: (dietId, name) => _context.DietTranslations.Add(new DietTranslation
                {
                    DietId = dietId,
                    LanguageId = targetLang.Id,
                    Name = Truncate(name, DietNameMaxLength)
                }),
                onChunkSaved: added => state.AddDiets(added),
                onError: err => state.AddError(err),
                ct);
        }
    }

    private async Task SyncRecipesAsync(
        ResolvedLanguage sourceLang,
        List<Language> targetLanguages,
        SyncAccumulator state,
        CancellationToken ct)
    {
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
                var userPrompt = $"Translate the Title and Instructions of these recipes from {sourceLang.Name} ({sourceLang.Code}) to {targetLang.Name} ({targetLang.Code}):\n{JsonSerializer.Serialize(chunkDict, JsonOptions)}";

                var groqResult = await _groqClient.CompleteChatJsonAsync<Dictionary<string, RecipeTranslationPayload?>>(
                    systemPrompt,
                    userPrompt,
                    maxTokens: 4096,
                    upstreamErrorMessage: "Błąd komunikacji z modelem AI podczas tłumaczenia przepisów.",
                    ct: ct);

                if (groqResult.IsFailure)
                {
                    state.AddError($"[{targetLang.Code}/recipes] {groqResult.Error.Description}");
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
                        Title = Truncate(payload.Title.Trim(), RecipeTitleMaxLength),
                        Instructions = payload.Instructions ?? string.Empty
                    });
                    chunkAdded++;
                }

                if (chunkAdded > 0)
                {
                    await _context.SaveChangesAsync(ct);
                    state.AddRecipes(chunkAdded);
                }
            }
        }
    }

    private async Task TranslateNamedEntitiesForLanguageAsync(
        ResolvedLanguage sourceLang,
        Language targetLang,
        List<NamedEntity> missing,
        int chunkSize,
        string entityPromptLabel,
        string upstreamErrorMessage,
        Action<Guid, string> addEntity,
        Action<int> onChunkSaved,
        Action<string> onError,
        CancellationToken ct)
    {
        if (missing.Count == 0)
        {
            return;
        }

        foreach (var chunk in missing.Chunk(chunkSize))
        {
            var chunkDict = chunk.ToDictionary(item => item.Id.ToString(), item => item.Name);
            var systemPrompt = $"You are a culinary translator. Output only raw valid JSON object mapping input GUID keys to translated {entityPromptLabel}. No markdown formatting, no explanations.";
            var userPrompt = $"Translate these {entityPromptLabel} from {sourceLang.Name} ({sourceLang.Code}) to {targetLang.Name} ({targetLang.Code}). Keep the GUID keys exactly as provided:\n{JsonSerializer.Serialize(chunkDict, JsonOptions)}";

            var groqResult = await _groqClient.CompleteChatJsonAsync<Dictionary<string, string?>>(
                systemPrompt,
                userPrompt,
                maxTokens: 4096,
                upstreamErrorMessage: upstreamErrorMessage,
                ct: ct);

            if (groqResult.IsFailure)
            {
                onError($"[{targetLang.Code}/{entityPromptLabel}] {groqResult.Error.Description}");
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
                onChunkSaved(chunkAdded);
            }
        }
    }

    private static string Truncate(string value, int maxLength)
        => value.Length > maxLength ? value[..maxLength] : value;

    private sealed class SyncAccumulator(Action<AiTranslationSyncProgress>? onProgress)
    {
        private string _stage = "products";
        public int ProductsCount { get; private set; }
        public int CategoriesCount { get; private set; }
        public int DietsCount { get; private set; }
        public int RecipesCount { get; private set; }
        public List<string> Errors { get; } = [];

        public void SetStage(string stage)
        {
            _stage = stage;
            Report();
        }

        public void AddProducts(int count)
        {
            ProductsCount += count;
            Report();
        }

        public void AddCategories(int count)
        {
            CategoriesCount += count;
            Report();
        }

        public void AddDiets(int count)
        {
            DietsCount += count;
            Report();
        }

        public void AddRecipes(int count)
        {
            RecipesCount += count;
            Report();
        }

        public void AddError(string error)
        {
            Errors.Add(error);
            Report();
        }

        private void Report() =>
            onProgress?.Invoke(new AiTranslationSyncProgress(
                _stage,
                ProductsCount,
                CategoriesCount,
                DietsCount,
                RecipesCount,
                Errors.ToArray()));
    }

    private readonly record struct NamedEntity(Guid Id, string Name);

    [method: JsonConstructor]
    private sealed record RecipeTranslationPayload(string Title, string? Instructions);
}

using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Models.Enums;
using Granary.Api.Services.Catalog;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Pantry;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Recipes
{
    public class RecipeService : IRecipeService
    {
        private readonly GranaryDbContext _context;
        private readonly ILocalizationService _localizationService;
        private readonly IPantryItemService _pantryService;
        private readonly ICatalogProductService _catalogService;
        private readonly IFileStorageService _fileStorageService;
        private readonly TimeProvider _timeProvider;

        public RecipeService(
            GranaryDbContext context,
            ILocalizationService localizationService,
            IPantryItemService pantryService,
            ICatalogProductService catalogService,
            IFileStorageService fileStorageService,
            TimeProvider timeProvider)
        {
            _context = context;
            _localizationService = localizationService;
            _pantryService = pantryService;
            _catalogService = catalogService;
            _fileStorageService = fileStorageService;
            _timeProvider = timeProvider;
        }

        public async Task<ServiceResult<IEnumerable<DietDto>>> GetDietsAsync(string lang = "pl", CancellationToken ct = default)
        {
            var diets = await RecipeDomainHelpers.GetLocalizedDietsAsync(_context, _localizationService, lang, ct);
            return ServiceResult<IEnumerable<DietDto>>.Success(diets);
        }

        public async Task<ServiceResult<PagedResult<RecipeMatchDto>>> GetFilteredRecipesAsync(
            Guid userId,
            RecipeFilterQueryDto filter,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var page = Math.Max(1, filter.Page);
            var pageSize = filter.PageSize < 1 ? 20 : Math.Clamp(filter.PageSize, 1, 100);

            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;
            var targetProductIds = ParseProductIds(filter.Items);
            var recipesQuery = BuildFilteredRecipesQuery(userId, filter, targetProductIds);

            var totalCount = await recipesQuery.CountAsync(ct);
            if (totalCount == 0)
            {
                return ServiceResult<PagedResult<RecipeMatchDto>>.Success(new PagedResult<RecipeMatchDto>
                {
                    Items = [],
                    TotalCount = 0,
                    Page = page,
                    PageSize = pageSize
                });
            }

            var pagedScores = await FetchPagedScoredRecipesAsync(
                recipesQuery, userId, targetLangId, targetProductIds, filter.SortBy, page, pageSize, ct);

            if (pagedScores.Count == 0)
            {
                return ServiceResult<PagedResult<RecipeMatchDto>>.Success(new PagedResult<RecipeMatchDto>
                {
                    Items = [],
                    TotalCount = totalCount,
                    Page = page,
                    PageSize = pageSize
                });
            }

            var items = await BuildRecipeMatchDtosAsync(pagedScores, userId, targetLangId, targetProductIds, ct);

            return ServiceResult<PagedResult<RecipeMatchDto>>.Success(new PagedResult<RecipeMatchDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            });
        }

        private static HashSet<Guid> ParseProductIds(string? rawItems)
            => string.IsNullOrWhiteSpace(rawItems)
                ? []
                : rawItems.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => Guid.TryParse(s, out var id) ? id : Guid.Empty)
                    .Where(id => id != Guid.Empty)
                    .ToHashSet();

        private IQueryable<Recipe> BuildFilteredRecipesQuery(
            Guid userId,
            RecipeFilterQueryDto filter,
            HashSet<Guid> targetProductIds)
        {
            var recipesQuery = _context.Recipes
                .AsNoTracking()
                .Where(r => r.CreatedByUserId == null || r.CreatedByUserId == userId);

            if (filter.DietId.HasValue && filter.DietId.Value != Guid.Empty)
            {
                var dietId = filter.DietId.Value;
                recipesQuery = recipesQuery.Where(r => r.RecipeDiets.Any(rd => rd.DietId == dietId));
            }

            if (targetProductIds.Count > 0)
            {
                var targetList = targetProductIds.ToList();
                recipesQuery = recipesQuery.Where(r => r.Ingredients.Any(i => targetList.Contains(i.ProductId)));
            }

            var scope = filter.Scope?.Trim().ToLowerInvariant();
            recipesQuery = scope switch
            {
                "favorites" => recipesQuery.Where(r => _context.UserRecipeInteractions.Any(x => x.UserId == userId && x.RecipeId == r.Id && x.IsFavorite)),
                "custom" => recipesQuery.Where(r => r.CreatedByUserId == userId),
                _ => recipesQuery
            };

            recipesQuery = recipesQuery.WhereMatchesSearch(filter.Query);

            if (filter.MaxTime > 0)
            {
                var maxTime = filter.MaxTime.Value;
                recipesQuery = recipesQuery.Where(r => r.PrepTimeMinutes <= maxTime);
            }

            return recipesQuery;
        }

        private async Task<List<ScoredRecipeRow>> FetchPagedScoredRecipesAsync(
            IQueryable<Recipe> recipesQuery,
            Guid userId,
            Guid targetLangId,
            HashSet<Guid> targetProductIds,
            string? sortByRaw,
            int page,
            int pageSize,
            CancellationToken ct)
        {
            var expiringThreshold = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime).AddDays(3);
            var targetProductIdList = targetProductIds.ToList();
            var hasSelectedItemsFilter = targetProductIdList.Count > 0;

            var rankedQuery = recipesQuery
                .Select(r => new
                {
                    r.Id,
                    DisplayTitle = r.Translations
                        .Where(t => t.LanguageId == targetLangId)
                        .Select(t => t.Title)
                        .FirstOrDefault() ?? r.Title,
                    r.ImageUrl,
                    r.PrepTimeMinutes,
                    r.Servings,
                    r.Calories,
                    IsCustom = r.CreatedByUserId == userId,
                    RequiredCount = r.Ingredients.Count(i => !i.IsOptional && !i.Product.Category.IsPantryStaple),
                    OwnedCount = r.Ingredients.Count(i =>
                        !i.IsOptional &&
                        !i.Product.Category.IsPantryStaple &&
                        _context.PantryItems.Any(pi =>
                            pi.UserId == userId &&
                            pi.Status == PantryItemStatus.Active &&
                            pi.ProductId == i.ProductId)),
                    ExpiringSavedCount = r.Ingredients.Count(i =>
                        !i.IsOptional &&
                        !i.Product.Category.IsPantryStaple &&
                        _context.PantryItems.Any(pi =>
                            pi.UserId == userId &&
                            pi.Status == PantryItemStatus.Active &&
                            pi.ProductId == i.ProductId &&
                            pi.ExpirationDate <= expiringThreshold)),
                    SelectedUsedCount = hasSelectedItemsFilter
                        ? r.Ingredients.Count(i =>
                            !i.IsOptional &&
                            !i.Product.Category.IsPantryStaple &&
                            targetProductIdList.Contains(i.ProductId))
                        : 0
                })
                .Select(x => new ScoredRecipeRow
                {
                    Id = x.Id,
                    DisplayTitle = x.DisplayTitle,
                    ImageUrl = x.ImageUrl,
                    PrepTimeMinutes = x.PrepTimeMinutes,
                    Servings = x.Servings,
                    Calories = x.Calories,
                    IsCustom = x.IsCustom,
                    RequiredCount = x.RequiredCount,
                    OwnedCount = x.OwnedCount,
                    ExpiringSavedCount = x.ExpiringSavedCount,
                    SelectedUsedCount = x.SelectedUsedCount,
                    CanBeCookedNow = x.RequiredCount == x.OwnedCount,
                    MatchPercentage = x.RequiredCount == 0
                        ? 100
                        : (int)Math.Round(x.OwnedCount * 100.0 / x.RequiredCount)
                });

            var sortBy = sortByRaw?.Trim().ToLowerInvariant();
            var orderedQuery = hasSelectedItemsFilter
                ? rankedQuery
                    .OrderByDescending(x => x.SelectedUsedCount)
                    .ThenByDescending(x => x.CanBeCookedNow)
                    .ThenByDescending(x => x.MatchPercentage)
                    .ThenBy(x => x.DisplayTitle)
                    .ThenBy(x => x.Id)
                : sortBy switch
                {
                    "time" => rankedQuery
                        .OrderBy(x => x.PrepTimeMinutes)
                        .ThenBy(x => x.DisplayTitle)
                        .ThenBy(x => x.Id),
                    "calories" => rankedQuery
                        .OrderBy(x => x.Calories == null)
                        .ThenBy(x => x.Calories)
                        .ThenBy(x => x.DisplayTitle)
                        .ThenBy(x => x.Id),
                    _ => rankedQuery
                        .OrderByDescending(x => x.CanBeCookedNow)
                        .ThenByDescending(x => x.ExpiringSavedCount)
                        .ThenByDescending(x => x.MatchPercentage)
                        .ThenBy(x => x.DisplayTitle)
                        .ThenBy(x => x.Id)
                };

            return await orderedQuery
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);
        }

        private async Task<List<RecipeMatchDto>> BuildRecipeMatchDtosAsync(
            List<ScoredRecipeRow> pagedScores,
            Guid userId,
            Guid targetLangId,
            HashSet<Guid> targetProductIds,
            CancellationToken ct)
        {
            var pagedIds = pagedScores.Select(x => x.Id).ToList();

            var pagedIngredients = await _context.RecipeIngredients
                .AsNoTracking()
                .Where(i => pagedIds.Contains(i.RecipeId) && !i.IsOptional && !i.Product.Category.IsPantryStaple)
                .Select(i => new
                {
                    i.RecipeId,
                    i.ProductId,
                    i.Quantity,
                    i.Unit,
                    ProductName = i.Product.Translations
                        .Where(pt => pt.LanguageId == targetLangId)
                        .Select(pt => pt.Name)
                        .FirstOrDefault() ?? i.Product.Name,
                    IsOwned = _context.PantryItems.Any(pi =>
                        pi.UserId == userId &&
                        pi.Status == PantryItemStatus.Active &&
                        pi.ProductId == i.ProductId)
                })
                .ToListAsync(ct);

            var pagedDiets = await _context.RecipeDiets
                .AsNoTracking()
                .Where(rd => pagedIds.Contains(rd.RecipeId))
                .OrderBy(rd => rd.Diet.DisplayOrder)
                .Select(rd => new
                {
                    rd.RecipeId,
                    Diet = new DietDto
                    {
                        Id = rd.Diet.Id,
                        Code = rd.Diet.Code,
                        Name = rd.Diet.Translations
                            .Where(t => t.LanguageId == targetLangId)
                            .Select(t => t.Name)
                            .FirstOrDefault() ?? rd.Diet.Name
                    }
                })
                .ToListAsync(ct);

            var favoriteRecipeIds = (await _context.UserRecipeInteractions
                .AsNoTracking()
                .Where(x => x.UserId == userId && pagedIds.Contains(x.RecipeId) && x.IsFavorite)
                .Select(x => x.RecipeId)
                .ToListAsync(ct))
                .ToHashSet();

            var ingredientsByRecipe = pagedIngredients
                .GroupBy(i => i.RecipeId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var dietsByRecipe = pagedDiets
                .GroupBy(d => d.RecipeId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Diet).ToList());

            var items = new List<RecipeMatchDto>(pagedScores.Count);
            foreach (var score in pagedScores)
            {
                ingredientsByRecipe.TryGetValue(score.Id, out var recipeIngredients);
                recipeIngredients ??= [];

                var owned = recipeIngredients
                    .Where(i => i.IsOwned)
                    .OrderByDescending(i => targetProductIds.Contains(i.ProductId))
                    .ThenBy(i => i.ProductName)
                    .ToList();

                var missing = recipeIngredients
                    .Where(i => !i.IsOwned)
                    .OrderBy(i => i.ProductName)
                    .Select(i => new MissingIngredientDto
                    {
                        ProductId = i.ProductId,
                        ProductName = i.ProductName ?? "Składnik",
                        Quantity = i.Quantity,
                        Unit = i.Unit
                    })
                    .ToList();

                dietsByRecipe.TryGetValue(score.Id, out var diets);

                items.Add(new RecipeMatchDto
                {
                    RecipeId = score.Id,
                    Title = score.DisplayTitle,
                    ImageUrl = score.ImageUrl,
                    PrepTimeMinutes = score.PrepTimeMinutes,
                    Servings = score.Servings,
                    Calories = score.Calories,
                    Diets = diets ?? [],
                    MatchPercentage = score.MatchPercentage,
                    OwnedIngredientsCount = score.OwnedCount,
                    TotalIngredientsCount = score.RequiredCount,
                    ExpiringIngredientsSaved = score.ExpiringSavedCount,
                    CanBeCookedNow = score.CanBeCookedNow,
                    IsFavorite = favoriteRecipeIds.Contains(score.Id),
                    IsCustom = score.IsCustom,
                    UsedIngredientsSummary = string.Join(", ", owned.Take(3).Select(i => i.ProductName)),
                    MissingIngredients = missing
                });
            }

            return items;
        }

        private sealed class ScoredRecipeRow
        {
            public Guid Id { get; init; }
            public string DisplayTitle { get; init; } = string.Empty;
            public string? ImageUrl { get; init; }
            public int PrepTimeMinutes { get; init; }
            public int Servings { get; init; }
            public int? Calories { get; init; }
            public bool IsCustom { get; init; }
            public int RequiredCount { get; init; }
            public int OwnedCount { get; init; }
            public int ExpiringSavedCount { get; init; }
            public int SelectedUsedCount { get; init; }
            public bool CanBeCookedNow { get; init; }
            public int MatchPercentage { get; init; }
        }

        public async Task<ServiceResult<RecipeDetailDto>> GetByIdAsync(
            Guid userId,
            Guid recipeId,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var recipe = await _context.Recipes
                .AsNoTracking()
                .Where(r => r.Id == recipeId && (r.CreatedByUserId == null || r.CreatedByUserId == userId))
                .Select(r => new RecipeDetailDto
                {
                    Id = r.Id,
                    Title = r.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Title).FirstOrDefault() ?? r.Title,
                    Instructions = r.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Instructions).FirstOrDefault() ?? r.Instructions,
                    ImageUrl = r.ImageUrl,
                    PrepTimeMinutes = r.PrepTimeMinutes,
                    Servings = r.Servings,
                    Calories = r.Calories,
                    Diets = r.RecipeDiets
                        .OrderBy(rd => rd.Diet.DisplayOrder)
                        .Select(rd => new DietDto
                        {
                            Id = rd.Diet.Id,
                            Code = rd.Diet.Code,
                            Name = rd.Diet.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? rd.Diet.Name
                        }).ToList(),
                    IsFavorite = _context.UserRecipeInteractions.Any(x => x.UserId == userId && x.RecipeId == r.Id && x.IsFavorite),
                    UserVote = _context.UserRecipeInteractions.Where(x => x.UserId == userId && x.RecipeId == r.Id).Select(x => x.Vote).FirstOrDefault(),
                    LikesCount = _context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.Vote == true),
                    DislikesCount = _context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.Vote == false),
                    IsCustom = r.CreatedByUserId == userId,
                    Ingredients = r.Ingredients.Select(i => new RecipeIngredientDto
                    {
                        ProductId = i.ProductId,
                        ProductName = i.Product.Translations.Where(pt => pt.LanguageId == targetLangId).Select(pt => pt.Name).FirstOrDefault() ?? i.Product.Name,
                        Quantity = i.Quantity,
                        Unit = i.Unit,
                        IsOptional = i.IsOptional,
                        IsOwnedInPantry = _context.PantryItems.Any(pi => pi.UserId == userId && pi.Status == PantryItemStatus.Active && pi.ProductId == i.ProductId)
                    }).ToList()
                })
                .FirstOrDefaultAsync(ct);

            return recipe != null
                ? ServiceResult<RecipeDetailDto>.Success(recipe)
                : ServiceResult<RecipeDetailDto>.NotFound("Recipe.NotFound", "Nie znaleziono wybranego przepisu.");
        }

        public async Task<ServiceResult<bool>> ToggleFavoriteAsync(Guid userId, Guid recipeId, CancellationToken ct = default)
        {
            var recipeExists = await _context.Recipes
                .AnyAsync(r => r.Id == recipeId && (r.CreatedByUserId == null || r.CreatedByUserId == userId), ct);

            if (!recipeExists)
                return ServiceResult<bool>.NotFound("Recipe.NotFound", "Przepis nie istnieje.");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var interaction = await _context.UserRecipeInteractions
                .FirstOrDefaultAsync(x => x.UserId == userId && x.RecipeId == recipeId, ct);

            if (interaction == null)
            {
                _context.UserRecipeInteractions.Add(new UserRecipeInteraction
                {
                    UserId = userId,
                    RecipeId = recipeId,
                    IsFavorite = true,
                    FavoritedAt = now,
                    UpdatedAt = now
                });
                await _context.SaveChangesAsync(ct);
                return ServiceResult<bool>.Success(true);
            }

            interaction.IsFavorite = !interaction.IsFavorite;
            interaction.FavoritedAt = interaction.IsFavorite ? now : null;
            interaction.UpdatedAt = now;

            if (!interaction.IsFavorite && interaction.Vote == null)
                _context.UserRecipeInteractions.Remove(interaction);

            await _context.SaveChangesAsync(ct);
            return ServiceResult<bool>.Success(interaction.IsFavorite);
        }

        public async Task<ServiceResult<VoteResultDto>> VoteRecipeAsync(
            Guid userId,
            Guid recipeId,
            bool isLike,
            CancellationToken ct = default)
        {
            var recipeOwner = await _context.Recipes
                .AsNoTracking()
                .Where(r => r.Id == recipeId && (r.CreatedByUserId == null || r.CreatedByUserId == userId))
                .Select(r => new { r.CreatedByUserId })
                .FirstOrDefaultAsync(ct);

            if (recipeOwner == null)
                return ServiceResult<VoteResultDto>.NotFound("Recipe.NotFound", "Nie znaleziono wybranego przepisu.");

            if (recipeOwner.CreatedByUserId != null)
                return ServiceResult<VoteResultDto>.Validation("Recipe.VoteOnlyOfficial", "Głosowanie jest dostępne wyłącznie dla oficjalnych dań systemowych.");

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var interaction = await _context.UserRecipeInteractions
                .FirstOrDefaultAsync(x => x.UserId == userId && x.RecipeId == recipeId, ct);

            if (interaction == null)
            {
                interaction = new UserRecipeInteraction { UserId = userId, RecipeId = recipeId };
                _context.UserRecipeInteractions.Add(interaction);
            }

            interaction.Vote = interaction.Vote == isLike ? null : isLike;
            interaction.VotedAt = interaction.Vote.HasValue ? now : null;
            interaction.UpdatedAt = now;

            if (!interaction.IsFavorite && interaction.Vote == null)
                _context.UserRecipeInteractions.Remove(interaction);

            await _context.SaveChangesAsync(ct);

            var votes = await _context.UserRecipeInteractions
                .AsNoTracking()
                .Where(x => x.RecipeId == recipeId && x.Vote != null)
                .Select(x => x.Vote)
                .ToListAsync(ct);

            return ServiceResult<VoteResultDto>.Success(new VoteResultDto
            {
                LikesCount = votes.Count(v => v == true),
                DislikesCount = votes.Count(v => v == false),
                UserVote = interaction.Vote
            });
        }

        public async Task<ServiceResult<IEnumerable<DeductedIngredientDto>>> CookRecipeAsync(
            Guid userId,
            Guid recipeId,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var recipe = await _context.Recipes
                .AsNoTracking()
                .Include(r => r.Ingredients)
                    .ThenInclude(i => i.Product)
                        .ThenInclude(p => p.Category)
                .Include(r => r.Ingredients)
                    .ThenInclude(i => i.Product)
                        .ThenInclude(p => p.Translations)
                .FirstOrDefaultAsync(r => r.Id == recipeId && (r.CreatedByUserId == null || r.CreatedByUserId == userId), ct);

            if (recipe == null)
                return ServiceResult<IEnumerable<DeductedIngredientDto>>.NotFound("Recipe.NotFound", "Nie znaleziono wybranego przepisu.");

            var requirements = recipe.Ingredients
                .Where(i => !i.IsOptional && !i.Product.Category.IsPantryStaple)
                .Select(i =>
                {
                    var translation = i.Product.Translations.FirstOrDefault(t => t.LanguageId == targetLangId);
                    var requiredInProductUnit = UnitNormalization.ConvertQuantity(i.Quantity, i.Unit, i.Product.Unit);
                    return new PantryIngredientRequirement(
                        i.ProductId,
                        requiredInProductUnit,
                        translation?.Name ?? i.Product.Name,
                        i.Product.Unit);
                })
                .ToList();

            if (requirements.Count == 0)
            {
                return ServiceResult<IEnumerable<DeductedIngredientDto>>.Success(Enumerable.Empty<DeductedIngredientDto>());
            }

            var deductResult = await _pantryService.DeductIngredientsFifoAsync(userId, requirements, ct);
            return deductResult.IsSuccess
                ? ServiceResult<IEnumerable<DeductedIngredientDto>>.Success(deductResult.Data)
                : ServiceResult<IEnumerable<DeductedIngredientDto>>.Failure(deductResult.Error);
        }

        public async Task<ServiceResult<RecipeDetailDto>> CreateCustomRecipeAsync(
            Guid userId,
            CreateCustomRecipeDto dto,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(dto.Title))
                return ServiceResult<RecipeDetailDto>.Validation("Recipe.TitleRequired", "Nazwa przepisu nie może być pusta.");

            var dietError = await RecipeDomainHelpers.ValidateDietIdsAsync(_context, dto.DietIds, ct);
            if (dietError != null)
                return ServiceResult<RecipeDetailDto>.Failure(dietError);

            var imageResult = await _fileStorageService.ProcessImageAsync(dto.ImageUrl, null, "recipes", ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<RecipeDetailDto>.Failure(imageResult.Error);
            }

            var recipeId = Guid.NewGuid();
            var ingredientsResult = await BuildCustomIngredientsAsync(recipeId, dto, userId, ct);
            if (ingredientsResult.IsFailure)
            {
                if (_fileStorageService.IsManagedUrl(imageResult.Data))
                {
                    await _fileStorageService.DeleteFileAsync(imageResult.Data, ct);
                }

                return ServiceResult<RecipeDetailDto>.Failure(ingredientsResult.Error);
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;

            var recipe = new Recipe
            {
                Id = recipeId,
                Title = dto.Title.Trim(),
                ImageUrl = imageResult.Data,
                Instructions = RecipeDomainHelpers.FormatInstructions(dto.Steps),
                PrepTimeMinutes = dto.PrepTimeMinutes > 0 ? dto.PrepTimeMinutes : 15,
                Servings = dto.Servings > 0 ? dto.Servings : 1,
                Calories = dto.Calories,
                CreatedByUserId = userId,
                CreatedAt = now,
                Ingredients = ingredientsResult.Data,
                RecipeDiets = RecipeDomainHelpers.BuildRecipeDiets(recipeId, dto.DietIds)
            };

            _context.Recipes.Add(recipe);

            await _context.SaveChangesAsync(ct);
            return await GetByIdAsync(userId, recipe.Id, ct: ct);
        }

        public async Task<ServiceResult<RecipeDetailDto>> UpdateCustomRecipeAsync(
            Guid userId,
            Guid recipeId,
            CreateCustomRecipeDto dto,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(dto.Title))
                return ServiceResult<RecipeDetailDto>.Validation("Recipe.TitleRequired", "Nazwa przepisu nie może być pusta.");

            var recipe = await _context.Recipes
                .Include(r => r.Ingredients)
                .Include(r => r.RecipeDiets)
                .FirstOrDefaultAsync(r => r.Id == recipeId, ct);

            if (recipe == null)
                return ServiceResult<RecipeDetailDto>.NotFound("Recipe.NotFound", "Przepis nie istnieje.");

            if (recipe.CreatedByUserId != userId)
                return ServiceResult<RecipeDetailDto>.Failure(Errors.CommonErrors.Forbidden("Brak uprawnień do edycji tego przepisu."));

            var dietError = await RecipeDomainHelpers.ValidateDietIdsAsync(_context, dto.DietIds, ct);
            if (dietError != null)
                return ServiceResult<RecipeDetailDto>.Failure(dietError);

            var previousProductIds = recipe.Ingredients
                .Select(i => i.ProductId)
                .Distinct()
                .ToList();

            var newIngredientsResult = await BuildCustomIngredientsAsync(recipe.Id, dto, userId, ct);
            if (newIngredientsResult.IsFailure)
            {
                return ServiceResult<RecipeDetailDto>.Failure(newIngredientsResult.Error);
            }

            var imageResult = await _fileStorageService.ProcessImageAsync(dto.ImageUrl, recipe.ImageUrl, "recipes", ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<RecipeDetailDto>.Failure(imageResult.Error);
            }

            recipe.ImageUrl = imageResult.Data;
            recipe.Title = dto.Title.Trim();
            recipe.Instructions = RecipeDomainHelpers.FormatInstructions(dto.Steps, recipe.Instructions);
            recipe.PrepTimeMinutes = dto.PrepTimeMinutes > 0 ? dto.PrepTimeMinutes : recipe.PrepTimeMinutes;
            recipe.Servings = dto.Servings > 0 ? dto.Servings : recipe.Servings;
            recipe.Calories = dto.Calories;

            _context.RecipeIngredients.RemoveRange(recipe.Ingredients);
            _context.RecipeIngredients.AddRange(newIngredientsResult.Data);

            _context.RecipeDiets.RemoveRange(recipe.RecipeDiets);
            var newDiets = RecipeDomainHelpers.BuildRecipeDiets(recipe.Id, dto.DietIds);
            if (newDiets.Count > 0)
            {
                _context.RecipeDiets.AddRange(newDiets);
            }

            await _context.SaveChangesAsync(ct);

            await _catalogService.TryCleanupOrphanedCustomProductsAsync(previousProductIds, userId, ct);

            return await GetByIdAsync(userId, recipe.Id, ct: ct);
        }

        public async Task<ServiceResult<bool>> DeleteRecipeAsync(Guid userId, Guid recipeId, CancellationToken ct = default)
        {
            var recipe = await _context.Recipes
                .Include(r => r.Ingredients)
                .Include(r => r.Translations)
                .Include(r => r.RecipeDiets)
                .FirstOrDefaultAsync(r => r.Id == recipeId, ct);

            if (recipe == null)
                return ServiceResult<bool>.NotFound("Recipe.NotFound", "Przepis nie istnieje.");

            if (recipe.CreatedByUserId != userId)
                return ServiceResult<bool>.Failure(Errors.CommonErrors.Forbidden("Brak uprawnień do usunięcia tego przepisu."));

            var ingredientProductIds = recipe.Ingredients.Select(i => i.ProductId).Distinct().ToList();

            await RecipeDomainHelpers.DeleteRecipeCascadeAsync(_context, _fileStorageService, recipe, ct);
            await _catalogService.TryCleanupOrphanedCustomProductsAsync(ingredientProductIds, userId, ct);

            return ServiceResult<bool>.Success(true);
        }

        private async Task<ServiceResult<List<RecipeIngredient>>> BuildCustomIngredientsAsync(
            Guid recipeId,
            CreateCustomRecipeDto dto,
            Guid userId,
            CancellationToken ct)
        {
            var validInputs = (dto.Ingredients ?? [])
                .Where(i => !string.IsNullOrWhiteSpace(i.Name))
                .Select(i =>
                {
                    var (parsedQty, parsedUnit) = RecipeDomainHelpers.ParseQuantityAndUnit(i.Quantity);
                    return (Dto: i, Qty: parsedQty, Unit: parsedUnit);
                })
                .ToList();

            if (validInputs.Count == 0)
            {
                return ServiceResult<List<RecipeIngredient>>.Success([]);
            }

            var explicitIds = validInputs
                .Where(x => x.Dto.ProductId is { } pid && pid != Guid.Empty)
                .Select(x => x.Dto.ProductId!.Value)
                .Distinct()
                .ToList();

            var visibleExplicitProductIds = explicitIds.Count > 0
                ? await _catalogService.GetVisibleProductIdsAsync(explicitIds, userId, ct)
                : new HashSet<Guid>();

            var unresolvedIndexes = new List<int>();
            var resolutionRequests = new List<CustomProductResolutionItem>();
            for (var i = 0; i < validInputs.Count; i++)
            {
                var input = validInputs[i];
                if (input.Dto.ProductId is { } pid && pid != Guid.Empty)
                {
                    if (!visibleExplicitProductIds.Contains(pid))
                    {
                        return ServiceResult<List<RecipeIngredient>>.NotFound(
                            "Product.NotFound",
                            $"Wybrany produkt o ID '{pid}' nie istnieje.");
                    }

                    continue;
                }

                unresolvedIndexes.Add(i);
                resolutionRequests.Add(new CustomProductResolutionItem(input.Dto.Name, Unit: input.Unit));
            }

            var resolvedByIndex = new Dictionary<int, Guid>();
            if (resolutionRequests.Count > 0)
            {
                var resolvedResult = await _catalogService.ResolveOrCreateProductsAsync(resolutionRequests, userId, ct);
                if (resolvedResult.IsFailure)
                {
                    return ServiceResult<List<RecipeIngredient>>.Failure(resolvedResult.Error);
                }

                for (var j = 0; j < unresolvedIndexes.Count; j++)
                {
                    resolvedByIndex[unresolvedIndexes[j]] = resolvedResult.Data[j].ProductId;
                }
            }

            var ingredients = new List<RecipeIngredient>(validInputs.Count);
            for (var i = 0; i < validInputs.Count; i++)
            {
                var input = validInputs[i];
                var productId = input.Dto.ProductId is { } pid && visibleExplicitProductIds.Contains(pid)
                    ? pid
                    : resolvedByIndex[i];

                ingredients.Add(new RecipeIngredient
                {
                    Id = Guid.NewGuid(),
                    RecipeId = recipeId,
                    ProductId = productId,
                    Quantity = input.Qty,
                    Unit = input.Unit,
                    IsOptional = false
                });
            }

            return ServiceResult<List<RecipeIngredient>>.Success(ingredients);
        }
    }
}

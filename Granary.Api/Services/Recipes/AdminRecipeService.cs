using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Services.Catalog;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Recipes
{
    public interface IAdminRecipeService
    {
        Task<ServiceResult<IEnumerable<DietDto>>> GetDietsAsync(string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<AdminRecipeKpisDto>> GetKpisAsync(CancellationToken ct = default);
        Task<ServiceResult<PagedResult<AdminRecipeListItemDto>>> GetRecipesAsync(AdminRecipeFilterDto filter, string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<AdminRecipeEditDto>> GetForEditAsync(Guid recipeId, CancellationToken ct = default);
        Task<ServiceResult<AdminRecipeEditDto>> CreateAsync(AdminRecipeEditDto dto, CancellationToken ct = default);
        Task<ServiceResult<AdminRecipeEditDto>> UpdateAsync(Guid recipeId, AdminRecipeEditDto dto, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeleteAsync(Guid recipeId, CancellationToken ct = default);
    }

    public class AdminRecipeService : IAdminRecipeService
    {
        private readonly GranaryDbContext _context;
        private readonly IFileStorageService _fileStorageService;
        private readonly ILocalizationService _localizationService;
        private readonly TimeProvider _timeProvider;

        public AdminRecipeService(
            GranaryDbContext context,
            IFileStorageService fileStorageService,
            ILocalizationService localizationService,
            TimeProvider timeProvider)
        {
            _context = context;
            _fileStorageService = fileStorageService;
            _localizationService = localizationService;
            _timeProvider = timeProvider;
        }

        public async Task<ServiceResult<IEnumerable<DietDto>>> GetDietsAsync(string lang = "pl", CancellationToken ct = default)
        {
            var diets = await RecipeDomainHelpers.GetLocalizedDietsAsync(_context, _localizationService, lang, ct);
            return ServiceResult<IEnumerable<DietDto>>.Success(diets);
        }

        public async Task<ServiceResult<AdminRecipeKpisDto>> GetKpisAsync(CancellationToken ct = default)
        {
            var officialCount = await _context.Recipes.CountAsync(r => r.CreatedByUserId == null, ct);
            var communityCount = await _context.Recipes.CountAsync(r => r.CreatedByUserId != null, ct);

            var totalLikes = await _context.UserRecipeInteractions
                .CountAsync(x => x.Vote == true && x.Recipe.CreatedByUserId == null, ct);

            var totalDislikes = await _context.UserRecipeInteractions
                .CountAsync(x => x.Vote == false && x.Recipe.CreatedByUserId == null, ct);

            var totalVotes = totalLikes + totalDislikes;
            double? approvalPercentage = totalVotes > 0
                ? Math.Round((double)totalLikes / totalVotes * 100, 1)
                : null;

            var totalFavorites = await _context.UserRecipeInteractions
                .CountAsync(x => x.IsFavorite && x.Recipe.CreatedByUserId == null, ct);

            var needsAttentionCount = await _context.Recipes
                .WhereNeedsAttention(_context)
                .CountAsync(ct);

            return ServiceResult<AdminRecipeKpisDto>.Success(new AdminRecipeKpisDto
            {
                OfficialRecipesCount = officialCount,
                CommunityRecipesCount = communityCount,
                TotalLikes = totalLikes,
                TotalDislikes = totalDislikes,
                ApprovalPercentage = approvalPercentage,
                TotalFavoritesCount = totalFavorites,
                NeedsAttentionCount = needsAttentionCount
            });
        }

        public async Task<ServiceResult<PagedResult<AdminRecipeListItemDto>>> GetRecipesAsync(
            AdminRecipeFilterDto filter,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var query = _context.Recipes
                .AsNoTracking()
                .Where(r => r.CreatedByUserId == null)
                .WhereMatchesSearch(filter.Search);

            if (filter.DietId.HasValue && filter.DietId.Value != Guid.Empty)
            {
                var dietId = filter.DietId.Value;
                query = query.Where(r => r.RecipeDiets.Any(rd => rd.DietId == dietId));
            }

            if (filter.NeedsAttention == true)
            {
                query = query.WhereNeedsAttention(_context);
            }

            var totalCount = await query.CountAsync(ct);
            var page = Math.Max(1, filter.PageNumber);
            var pageSize = Math.Clamp(filter.PageSize, 1, 100);

            var rawItems = await query
                .OrderByDescending(r => r.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(r => new
                {
                    r.Id,
                    r.Title,
                    LocalizedTitle = r.Translations
                        .Where(t => t.LanguageId == targetLangId)
                        .Select(t => t.Title)
                        .FirstOrDefault() ?? r.Title,
                    r.ImageUrl,
                    r.PrepTimeMinutes,
                    r.Servings,
                    r.Calories,
                    IngredientsCount = r.Ingredients.Count,
                    r.CreatedAt,
                    Diets = r.RecipeDiets
                        .OrderBy(rd => rd.Diet.DisplayOrder)
                        .Select(rd => new DietDto
                        {
                            Id = rd.Diet.Id,
                            Code = rd.Diet.Code,
                            Name = rd.Diet.Translations
                                .Where(t => t.LanguageId == targetLangId)
                                .Select(t => t.Name)
                                .FirstOrDefault() ?? rd.Diet.Name
                        }).ToList(),
                    LikesCount = _context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.Vote == true),
                    DislikesCount = _context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.Vote == false),
                    FavoritesCount = _context.UserRecipeInteractions.Count(x => x.RecipeId == r.Id && x.IsFavorite)
                })
                .ToListAsync(ct);

            var items = rawItems.Select(r =>
            {
                var totalVotes = r.LikesCount + r.DislikesCount;
                double? approval = totalVotes > 0
                    ? Math.Round((double)r.LikesCount / totalVotes * 100, 1)
                    : null;

                return new AdminRecipeListItemDto
                {
                    Id = r.Id,
                    Title = r.Title,
                    LocalizedTitle = r.LocalizedTitle,
                    ImageUrl = r.ImageUrl,
                    PrepTimeMinutes = r.PrepTimeMinutes,
                    Servings = r.Servings,
                    Calories = r.Calories,
                    IngredientsCount = r.IngredientsCount,
                    Diets = r.Diets,
                    LikesCount = r.LikesCount,
                    DislikesCount = r.DislikesCount,
                    FavoritesCount = r.FavoritesCount,
                    ApprovalPercentage = approval,
                    NeedsAttention = RecipeDomainHelpers.IsNeedsAttention(r.LikesCount, r.DislikesCount),
                    CreatedAt = r.CreatedAt
                };
            }).ToList();

            return ServiceResult<PagedResult<AdminRecipeListItemDto>>.Success(new PagedResult<AdminRecipeListItemDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            });
        }

        public async Task<ServiceResult<AdminRecipeEditDto>> GetForEditAsync(Guid recipeId, CancellationToken ct = default)
        {
            var recipe = await _context.Recipes
                .AsNoTracking()
                .Where(r => r.Id == recipeId && r.CreatedByUserId == null)
                .Select(r => new
                {
                    r.Id,
                    r.Title,
                    r.ImageUrl,
                    r.Servings,
                    r.PrepTimeMinutes,
                    r.Calories,
                    r.Instructions,
                    DietIds = r.RecipeDiets.Select(rd => rd.DietId).ToList(),
                    Ingredients = r.Ingredients
                        .OrderBy(i => i.Product.Name)
                        .Select(i => new AdminRecipeIngredientDto
                        {
                            ProductId = i.ProductId,
                            ProductName = i.Product.Name,
                            Quantity = i.Quantity,
                            Unit = i.Unit,
                            IsOptional = i.IsOptional
                        }).ToList(),
                    Translations = r.Translations
                        .Select(t => new { Code = t.Language.Code, t.Title, t.Instructions })
                        .ToList()
                })
                .FirstOrDefaultAsync(ct);

            if (recipe == null)
                return ServiceResult<AdminRecipeEditDto>.NotFound("Recipe.NotFound", "Oficjalny przepis nie istnieje.");

            return ServiceResult<AdminRecipeEditDto>.Success(new AdminRecipeEditDto
            {
                Id = recipe.Id,
                Title = recipe.Title,
                ImageUrl = recipe.ImageUrl,
                Servings = recipe.Servings,
                PrepTimeMinutes = recipe.PrepTimeMinutes,
                Calories = recipe.Calories,
                DietIds = recipe.DietIds,
                Steps = RecipeDomainHelpers.SplitSteps(recipe.Instructions),
                Ingredients = recipe.Ingredients,
                Translations = recipe.Translations
                    .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        g => g.Key,
                        g =>
                        {
                            var first = g.First();
                            return new AdminRecipeTranslationDto
                            {
                                Title = first.Title,
                                Steps = RecipeDomainHelpers.SplitSteps(first.Instructions)
                            };
                        },
                        StringComparer.OrdinalIgnoreCase)
            });
        }

        public async Task<ServiceResult<AdminRecipeEditDto>> CreateAsync(AdminRecipeEditDto dto, CancellationToken ct = default)
        {
            var error = await ValidateAsync(dto, ct);
            if (error != null) return ServiceResult<AdminRecipeEditDto>.Failure(error);

            var imageResult = await _fileStorageService.ProcessImageAsync(dto.ImageUrl, null, "recipes", ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<AdminRecipeEditDto>.Failure(imageResult.Error);
            }

            var recipeId = Guid.NewGuid();
            var recipe = new Recipe
            {
                Id = recipeId,
                CreatedByUserId = null,
                CreatedAt = _timeProvider.GetUtcNow().UtcDateTime,
                ImageUrl = imageResult.Data,
                RecipeDiets = RecipeDomainHelpers.BuildRecipeDiets(recipeId, dto.DietIds)
            };

            ApplyContent(recipe, dto);
            recipe.Ingredients = BuildIngredients(recipe.Id, dto).ToList();

            _context.Recipes.Add(recipe);

            if (dto.Translations is { Count: > 0 })
            {
                await ApplyRecipeTranslationsAsync(recipe, dto.Translations, removeUnmanaged: false, ct);
            }

            await _context.SaveChangesAsync(ct);

            return await GetForEditAsync(recipe.Id, ct);
        }

        public async Task<ServiceResult<AdminRecipeEditDto>> UpdateAsync(Guid recipeId, AdminRecipeEditDto dto, CancellationToken ct = default)
        {
            var error = await ValidateAsync(dto, ct);
            if (error != null) return ServiceResult<AdminRecipeEditDto>.Failure(error);

            var recipe = await _context.Recipes
                .Include(r => r.Ingredients)
                .Include(r => r.Translations)
                .Include(r => r.RecipeDiets)
                .FirstOrDefaultAsync(r => r.Id == recipeId && r.CreatedByUserId == null, ct);

            if (recipe == null)
                return ServiceResult<AdminRecipeEditDto>.NotFound("Recipe.NotFound", "Oficjalny przepis nie istnieje.");

            var imageResult = await _fileStorageService.ProcessImageAsync(dto.ImageUrl, recipe.ImageUrl, "recipes", ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<AdminRecipeEditDto>.Failure(imageResult.Error);
            }

            var newInstructions = RecipeDomainHelpers.FormatInstructions(dto.Steps, string.Empty);
            var baseContentChanged = recipe.Title != dto.Title.Trim() || recipe.Instructions != newInstructions;
            if (dto.Translations is { Count: > 0 })
            {
                await ApplyRecipeTranslationsAsync(recipe, dto.Translations, removeUnmanaged: baseContentChanged, ct);
            }
            else if (baseContentChanged)
            {
                _context.RecipeTranslations.RemoveRange(recipe.Translations);
            }

            recipe.ImageUrl = imageResult.Data;
            ApplyContent(recipe, dto);

            _context.RecipeIngredients.RemoveRange(recipe.Ingredients);
            _context.RecipeIngredients.AddRange(BuildIngredients(recipe.Id, dto));

            _context.RecipeDiets.RemoveRange(recipe.RecipeDiets);
            var newDiets = RecipeDomainHelpers.BuildRecipeDiets(recipe.Id, dto.DietIds);
            if (newDiets.Count > 0)
            {
                _context.RecipeDiets.AddRange(newDiets);
            }

            await _context.SaveChangesAsync(ct);

            return await GetForEditAsync(recipe.Id, ct);
        }

        private async Task ApplyRecipeTranslationsAsync(
            Recipe recipe,
            Dictionary<string, AdminRecipeTranslationDto> submittedTranslations,
            bool removeUnmanaged,
            CancellationToken ct)
        {
            var activeLanguages = await _localizationService.GetActiveLanguagesAsync(ct);
            var nonDefaultByCode = activeLanguages
                .Where(l => !l.IsDefault)
                .ToDictionary(l => l.Code.Trim(), l => l.Id, StringComparer.OrdinalIgnoreCase);

            var normalizedByLangId = new Dictionary<Guid, AdminRecipeTranslationDto?>();
            foreach (var (langCode, payload) in submittedTranslations)
            {
                if (nonDefaultByCode.TryGetValue(langCode.Trim(), out var langId))
                {
                    normalizedByLangId[langId] = payload;
                }
            }

            var existingByLangId = recipe.Translations.ToDictionary(t => t.LanguageId);

            if (removeUnmanaged)
            {
                foreach (var (langId, existing) in existingByLangId.ToList())
                {
                    if (!normalizedByLangId.ContainsKey(langId))
                    {
                        _context.RecipeTranslations.Remove(existing);
                        recipe.Translations.Remove(existing);
                        existingByLangId.Remove(langId);
                    }
                }
            }

            foreach (var (langId, payload) in normalizedByLangId)
            {
                var trimmedTitle = payload?.Title?.Trim();
                if (string.IsNullOrWhiteSpace(trimmedTitle))
                {
                    if (existingByLangId.TryGetValue(langId, out var existing))
                    {
                        _context.RecipeTranslations.Remove(existing);
                        recipe.Translations.Remove(existing);
                        existingByLangId.Remove(langId);
                    }
                    continue;
                }

                var truncatedTitle = trimmedTitle.Length > 200 ? trimmedTitle[..200] : trimmedTitle;
                var formattedInstructions = RecipeDomainHelpers.FormatInstructions(payload?.Steps, string.Empty);

                if (existingByLangId.TryGetValue(langId, out var toUpdate))
                {
                    toUpdate.Title = truncatedTitle;
                    toUpdate.Instructions = formattedInstructions;
                }
                else
                {
                    var added = new RecipeTranslation
                    {
                        Id = Guid.NewGuid(),
                        RecipeId = recipe.Id,
                        LanguageId = langId,
                        Title = truncatedTitle,
                        Instructions = formattedInstructions
                    };
                    _context.RecipeTranslations.Add(added);
                    recipe.Translations.Add(added);
                    existingByLangId[langId] = added;
                }
            }
        }

        public async Task<ServiceResult<bool>> DeleteAsync(Guid recipeId, CancellationToken ct = default)
        {
            var recipe = await _context.Recipes
                .Include(r => r.Ingredients)
                .Include(r => r.Translations)
                .Include(r => r.RecipeDiets)
                .FirstOrDefaultAsync(r => r.Id == recipeId && r.CreatedByUserId == null, ct);

            if (recipe == null)
                return ServiceResult<bool>.NotFound("Recipe.NotFound", "Oficjalny przepis nie istnieje.");

            await RecipeDomainHelpers.DeleteRecipeCascadeAsync(_context, _fileStorageService, recipe, ct);

            return ServiceResult<bool>.Success(true);
        }

        private async Task<Errors.ServiceError?> ValidateAsync(AdminRecipeEditDto dto, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(dto.Title))
                return Errors.ServiceError.Validation("Recipe.TitleRequired", "Nazwa przepisu jest wymagana.");

            if (!dto.Steps.Any(s => !string.IsNullOrWhiteSpace(s)))
                return Errors.ServiceError.Validation("Recipe.StepsRequired", "Przepis musi zawierać co najmniej jeden krok przygotowania.");

            if (dto.Ingredients.Count == 0)
                return Errors.ServiceError.Validation("Recipe.IngredientsRequired", "Przepis musi zawierać co najmniej jeden składnik.");

            var productIds = dto.Ingredients.Select(i => i.ProductId).Distinct().ToList();
            if (productIds.Count != dto.Ingredients.Count)
                return Errors.ServiceError.Validation("Recipe.DuplicateIngredient", "Ten sam składnik został dodany więcej niż raz.");

            var existingCount = await _context.Products.CountAsync(
                p => productIds.Contains(p.Id) && p.CreatedByUserId == null,
                ct);
            if (existingCount != productIds.Count)
                return Errors.ServiceError.NotFound("Product.NotFound", "Jeden ze składników nie istnieje w katalogu produktów.");

            return await RecipeDomainHelpers.ValidateDietIdsAsync(_context, dto.DietIds, ct);
        }

        private static void ApplyContent(Recipe recipe, AdminRecipeEditDto dto)
        {
            recipe.Title = dto.Title.Trim();
            recipe.Instructions = RecipeDomainHelpers.FormatInstructions(dto.Steps, string.Empty);
            recipe.Servings = dto.Servings > 0 ? dto.Servings : 1;
            recipe.PrepTimeMinutes = dto.PrepTimeMinutes > 0 ? dto.PrepTimeMinutes : 15;
            recipe.Calories = dto.Calories;
        }

        private static IEnumerable<RecipeIngredient> BuildIngredients(Guid recipeId, AdminRecipeEditDto dto) =>
            dto.Ingredients.Select(i => new RecipeIngredient
            {
                Id = Guid.NewGuid(),
                RecipeId = recipeId,
                ProductId = i.ProductId,
                Quantity = i.Quantity,
                Unit = UnitNormalization.NormalizeCanonical(i.Unit),
                IsOptional = i.IsOptional
            });
    }
}

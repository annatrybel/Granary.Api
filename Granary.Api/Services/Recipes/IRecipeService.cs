using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Recipes
{
    public interface IRecipeService
    {
        Task<ServiceResult<IEnumerable<DietDto>>> GetDietsAsync(string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<PagedResult<RecipeMatchDto>>> GetFilteredRecipesAsync(Guid userId, RecipeFilterQueryDto filter, string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<RecipeDetailDto>> GetByIdAsync(Guid userId, Guid recipeId, string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<bool>> ToggleFavoriteAsync(Guid userId, Guid recipeId, CancellationToken ct = default);
        Task<ServiceResult<VoteResultDto>> VoteRecipeAsync(Guid userId, Guid recipeId, bool isLike, CancellationToken ct = default);
        Task<ServiceResult<IEnumerable<DeductedIngredientDto>>> CookRecipeAsync(Guid userId, Guid recipeId, string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<RecipeDetailDto>> CreateCustomRecipeAsync(Guid userId, CreateCustomRecipeDto dto, CancellationToken ct = default);
        Task<ServiceResult<RecipeDetailDto>> UpdateCustomRecipeAsync(Guid userId, Guid recipeId, CreateCustomRecipeDto dto, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeleteRecipeAsync(Guid userId, Guid recipeId, CancellationToken ct = default);
    }
}

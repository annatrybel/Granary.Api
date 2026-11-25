using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Ai
{
    public interface IAiImageService
    {
        Task<ServiceResult<GeneratedRecipeImageDto>> GenerateRecipeImageAsync(
            string? recipeTitle,
            CancellationToken ct = default);

        Task<ServiceResult<string>> GenerateProductImageAsync(
            string? productName,
            CancellationToken ct = default);
    }
}

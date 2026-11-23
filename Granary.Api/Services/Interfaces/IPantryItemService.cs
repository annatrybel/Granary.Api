using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Pantry;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Models.Enums;
using Granary.Api.Services.Pantry;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Interfaces
{
    public interface IPantryItemService
    {
        Task<ServiceResult<IEnumerable<PantryItemDto>>> GetUserItemsAsync(
            Guid userId,
            string lang = "pl",
            StorageLocation? location = null,
            CancellationToken ct = default);

        Task<ServiceResult<PantryItemDto>> AddItemAsync(
            Guid userId,
            CreateOrUpdatePantryItemDto dto,
            string lang = "pl",
            CancellationToken ct = default);

        Task<ServiceResult<PantryItemDto>> UpdateItemAsync(
            Guid userId,
            Guid pantryItemId,
            CreateOrUpdatePantryItemDto dto,
            string lang = "pl",
            CancellationToken ct = default);

        Task<ServiceResult<bool>> DeleteItemAsync(
            Guid userId,
            Guid pantryItemId,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> ResolveItemAsync(
            Guid userId,
            Guid pantryItemId,
            PantryItemStatus status,
            CancellationToken ct = default);

        Task<ServiceResult<PantryZeroWasteStatsDto>> GetZeroWasteStatsAsync(
            Guid userId,
            CancellationToken ct = default);

        Task<IReadOnlyList<Guid>> AddOrMergeStockBatchAsync(
            Guid userId,
            IReadOnlyList<PantryStockAdditionItem> additions,
            CancellationToken ct = default);

        Task<ServiceResult<IReadOnlyList<DeductedIngredientDto>>> DeductIngredientsFifoAsync(
            Guid userId,
            IReadOnlyList<PantryIngredientRequirement> requirements,
            CancellationToken ct = default);

        Task<int> PurgeExpiredHistoryAsync(CancellationToken ct = default);
    }
}

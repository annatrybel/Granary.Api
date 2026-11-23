using Granary.Api.Models.Dto.Shopping;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Interfaces
{
    public interface IShoppingListService
    {
        Task<ServiceResult<IEnumerable<ShoppingListSummaryDto>>> GetUserListsAsync(Guid userId, string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<ShoppingListDetailDto>> GetListDetailsAsync(Guid userId, Guid listId, string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<ShoppingListSummaryDto>> CreateListAsync(Guid userId, CreateShoppingListDto dto, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeleteListAsync(Guid userId, Guid listId, CancellationToken ct = default);

        Task<ServiceResult<ShoppingItemDto>> AddItemAsync(Guid userId, Guid listId, AddShoppingItemDto dto, string lang = "pl", CancellationToken ct = default);
        Task<ServiceResult<ShoppingItemDto>> UpdateItemAsync(Guid userId, Guid listId, Guid itemId, UpdateShoppingItemDto dto, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeleteItemAsync(Guid userId, Guid listId, Guid itemId, CancellationToken ct = default);
        Task<ServiceResult<bool>> DeleteItemsAsync(Guid userId, Guid listId, List<Guid> itemIds, CancellationToken ct = default);
        Task<ServiceResult<bool>> BulkTransferToPantryAsync(Guid userId, Guid listId, BulkTransferToPantryDto dto, CancellationToken ct = default);
        Task<ServiceResult<int>> AddItemsBulkAsync(Guid userId, Guid listId, IEnumerable<AddShoppingItemDto> dtos, CancellationToken ct = default);
    }
}

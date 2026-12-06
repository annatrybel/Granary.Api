using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Auth;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Catalog
{
    public interface ICatalogProductService
    {
        Task<ServiceResult<IEnumerable<CatalogProductDto>>> SearchAsync(
            string? query,
            Guid? categoryId,
            bool excludePantry,
            ActorContext actor,
            string lang = "pl",
            CancellationToken ct = default);

        Task<ServiceResult<AdminCatalogProductsPageDto>> SearchForAdminAsync(
            AdminCatalogProductsQueryDto query,
            string lang = "pl",
            CancellationToken ct = default);

        Task<ServiceResult<CatalogProductDto>> GetByIdAsync(
            Guid id,
            ActorContext actor,
            string lang = "pl",
            CancellationToken ct = default);

        Task<ServiceResult<CatalogProductDto>> CreateAsync(
            CreateOrUpdateCatalogProductDto createDto,
            ActorContext actor,
            CancellationToken ct = default);

        Task<ServiceResult<CatalogProductDto>> UpdateAsync(
            Guid id,
            CreateOrUpdateCatalogProductDto updateDto,
            ActorContext actor,
            CancellationToken ct = default);

        Task<ServiceResult<CatalogProductDto>> PromoteAsync(
            Guid id,
            CreateOrUpdateCatalogProductDto? dto = null,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> DeleteAsync(
            Guid id,
            ActorContext actor,
            CancellationToken ct = default);

        Task<ServiceResult<IEnumerable<CategoryDto>>> GetCategoriesAsync(
            string lang = "pl",
            CancellationToken ct = default);

        Task<ServiceResult<ResolvedCatalogProduct>> ResolveOrCreateProductAsync(
            CustomProductResolutionItem item,
            Guid ownerUserId,
            CancellationToken ct = default);

        Task<ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>> ResolveOrCreateProductsAsync(
            IReadOnlyList<CustomProductResolutionItem> items,
            Guid ownerUserId,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> UpdateOwnerCustomProductAsync(
            Guid productId,
            Guid ownerUserId,
            UpdateOwnerCustomProductCommand command,
            CancellationToken ct = default);

        Task<IReadOnlySet<Guid>> GetVisibleProductIdsAsync(
            IEnumerable<Guid> candidateProductIds,
            Guid viewerUserId,
            CancellationToken ct = default);

        Task<int> TryCleanupOrphanedCustomProductsAsync(
            IEnumerable<Guid> candidateProductIds,
            Guid ownerUserId,
            CancellationToken ct = default);
    }
}

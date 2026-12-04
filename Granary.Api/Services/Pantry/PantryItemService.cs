using System.Linq.Expressions;
using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Pantry;
using Granary.Api.Models.Dto.Recipes;
using Granary.Api.Models.Enums;
using Granary.Api.Services.Catalog;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Pantry
{
    public class PantryItemService : IPantryItemService
    {
        private readonly GranaryDbContext _dbContext;
        private readonly ILocalizationService _localizationService;
        private readonly ICatalogProductService _catalogService;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<PantryItemService> _logger;

        public PantryItemService(
            GranaryDbContext dbContext,
            ILocalizationService localizationService,
            ICatalogProductService catalogService,
            TimeProvider timeProvider,
            ILogger<PantryItemService> logger)
        {
            _dbContext = dbContext;
            _localizationService = localizationService;
            _catalogService = catalogService;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        public async Task<ServiceResult<IEnumerable<PantryItemDto>>> GetUserItemsAsync(
            Guid userId,
            string lang = "pl",
            StorageLocation? location = null,
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;
            var query = _dbContext.PantryItems
                .AsNoTracking()
                .Where(pi => pi.UserId == userId && pi.Status == PantryItemStatus.Active);

            if (location.HasValue)
            {
                query = query.Where(pi => pi.StorageLocation == location.Value);
            }

            var items = await query
                .Select(ProjectToDto(userId, targetLangId))
                .ToListAsync(ct);

            return ServiceResult<IEnumerable<PantryItemDto>>.Success(items);
        }

        private async Task<ServiceResult<PantryItemDto>> GetByIdAsync(
            Guid userId,
            Guid pantryItemId,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;
            var item = await _dbContext.PantryItems
                .AsNoTracking()
                .Where(pi => pi.Id == pantryItemId && pi.UserId == userId)
                .Select(ProjectToDto(userId, targetLangId))
                .FirstOrDefaultAsync(ct);

            return item != null
                ? ServiceResult<PantryItemDto>.Success(item)
                : ServiceResult<PantryItemDto>.NotFound("PantryItem.NotFound", "Nie znaleziono produktu.");
        }

        public async Task<ServiceResult<PantryItemDto>> AddItemAsync(
            Guid userId,
            CreateOrUpdatePantryItemDto dto,
            string lang = "pl",
            CancellationToken ct = default)
        {
            Guid targetProductId;

            if (dto.ProductId is { } pId && pId != Guid.Empty)
            {
                var visibleIds = await _catalogService.GetVisibleProductIdsAsync([pId], userId, ct);
                if (!visibleIds.Contains(pId))
                {
                    return ServiceResult<PantryItemDto>.NotFound("Product.NotFound", "Wybrany produkt nie istnieje.");
                }

                targetProductId = pId;
            }
            else if (!string.IsNullOrWhiteSpace(dto.CustomProductName))
            {
                var resolved = await _catalogService.ResolveOrCreateProductAsync(
                    new CustomProductResolutionItem(
                        dto.CustomProductName,
                        dto.CustomCategoryId,
                        dto.Unit,
                        dto.CustomImageUrl),
                    userId,
                    ct);

                if (resolved.IsFailure)
                {
                    return ServiceResult<PantryItemDto>.Failure(resolved.Error);
                }

                targetProductId = resolved.Data.ProductId;
            }
            else
            {
                return ServiceResult<PantryItemDto>.Validation("Pantry.ProductRequired", "Wybierz produkt z katalogu lub podaj własną nazwę.");
            }

            var itemIds = await AddOrMergeStockBatchAsync(
                userId,
                [
                    new PantryStockAdditionItem(
                        targetProductId,
                        dto.Quantity,
                        dto.Location,
                        dto.ExpirationDate,
                        dto.PurchaseDate)
                ],
                ct);

            return await GetByIdAsync(userId, itemIds[0], lang, ct);
        }

        public async Task<IReadOnlyList<Guid>> AddOrMergeStockBatchAsync(
            Guid userId,
            IReadOnlyList<PantryStockAdditionItem> additions,
            CancellationToken ct = default)
        {
            if (additions.Count == 0)
            {
                return [];
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            var today = DateOnly.FromDateTime(nowUtc);
            var productIds = additions.Select(a => a.ProductId).Distinct().ToList();
            var locations = additions.Select(a => a.DestinationLocation).Distinct().ToList();

            var existingActive = await _dbContext.PantryItems
                .Where(pi => pi.UserId == userId
                             && pi.Status == PantryItemStatus.Active
                             && productIds.Contains(pi.ProductId)
                             && locations.Contains(pi.StorageLocation))
                .ToListAsync(ct);

            var activeSlots = existingActive
                .GroupBy(pi => (pi.ProductId, pi.StorageLocation))
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(pi => pi.ExpirationDate).ThenBy(pi => pi.CreatedAt).First());

            var resultIds = new List<Guid>(additions.Count);
            var extendedSlotIds = new HashSet<Guid>();
            var alertThreshold = today.AddDays(3);

            foreach (var addition in additions)
            {
                var normalizedQty = PantryNormalization.NormalizeQuantity(addition.Quantity);
                var slotKey = (addition.ProductId, addition.DestinationLocation);

                if (activeSlots.TryGetValue(slotKey, out var existingItem))
                {
                    existingItem.Quantity += normalizedQty;
                    if (addition.ExpirationDate != default)
                    {
                        existingItem.ExpirationDate = addition.ExpirationDate;
                        if (addition.ExpirationDate > alertThreshold)
                        {
                            extendedSlotIds.Add(existingItem.Id);
                        }
                    }

                    existingItem.UpdatedAt = nowUtc;
                    resultIds.Add(existingItem.Id);
                    continue;
                }

                var purchaseDate = PantryNormalization.NormalizePurchaseDate(addition.PurchaseDate, today);

                var pantryItem = new PantryItem
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    ProductId = addition.ProductId,
                    StorageLocation = addition.DestinationLocation,
                    Status = PantryItemStatus.Active,
                    Quantity = normalizedQty,
                    PurchaseDate = purchaseDate,
                    ExpirationDate = addition.ExpirationDate,
                    CreatedAt = nowUtc
                };

                _dbContext.PantryItems.Add(pantryItem);
                activeSlots[slotKey] = pantryItem;
                resultIds.Add(pantryItem.Id);
            }

            await _dbContext.SaveChangesAsync(ct);
            if (extendedSlotIds.Count > 0)
            {
                await ResetNotificationsForExtendedItemsAsync(extendedSlotIds, ct);
            }
            return resultIds;
        }

        public async Task<ServiceResult<PantryItemDto>> UpdateItemAsync(
            Guid userId,
            Guid pantryItemId,
            CreateOrUpdatePantryItemDto dto,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var productId = await _dbContext.PantryItems
                .AsNoTracking()
                .Where(pi => pi.Id == pantryItemId && pi.UserId == userId)
                .Select(pi => (Guid?)pi.ProductId)
                .FirstOrDefaultAsync(ct);

            if (!productId.HasValue)
            {
                return ServiceResult<PantryItemDto>.NotFound("PantryItem.NotFound", "Produkt nie istnieje w Twojej spiżarni.");
            }

            var productUpdateResult = await _catalogService.UpdateOwnerCustomProductAsync(
                productId.Value,
                userId,
                new UpdateOwnerCustomProductCommand(
                    dto.CustomProductName,
                    dto.CustomCategoryId,
                    dto.Unit,
                    dto.CustomImageUrl),
                ct);

            if (productUpdateResult.IsFailure)
            {
                return ServiceResult<PantryItemDto>.Failure(productUpdateResult.Error);
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            var baseNormalizedQty = PantryNormalization.NormalizeQuantity(dto.Quantity);

            var updated = await _dbContext.ExecuteInTransactionAsync(async token =>
            {
                var item = await _dbContext.PantryItems
                    .FirstOrDefaultAsync(pi => pi.Id == pantryItemId && pi.UserId == userId, token);

                if (item == null)
                {
                    return false;
                }

                var targetQty = baseNormalizedQty;

                if (item.Status == PantryItemStatus.Active && dto.Location != item.StorageLocation)
                {
                    var conflictingActive = await _dbContext.PantryItems
                        .Where(pi => pi.UserId == userId
                                     && pi.ProductId == item.ProductId
                                     && pi.StorageLocation == dto.Location
                                     && pi.Status == PantryItemStatus.Active
                                     && pi.Id != item.Id)
                        .ToListAsync(token);

                    if (conflictingActive.Count > 0)
                    {
                        targetQty += conflictingActive.Sum(o => o.Quantity);
                        var conflictingIds = conflictingActive.Select(o => o.Id).ToList();
                        await ReassignNotificationsAsync(conflictingIds, item.Id, token);
                        _dbContext.PantryItems.RemoveRange(conflictingActive);
                    }
                }

                item.Quantity = targetQty;
                item.ExpirationDate = dto.ExpirationDate;
                item.StorageLocation = dto.Location;
                item.PurchaseDate = PantryNormalization.NormalizePurchaseDate(dto.PurchaseDate, item.PurchaseDate);
                item.UpdatedAt = nowUtc;

                await _dbContext.SaveChangesAsync(token);

                if (dto.ExpirationDate > DateOnly.FromDateTime(nowUtc).AddDays(3))
                {
                    await ResetNotificationsForExtendedItemsAsync([item.Id], token);
                }

                return true;
            }, ct);

            return updated
                ? await GetByIdAsync(userId, pantryItemId, lang, ct)
                : ServiceResult<PantryItemDto>.NotFound("PantryItem.NotFound", "Produkt nie istnieje w Twojej spiżarni.");
        }

        public async Task<ServiceResult<bool>> DeleteItemAsync(
            Guid userId,
            Guid pantryItemId,
            CancellationToken ct = default)
        {
            var item = await _dbContext.PantryItems
                .FirstOrDefaultAsync(pi => pi.Id == pantryItemId && pi.UserId == userId, ct);

            if (item == null)
            {
                return ServiceResult<bool>.NotFound("PantryItem.NotFound", "Nie znaleziono produktu.");
            }

            await ReassignNotificationsAsync([pantryItemId], null, ct);

            var productId = item.ProductId;
            _dbContext.PantryItems.Remove(item);
            await _dbContext.SaveChangesAsync(ct);

            await _catalogService.TryCleanupOrphanedCustomProductsAsync([productId], userId, ct);

            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<bool>> ResolveItemAsync(
            Guid userId,
            Guid pantryItemId,
            PantryItemStatus status,
            CancellationToken ct = default)
        {
            if (status is not (PantryItemStatus.Consumed or PantryItemStatus.Wasted))
            {
                return ServiceResult<bool>.Validation("Pantry.InvalidStatus", "Nieprawidłowy status produktu.");
            }

            var item = await _dbContext.PantryItems
                .FirstOrDefaultAsync(pi => pi.Id == pantryItemId && pi.UserId == userId, ct);

            if (item == null)
            {
                return ServiceResult<bool>.NotFound("PantryItem.NotFound", "Nie znaleziono produktu.");
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            item.Status = status;
            item.ResolvedAt = nowUtc;
            item.UpdatedAt = nowUtc;
            await _dbContext.SaveChangesAsync(ct);
            await DismissUnreadNotificationsForItemsAsync([item.Id], ct);

            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<PantryZeroWasteStatsDto>> GetZeroWasteStatsAsync(
            Guid userId,
            CancellationToken ct = default)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var startOfMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var stats = await _dbContext.PantryItems
                .AsNoTracking()
                .Where(pi => pi.UserId == userId && pi.ResolvedAt >= startOfMonth)
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Consumed = g.Count(pi => pi.Status == PantryItemStatus.Consumed),
                    Wasted = g.Count(pi => pi.Status == PantryItemStatus.Wasted)
                })
                .FirstOrDefaultAsync(ct);

            var consumed = stats?.Consumed ?? 0;
            var wasted = stats?.Wasted ?? 0;
            var total = consumed + wasted;

            return ServiceResult<PantryZeroWasteStatsDto>.Success(new PantryZeroWasteStatsDto
            {
                ConsumedCount = consumed,
                WastedCount = wasted,
                Percentage = total == 0 ? 100m : Math.Round(consumed * 100m / total, 2)
            });
        }

        public async Task<ServiceResult<IReadOnlyList<DeductedIngredientDto>>> DeductIngredientsFifoAsync(
            Guid userId,
            IReadOnlyList<PantryIngredientRequirement> requirements,
            CancellationToken ct = default)
        {
            if (requirements.Count == 0)
            {
                return ServiceResult<IReadOnlyList<DeductedIngredientDto>>.Success([]);
            }

            var aggregated = new List<PantryIngredientRequirement>();
            var indexByProductId = new Dictionary<Guid, int>();

            foreach (var requirement in requirements)
            {
                if (requirement.RequiredQuantity <= 0)
                {
                    continue;
                }

                if (indexByProductId.TryGetValue(requirement.ProductId, out var existingIndex))
                {
                    var prev = aggregated[existingIndex];
                    aggregated[existingIndex] = prev with
                    {
                        RequiredQuantity = prev.RequiredQuantity + requirement.RequiredQuantity
                    };
                }
                else
                {
                    indexByProductId[requirement.ProductId] = aggregated.Count;
                    aggregated.Add(requirement);
                }
            }

            if (aggregated.Count == 0)
            {
                return ServiceResult<IReadOnlyList<DeductedIngredientDto>>.Success([]);
            }

            var productIds = aggregated.Select(r => r.ProductId).ToList();

            try
            {
                return await _dbContext.ExecuteInTransactionAsync(async token =>
                {
                    var pantryItems = await _dbContext.PantryItems
                        .Where(pi => pi.UserId == userId
                                     && pi.Status == PantryItemStatus.Active
                                     && productIds.Contains(pi.ProductId))
                        .OrderBy(pi => pi.ExpirationDate)
                        .ThenBy(pi => pi.CreatedAt)
                        .ToListAsync(token);

                    var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
                    var deductedResults = new List<DeductedIngredientDto>();
                    var consumedSlotIds = new List<Guid>();

                    foreach (var requirement in aggregated)
                    {
                        var remainingNeeded = requirement.RequiredQuantity;
                        decimal totalDeducted = 0;

                        foreach (var item in pantryItems.Where(pi => pi.ProductId == requirement.ProductId && pi.Quantity > 0))
                        {
                            if (remainingNeeded <= 0)
                            {
                                break;
                            }

                            var toDeduct = Math.Min(item.Quantity, remainingNeeded);
                            item.Quantity -= toDeduct;
                            item.UpdatedAt = nowUtc;

                            if (item.Quantity <= 0)
                            {
                                item.Quantity = 0;
                                item.Status = PantryItemStatus.Consumed;
                                item.ResolvedAt = nowUtc;
                                consumedSlotIds.Add(item.Id);
                            }

                            remainingNeeded -= toDeduct;
                            totalDeducted += toDeduct;
                        }

                        if (totalDeducted > 0)
                        {
                            deductedResults.Add(new DeductedIngredientDto
                            {
                                ProductId = requirement.ProductId,
                                ProductName = requirement.LocalizedProductName,
                                Quantity = totalDeducted,
                                Unit = requirement.Unit
                            });
                        }
                    }

                    await _dbContext.SaveChangesAsync(token);
                    if (consumedSlotIds.Count > 0)
                    {
                        await DismissUnreadNotificationsForItemsAsync(consumedSlotIds, token);
                    }
                    return ServiceResult<IReadOnlyList<DeductedIngredientDto>>.Success(deductedResults);
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Błąd podczas odliczania składników ze spiżarni użytkownika {UserId}", userId);
                return ServiceResult<IReadOnlyList<DeductedIngredientDto>>.Failure(
                    CommonErrors.InternalServerError("Wystąpił błąd podczas aktualizacji spiżarni."));
            }
        }

        public async Task<int> PurgeExpiredHistoryAsync(CancellationToken ct = default)
        {
            var cutoffUtc = _timeProvider.GetUtcNow().UtcDateTime.AddMonths(-6);

            var expiredItems = await _dbContext.PantryItems
                .AsNoTracking()
                .Where(pi => pi.Status != PantryItemStatus.Active
                             && pi.ResolvedAt != null
                             && pi.ResolvedAt < cutoffUtc)
                .Select(pi => new { pi.Id, pi.UserId, pi.ProductId })
                .ToListAsync(ct);

            if (expiredItems.Count == 0)
            {
                return 0;
            }

            var expiredIds = expiredItems.Select(x => x.Id).ToList();

            var deletedCount = await _dbContext.ExecuteInTransactionAsync(async token =>
            {
                await ReassignNotificationsAsync(expiredIds, null, token);

                return await _dbContext.PantryItems
                    .Where(pi => expiredIds.Contains(pi.Id))
                    .ExecuteDeleteAsync(token);
            }, ct);

            foreach (var group in expiredItems.GroupBy(x => x.UserId))
            {
                await _catalogService.TryCleanupOrphanedCustomProductsAsync(
                    group.Select(x => x.ProductId),
                    group.Key,
                    ct);
            }

            return deletedCount;
        }

        #region Helpers

        private Task<int> ReassignNotificationsAsync(IReadOnlyCollection<Guid> pantryItemIds, Guid? targetItemId, CancellationToken ct)
            => _dbContext.Notifications
                .Where(n => n.PantryItemId.HasValue && pantryItemIds.Contains(n.PantryItemId.Value))
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.PantryItemId, targetItemId), ct);

        private Task DismissUnreadNotificationsForItemsAsync(IReadOnlyCollection<Guid> pantryItemIds, CancellationToken ct)
            => pantryItemIds.Count == 0
                ? Task.CompletedTask
                : _dbContext.Notifications
                    .Where(n => !n.IsRead && n.PantryItemId.HasValue && pantryItemIds.Contains(n.PantryItemId.Value))
                    .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);

        private Task<int> ResetNotificationsForExtendedItemsAsync(IReadOnlyCollection<Guid> pantryItemIds, CancellationToken ct)
            => pantryItemIds.Count == 0
                ? Task.FromResult(0)
                : _dbContext.Notifications
                    .Where(n => n.PantryItemId.HasValue && pantryItemIds.Contains(n.PantryItemId.Value))
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(n => n.IsRead, true)
                        .SetProperty(n => n.PantryItemId, (Guid?)null), ct);

        private static Expression<Func<PantryItem, PantryItemDto>> ProjectToDto(Guid userId, Guid targetLangId) =>
            pi => new PantryItemDto
            {
                Id = pi.Id,
                ProductId = pi.ProductId,
                IsCustom = pi.Product.CreatedByUserId == userId,
                ProductName = pi.Product.Translations
                    .Where(t => t.LanguageId == targetLangId)
                    .Select(t => t.Name)
                    .FirstOrDefault() ?? pi.Product.Name,
                ImageUrl = pi.Product.ImageUrl,
                CategoryName = pi.Product.Category.Translations
                    .Where(t => t.LanguageId == targetLangId)
                    .Select(t => t.Name)
                    .FirstOrDefault() ?? pi.Product.Category.Name,
                CategoryImageUrl = pi.Product.Category.ImageUrl,
                StorageLocation = pi.StorageLocation,
                Status = pi.Status,
                Quantity = pi.Quantity,
                Unit = pi.Product.Unit,
                PurchaseDate = pi.PurchaseDate,
                ExpirationDate = pi.ExpirationDate
            };

        #endregion
    }
}
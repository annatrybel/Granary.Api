using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Shopping;
using Granary.Api.Services.Catalog;
using Granary.Api.Services.Interfaces;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Pantry;
using Granary.Api.Services.Results;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Shopping
{
    public class ShoppingListService : IShoppingListService
    {
        private readonly GranaryDbContext _dbContext;
        private readonly ILogger<ShoppingListService> _logger;
        private readonly ICatalogProductService _catalogService;
        private readonly IPantryItemService _pantryService;
        private readonly ILocalizationService _localizationService;
        private readonly TimeProvider _timeProvider;

        public ShoppingListService(
            GranaryDbContext dbContext,
            ILogger<ShoppingListService> logger,
            ICatalogProductService catalogService,
            IPantryItemService pantryService,
            ILocalizationService localizationService,
            TimeProvider timeProvider)
        {
            _dbContext = dbContext;
            _logger = logger;
            _catalogService = catalogService;
            _pantryService = pantryService;
            _localizationService = localizationService;
            _timeProvider = timeProvider;
        }

        public async Task<ServiceResult<IEnumerable<ShoppingListSummaryDto>>> GetUserListsAsync(
            Guid userId,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var resolvedLang = await _localizationService.ResolveLanguageAsync(lang, ct);
            var mainListName = await _localizationService.GetMainShoppingListNameAsync(resolvedLang, ct);

            var lists = await _dbContext.ShoppingLists
                .AsNoTracking()
                .Where(sl => sl.UserId == userId)
                .OrderByDescending(sl => sl.IsMain)
                .ThenBy(sl => sl.Name)
                .Select(sl => new ShoppingListSummaryDto
                {
                    Id = sl.Id,
                    Name = sl.IsMain ? mainListName : sl.Name,
                    IsMain = sl.IsMain,
                    TotalItemsCount = sl.Items.Count
                })
                .ToListAsync(ct);

            if (lists.Count == 0)
            {
                var mainList = new ShoppingList
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Name = "Główna lista",
                    IsMain = true,
                    CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
                };

                _dbContext.ShoppingLists.Add(mainList);
                await _dbContext.SaveChangesAsync(ct);

                return ServiceResult<IEnumerable<ShoppingListSummaryDto>>.Success(
                [
                    new ShoppingListSummaryDto
                    {
                        Id = mainList.Id,
                        Name = mainListName,
                        IsMain = true,
                        TotalItemsCount = 0
                    }
                ]);
            }

            return ServiceResult<IEnumerable<ShoppingListSummaryDto>>.Success(lists);
        }

        public async Task<ServiceResult<ShoppingListDetailDto>> GetListDetailsAsync(
            Guid userId,
            Guid listId,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var resolvedLang = await _localizationService.ResolveLanguageAsync(lang, ct);
            var targetLangId = resolvedLang.Id;
            var mainListName = await _localizationService.GetMainShoppingListNameAsync(resolvedLang, ct);

            var list = await _dbContext.ShoppingLists
                .AsNoTracking()
                .Where(sl => sl.Id == listId && sl.UserId == userId)
                .Select(sl => new
                {
                    sl.Id,
                    sl.Name,
                    sl.IsMain,
                    Items = sl.Items
                        .OrderByDescending(i => i.CreatedAt)
                        .Select(i => new
                        {
                            i.Id,
                            i.ProductId,
                            i.Name,
                            i.Quantity,
                            i.Unit,
                            i.CreatedAt,
                            i.IsBought,
                            ProductName = i.Product != null ? i.Product.Name : null,
                            TranslatedName = i.Product != null
                                ? i.Product.Translations
                                    .Where(t => t.LanguageId == targetLangId)
                                    .Select(t => t.Name)
                                    .FirstOrDefault()
                                : null,
                            TranslatedUnit = i.Product != null
                                ? i.Product.Translations
                                    .Where(t => t.LanguageId == targetLangId && t.Unit != null)
                                    .Select(t => t.Unit)
                                    .FirstOrDefault()
                                : null
                        })
                        .ToList()
                })
                .FirstOrDefaultAsync(ct);

            if (list == null)
            {
                return ServiceResult<ShoppingListDetailDto>.NotFound("ShoppingList.NotFound", "Wskazana lista zakupów nie istnieje.");
            }

            return ServiceResult<ShoppingListDetailDto>.Success(new ShoppingListDetailDto
            {
                Id = list.Id,
                Name = list.IsMain ? mainListName : list.Name,
                IsMain = list.IsMain,
                TotalItemsCount = list.Items.Count,
                Items = list.Items
                    .Select(i => new ShoppingItemDto
                    {
                        Id = i.Id,
                        ProductId = i.ProductId,
                        Name = i.TranslatedName ?? i.ProductName ?? i.Name,
                        Quantity = i.Quantity,
                        Unit = i.TranslatedUnit ?? i.Unit,
                        IsBought = i.IsBought,
                        CreatedAt = i.CreatedAt
                    })
                    .ToList()
            });
        }

        public async Task<ServiceResult<ShoppingListSummaryDto>> CreateListAsync(
            Guid userId,
            CreateShoppingListDto dto,
            CancellationToken ct = default)
        {
            var newList = new ShoppingList
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Name = dto.Name.Trim(),
                IsMain = false,
                CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
            };

            _dbContext.ShoppingLists.Add(newList);
            await _dbContext.SaveChangesAsync(ct);

            _logger.LogInformation("Użytkownik {UserId} stworzył nową listę zakupów '{ListName}'", userId, newList.Name);

            return ServiceResult<ShoppingListSummaryDto>.Success(new ShoppingListSummaryDto
            {
                Id = newList.Id,
                Name = newList.Name,
                IsMain = newList.IsMain,
                TotalItemsCount = 0
            });
        }

        public async Task<ServiceResult<bool>> DeleteListAsync(
            Guid userId,
            Guid listId,
            CancellationToken ct = default)
        {
            var list = await _dbContext.ShoppingLists.FirstOrDefaultAsync(sl => sl.Id == listId && sl.UserId == userId, ct);

            if (list == null) return ServiceResult<bool>.NotFound("ShoppingList.NotFound", "Nie znaleziono listy zakupów.");
            if (list.IsMain) return ServiceResult<bool>.Failure(Errors.CommonErrors.Conflict("ShoppingList", "Nie możesz usunąć głównej listy zakupów."));

            _dbContext.ShoppingLists.Remove(list);
            await _dbContext.SaveChangesAsync(ct);

            _logger.LogInformation("Usunięto listę zakupów {ListId}", listId);
            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<ShoppingItemDto>> AddItemAsync(
            Guid userId,
            Guid listId,
            AddShoppingItemDto dto,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var list = await _dbContext.ShoppingLists.FirstOrDefaultAsync(sl => sl.Id == listId && sl.UserId == userId, ct);
            if (list == null) return ServiceResult<ShoppingItemDto>.NotFound("ShoppingList.NotFound", "Nie znaleziono listy.");

            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            string itemName;
            Guid? productId = dto.ProductId;
            Product? prod = null;

            if (productId.HasValue)
            {
                var visibleIds = await _catalogService.GetVisibleProductIdsAsync([productId.Value], userId, ct);
                if (!visibleIds.Contains(productId.Value))
                {
                    return ServiceResult<ShoppingItemDto>.NotFound("Product.NotFound", "Produkt z bazy nie istnieje.");
                }

                prod = await _dbContext.Products
                    .AsNoTracking()
                    .Include(p => p.Translations)
                    .FirstOrDefaultAsync(p => p.Id == productId.Value, ct);

                if (prod == null) return ServiceResult<ShoppingItemDto>.NotFound("Product.NotFound", "Produkt z bazy nie istnieje.");
                itemName = prod.Name;
            }
            else if (!string.IsNullOrWhiteSpace(dto.CustomName))
            {
                itemName = dto.CustomName.Trim();
            }
            else
            {
                return ServiceResult<ShoppingItemDto>.Validation("ShoppingList.ProductNameRequired", "Podaj nazwę produktu.");
            }

            var item = new ShoppingListItem
            {
                Id = Guid.NewGuid(),
                ShoppingListId = listId,
                ProductId = productId,
                Name = itemName,
                Quantity = PantryNormalization.NormalizeQuantity(dto.Quantity),
                Unit = dto.Unit ?? "szt.",
                CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
            };

            _dbContext.ShoppingListItems.Add(item);
            await _dbContext.SaveChangesAsync(ct);

            var transName = prod?.Translations.FirstOrDefault(t => t.LanguageId == targetLangId)?.Name;

            return ServiceResult<ShoppingItemDto>.Success(new ShoppingItemDto
            {
                Id = item.Id,
                ProductId = item.ProductId,
                Name = transName ?? item.Name,
                Emoji = "🛒",
                Quantity = item.Quantity,
                Unit = item.Unit,
                CreatedAt = item.CreatedAt
            });
        }

        public async Task<ServiceResult<ShoppingItemDto>> UpdateItemAsync(
            Guid userId,
            Guid listId,
            Guid itemId,
            UpdateShoppingItemDto dto,
            CancellationToken ct = default)
        {
            var item = await _dbContext.ShoppingListItems
                .FirstOrDefaultAsync(i => i.Id == itemId && i.ShoppingListId == listId && i.ShoppingList.UserId == userId, ct);

            if (item == null) return ServiceResult<ShoppingItemDto>.NotFound("ShoppingListItem.NotFound", "Nie znaleziono pozycji.");

            if (!string.IsNullOrWhiteSpace(dto.Name)) item.Name = dto.Name.Trim();
            if (dto.Quantity.HasValue) item.Quantity = dto.Quantity.Value;
            if (!string.IsNullOrWhiteSpace(dto.Unit)) item.Unit = dto.Unit.Trim();
            if (dto.IsBought.HasValue) item.IsBought = dto.IsBought.Value;

            await _dbContext.SaveChangesAsync(ct);

            return ServiceResult<ShoppingItemDto>.Success(new ShoppingItemDto
            {
                Id = item.Id,
                ProductId = item.ProductId,
                Name = item.Name,
                Quantity = item.Quantity,
                Unit = item.Unit,
                IsBought = item.IsBought,
                CreatedAt = item.CreatedAt
            });
        }

        public async Task<ServiceResult<bool>> DeleteItemAsync(
            Guid userId,
            Guid listId,
            Guid itemId,
            CancellationToken ct = default)
        {
            var item = await _dbContext.ShoppingListItems
                .FirstOrDefaultAsync(i => i.Id == itemId && i.ShoppingListId == listId && i.ShoppingList.UserId == userId, ct);

            if (item == null) return ServiceResult<bool>.NotFound("ShoppingListItem.NotFound", "Nie znaleziono pozycji.");

            _dbContext.ShoppingListItems.Remove(item);
            await _dbContext.SaveChangesAsync(ct);
            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<bool>> DeleteItemsAsync(
            Guid userId,
            Guid listId,
            List<Guid> itemIds,
            CancellationToken ct = default)
        {
            if (itemIds is not { Count: > 0 })
                return ServiceResult<bool>.Validation("ShoppingList.NoItemsSelected", "Nie wybrano żadnych pozycji do usunięcia.");

            var listExists = await _dbContext.ShoppingLists
                .AnyAsync(l => l.Id == listId && l.UserId == userId, ct);
            if (!listExists)
                return ServiceResult<bool>.NotFound("ShoppingList.NotFound", "Nie znaleziono listy zakupów.");

            var itemsToDelete = await _dbContext.ShoppingListItems
                .Where(i => itemIds.Contains(i.Id) && i.ShoppingListId == listId && i.ShoppingList.UserId == userId)
                .ToListAsync(ct);

            if (itemsToDelete.Count > 0)
            {
                _dbContext.ShoppingListItems.RemoveRange(itemsToDelete);
                await _dbContext.SaveChangesAsync(ct);
            }

            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<bool>> BulkTransferToPantryAsync(
            Guid userId,
            Guid listId,
            BulkTransferToPantryDto dto,
            CancellationToken ct = default)
        {
            if (dto.ItemIds.Count == 0)
                return ServiceResult<bool>.Validation("ShoppingList.NoItemsSelected", "Nie zaznaczono żadnych produktów.");

            var itemsToTransfer = await _dbContext.ShoppingListItems
                .AsNoTracking()
                .Include(i => i.Product)
                .Where(i => dto.ItemIds.Contains(i.Id) && i.ShoppingListId == listId && i.ShoppingList.UserId == userId)
                .ToListAsync(ct);

            if (itemsToTransfer.Count == 0)
                return ServiceResult<bool>.NotFound("ShoppingListItem.NotFound", "Nie znaleziono wybranych pozycji.");

            var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
            var freeTextItems = itemsToTransfer.Where(i => i.ProductId == null).ToList();
            var resolvedByItemId = new Dictionary<Guid, ResolvedCatalogProduct>();

            if (freeTextItems.Count > 0)
            {
                var resolutionItems = freeTextItems
                    .Select(i => new CustomProductResolutionItem(i.Name, Unit: i.Unit))
                    .ToList();

                var resolvedResult = await _catalogService.ResolveOrCreateProductsAsync(resolutionItems, userId, ct);
                if (resolvedResult.IsFailure)
                {
                    return ServiceResult<bool>.Failure(resolvedResult.Error);
                }

                for (var i = 0; i < freeTextItems.Count; i++)
                {
                    resolvedByItemId[freeTextItems[i].Id] = resolvedResult.Data[i];
                }
            }

            var additions = new List<PantryStockAdditionItem>(itemsToTransfer.Count);
            foreach (var item in itemsToTransfer)
            {
                Guid targetProductId;
                int shelfLifeDays;

                if (item.ProductId is { } existingProductId)
                {
                    targetProductId = existingProductId;
                    shelfLifeDays = item.Product?.DefaultShelfLifeDays ?? 7;
                }
                else
                {
                    var resolved = resolvedByItemId[item.Id];
                    targetProductId = resolved.ProductId;
                    shelfLifeDays = resolved.DefaultShelfLifeDays;
                }

                var expiryDate = dto.DefaultExpirationDate ?? today.AddDays(shelfLifeDays);
                additions.Add(new PantryStockAdditionItem(
                    targetProductId,
                    PantryNormalization.NormalizeQuantity(item.Quantity),
                    dto.DestinationLocation,
                    expiryDate,
                    today));
            }

            var transferredIds = itemsToTransfer.Select(i => i.Id).ToList();

            await _dbContext.ExecuteInTransactionAsync(async token =>
            {
                await _pantryService.AddOrMergeStockBatchAsync(userId, additions, token);
                await _dbContext.ShoppingListItems
                    .Where(i => transferredIds.Contains(i.Id))
                    .ExecuteDeleteAsync(token);
            }, ct);

            _logger.LogInformation("Przeniesiono masowo {Count} produktów z listy zakupów do {Location}", itemsToTransfer.Count, dto.DestinationLocation);

            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<int>> AddItemsBulkAsync(
            Guid userId,
            Guid listId,
            IEnumerable<AddShoppingItemDto> dtos,
            CancellationToken ct = default)
        {
            var list = await _dbContext.ShoppingLists
                .Include(sl => sl.Items)
                .FirstOrDefaultAsync(sl => sl.Id == listId && sl.UserId == userId, ct);

            if (list == null)
                return ServiceResult<int>.NotFound("ShoppingList.NotFound", "Nie znaleziono wskazanej listy zakupów.");

            var dtoList = dtos?.ToList() ?? [];
            if (dtoList.Count == 0)
                return ServiceResult<int>.Success(0);

            var catalogProductIds = dtoList
                .Where(d => d.ProductId.HasValue)
                .Select(d => d.ProductId!.Value)
                .Distinct()
                .ToList();

            var visibleCatalogProductIds = await _catalogService.GetVisibleProductIdsAsync(catalogProductIds, userId, ct);

            var existingCatalogProducts = visibleCatalogProductIds.Count > 0
                ? await _dbContext.Products
                    .AsNoTracking()
                    .Where(p => visibleCatalogProductIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id, p => p.Name, ct)
                : new Dictionary<Guid, string>();

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var newItemsToAdd = new List<ShoppingListItem>();

            foreach (var dto in dtoList)
            {
                string name;
                Guid? productId = dto.ProductId;

                if (productId.HasValue && existingCatalogProducts.TryGetValue(productId.Value, out var prodName))
                {
                    name = prodName;
                }
                else if (!string.IsNullOrWhiteSpace(dto.CustomName))
                {
                    name = dto.CustomName.Trim();
                    productId = null;
                }
                else
                {
                    continue;
                }

                var alreadyExists = list.Items.Any(i =>
                    (productId.HasValue && i.ProductId == productId) ||
                    (!productId.HasValue && string.Equals(i.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)));

                if (alreadyExists)
                {
                    continue;
                }

                var newItem = new ShoppingListItem
                {
                    Id = Guid.NewGuid(),
                    ShoppingListId = listId,
                    ProductId = productId,
                    Name = name,
                    Quantity = PantryNormalization.NormalizeQuantity(dto.Quantity),
                    Unit = !string.IsNullOrWhiteSpace(dto.Unit) ? dto.Unit : "szt.",
                    CreatedAt = now
                };

                newItemsToAdd.Add(newItem);
                list.Items.Add(newItem);
            }

            if (newItemsToAdd.Count > 0)
            {
                _dbContext.ShoppingListItems.AddRange(newItemsToAdd);
                await _dbContext.SaveChangesAsync(ct);
            }

            _logger.LogInformation("Dodano {Count} nowych unikalnych pozycji do listy {ListId}", newItemsToAdd.Count, listId);
            return ServiceResult<int>.Success(newItemsToAdd.Count);
        }
    }
}

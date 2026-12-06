using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Models.Enums;
using Granary.Api.Services.Auth;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Catalog
{
    public class CatalogProductService : ICatalogProductService
    {
        private readonly GranaryDbContext _dbContext;
        private readonly ILocalizationService _localizationService;
        private readonly IFileStorageService _fileStorageService;

        public CatalogProductService(
            GranaryDbContext dbContext,
            ILocalizationService localizationService,
            IFileStorageService fileStorageService)
        {
            _dbContext = dbContext;
            _localizationService = localizationService;
            _fileStorageService = fileStorageService;
        }

        private static IQueryable<CatalogProductDto> ProjectToDto(
            IQueryable<Product> query,
            Guid targetLangId)
            => query.Select(p => new CatalogProductDto
            {
                Id = p.Id,
                Name = p.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Name,
                ImageUrl = p.ImageUrl,
                DefaultUnit = p.Unit,
                DefaultShelfLifeDays = p.DefaultShelfLifeDays ?? 7,
                CategoryId = p.CategoryId,
                CategoryName = p.Category.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Category.Name,
                CategoryImageUrl = p.Category.ImageUrl,
                CreatedByUserId = p.CreatedByUserId
            });

        public async Task<ServiceResult<IEnumerable<CatalogProductDto>>> SearchAsync(
            string? query,
            Guid? categoryId,
            bool excludePantry,
            ActorContext actor,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var dbQuery = _dbContext.Products
                .AsNoTracking()
                .Where(p => p.CreatedByUserId == null || (actor.IsAuthenticated && p.CreatedByUserId == actor.UserId));

            if (excludePantry && actor.IsAuthenticated)
            {
                dbQuery = dbQuery.Where(p => !_dbContext.PantryItems.Any(pi =>
                    pi.UserId == actor.UserId && pi.Status == PantryItemStatus.Active && pi.ProductId == p.Id));
            }

            if (categoryId.HasValue && categoryId.Value != Guid.Empty)
            {
                dbQuery = dbQuery.Where(p => p.CategoryId == categoryId.Value);
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                var pattern = query.Trim().ToContainsPattern();
                dbQuery = dbQuery.Where(p =>
                    EF.Functions.ILike(p.Name, pattern, "\\") ||
                    p.Translations.Any(t => t.LanguageId == targetLangId && EF.Functions.ILike(t.Name, pattern, "\\"))
                );
            }

            var results = await ProjectToDto(dbQuery, targetLangId)
                .OrderBy(p => p.Name)
                .Take(50)
                .ToListAsync(ct);

            return ServiceResult<IEnumerable<CatalogProductDto>>.Success(results);
        }

        public async Task<ServiceResult<AdminCatalogProductsPageDto>> SearchForAdminAsync(
            AdminCatalogProductsQueryDto query,
            string lang = "pl",
            CancellationToken ct = default)
        {
            const int maxPageSize = 100;
            var page = Math.Max(query.Page, 1);
            var pageSize = Math.Clamp(query.PageSize, 1, maxPageSize);
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var products = _dbContext.Products.AsNoTracking();

            if (query.IsCustom.HasValue)
            {
                products = query.IsCustom.Value
                    ? products.Where(p => p.CreatedByUserId != null)
                    : products.Where(p => p.CreatedByUserId == null);
            }

            if (query.CategoryId.HasValue && query.CategoryId.Value != Guid.Empty)
            {
                products = products.Where(p => p.CategoryId == query.CategoryId.Value);
            }

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var pattern = query.Search.Trim().ToContainsPattern();
                products = products.Where(p =>
                    EF.Functions.ILike(p.Name, pattern, "\\") ||
                    p.Translations.Any(t => EF.Functions.ILike(t.Name, pattern, "\\")));
            }

            var descending = string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase);
            var ordered = (query.SortBy?.Trim().ToLowerInvariant()) switch
            {
                "shelflife" => descending ? products.OrderByDescending(p => p.DefaultShelfLifeDays) : products.OrderBy(p => p.DefaultShelfLifeDays),
                "category" => descending
                    ? products.OrderByDescending(p => p.Category.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Category.Name)
                    : products.OrderBy(p => p.Category.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Category.Name),
                _ => descending
                    ? products.OrderByDescending(p => p.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Name)
                    : products.OrderBy(p => p.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Name)
            };

            var totalCount = await products.CountAsync(ct);

            var pageQuery = ordered
                .ThenBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize);

            var rawItems = await pageQuery
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    LocalizedName = p.Translations
                        .Where(t => t.LanguageId == targetLangId)
                        .Select(t => t.Name)
                        .FirstOrDefault() ?? p.Name,
                    p.ImageUrl,
                    p.Unit,
                    p.DefaultShelfLifeDays,
                    p.CategoryId,
                    CategoryName = p.Category.Name,
                    LocalizedCategoryName = p.Category.Translations
                        .Where(t => t.LanguageId == targetLangId)
                        .Select(t => t.Name)
                        .FirstOrDefault() ?? p.Category.Name,
                    CategoryImageUrl = p.Category.ImageUrl,
                    p.CreatedByUserId,
                    Translations = p.Translations
                        .Select(t => new { Code = t.Language.Code, t.Name })
                        .ToList()
                })
                .ToListAsync(ct);

            var items = rawItems.Select(p => new CatalogProductDto
            {
                Id = p.Id,
                Name = p.Name,
                LocalizedName = p.LocalizedName,
                ImageUrl = p.ImageUrl,
                DefaultUnit = p.Unit,
                DefaultShelfLifeDays = p.DefaultShelfLifeDays ?? 7,
                CategoryId = p.CategoryId,
                CategoryName = p.CategoryName,
                LocalizedCategoryName = p.LocalizedCategoryName,
                CategoryImageUrl = p.CategoryImageUrl,
                CreatedByUserId = p.CreatedByUserId,
                Translations = p.Translations
                    .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase)
            }).ToList();

            var customCount = await _dbContext.Products.CountAsync(p => p.CreatedByUserId != null, ct);

            return ServiceResult<AdminCatalogProductsPageDto>.Success(new AdminCatalogProductsPageDto
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
                CustomProductsCount = customCount
            });
        }

        public async Task<ServiceResult<CatalogProductDto>> GetByIdAsync(
            Guid id,
            ActorContext actor,
            string lang = "pl",
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var productQuery = _dbContext.Products
                .AsNoTracking()
                .Where(p => p.Id == id && (p.CreatedByUserId == null || actor.IsAdmin || (actor.IsAuthenticated && p.CreatedByUserId == actor.UserId)));

            var product = await ProjectToDto(productQuery, targetLangId)
                .FirstOrDefaultAsync(ct);

            return product != null
                ? ServiceResult<CatalogProductDto>.Success(product)
                : ServiceResult<CatalogProductDto>.NotFound("Product.NotFound", $"Produkt w katalogu o ID '{id}' nie został znaleziony.");
        }

        public async Task<ServiceResult<CatalogProductDto>> CreateAsync(
            CreateOrUpdateCatalogProductDto createDto,
            ActorContext actor,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(createDto.Name))
            {
                return ServiceResult<CatalogProductDto>.Validation("Product.NameRequired", "Nazwa produktu jest wymagana.");
            }

            if (!actor.IsAdmin && !actor.IsAuthenticated)
            {
                return ServiceResult<CatalogProductDto>.Failure(CommonErrors.Unauthorized());
            }

            if (!await _dbContext.Categories.AnyAsync(c => c.Id == createDto.CategoryId, ct))
            {
                return ServiceResult<CatalogProductDto>.NotFound("Category.NotFound", "Wskazana kategoria nie istnieje.");
            }

            var imageResult = await _fileStorageService.ProcessImageAsync(createDto.ImageUrl, null, "products", ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<CatalogProductDto>.Failure(imageResult.Error);
            }

            var product = new Product
            {
                Id = Guid.NewGuid(),
                CategoryId = createDto.CategoryId,
                Name = createDto.Name.Trim(),
                ImageUrl = imageResult.Data,
                Unit = UnitNormalization.NormalizeCanonical(createDto.DefaultUnit),
                DefaultShelfLifeDays = createDto.DefaultShelfLifeDays,
                CreatedByUserId = actor.IsAdmin ? null : actor.UserId
            };

            _dbContext.Products.Add(product);

            if (actor.IsAdmin && createDto.Translations is { Count: > 0 })
            {
                await ApplyProductTranslationsAsync(product, createDto.Translations, removeUnmanaged: false, ct);
            }

            await _dbContext.SaveChangesAsync(ct);

            return actor.IsAdmin
                ? await GetAdminDtoByIdAsync(product.Id, ct)
                : await GetByIdAsync(product.Id, actor, ct: ct);
        }

        public async Task<ServiceResult<CatalogProductDto>> UpdateAsync(
            Guid id,
            CreateOrUpdateCatalogProductDto updateDto,
            ActorContext actor,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(updateDto.Name))
            {
                return ServiceResult<CatalogProductDto>.Validation("Product.NameRequired", "Nazwa produktu jest wymagana.");
            }

            var product = await _dbContext.Products
                .Include(p => p.Translations)
                .FirstOrDefaultAsync(p => p.Id == id, ct);

            if (product == null)
            {
                return ServiceResult<CatalogProductDto>.NotFound("Product.NotFound", $"Produkt o ID '{id}' nie został znaleziony.");
            }

            if (!actor.IsAdmin && (!actor.IsAuthenticated || product.CreatedByUserId != actor.UserId))
            {
                return ServiceResult<CatalogProductDto>.Failure(CommonErrors.Forbidden("Brak uprawnień do edycji tego produktu w katalogu."));
            }

            if (actor.IsAdmin && product.CreatedByUserId != null)
            {
                return ServiceResult<CatalogProductDto>.Failure(
                    ServiceError.Conflict(
                        "Product.CustomCannotBeEditedDirectly",
                        "Nie można bezpośrednio edytować prywatnego produktu użytkownika. Użyj akcji przekształcenia w produkt oficjalny."));
            }

            if (!await _dbContext.Categories.AnyAsync(c => c.Id == updateDto.CategoryId, ct))
            {
                return ServiceResult<CatalogProductDto>.NotFound("Category.NotFound", "Wskazana kategoria nie istnieje.");
            }

            var imageResult = await _fileStorageService.ProcessImageAsync(updateDto.ImageUrl, product.ImageUrl, "products", ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<CatalogProductDto>.Failure(imageResult.Error);
            }

            var trimmedName = updateDto.Name.Trim();
            var baseNameChanged = !string.Equals(product.Name, trimmedName, StringComparison.Ordinal);
            if (actor.IsAdmin && updateDto.Translations is { Count: > 0 })
            {
                product.Name = trimmedName;
                await ApplyProductTranslationsAsync(product, updateDto.Translations, removeUnmanaged: baseNameChanged, ct);
            }
            else
            {
                ApplyProductRename(product, trimmedName);
            }

            product.CategoryId = updateDto.CategoryId;
            product.ImageUrl = imageResult.Data;
            product.Unit = UnitNormalization.NormalizeCanonical(updateDto.DefaultUnit);
            product.DefaultShelfLifeDays = updateDto.DefaultShelfLifeDays;

            await _dbContext.SaveChangesAsync(ct);
            return actor.IsAdmin
                ? await GetAdminDtoByIdAsync(product.Id, ct)
                : await GetByIdAsync(product.Id, actor, ct: ct);
        }

        public async Task<ServiceResult<CatalogProductDto>> PromoteAsync(
            Guid id,
            PromoteCatalogProductDto? dto = null,
            CancellationToken ct = default)
        {
            var product = await _dbContext.Products
                .Include(p => p.Translations)
                .FirstOrDefaultAsync(p => p.Id == id, ct);

            if (product == null)
            {
                return ServiceResult<CatalogProductDto>.NotFound("Product.NotFound", $"Produkt o ID '{id}' nie został znaleziony.");
            }

            if (product.CreatedByUserId == null)
            {
                return ServiceResult<CatalogProductDto>.Failure(
                    ServiceError.Conflict("Product.AlreadyOfficial", "Ten produkt jest już produktem oficjalnym."));
            }

            var targetName = !string.IsNullOrWhiteSpace(dto?.Name) ? dto.Name.Trim() : product.Name.Trim();
            if (string.IsNullOrWhiteSpace(targetName))
            {
                return ServiceResult<CatalogProductDto>.Validation("Product.NameRequired", "Nazwa produktu jest wymagana.");
            }

            var targetCategoryId = dto is { CategoryId: var cid } && cid.HasValue && cid.Value != Guid.Empty
                ? cid.Value
                : product.CategoryId;

            if (!await _dbContext.Categories.AnyAsync(c => c.Id == targetCategoryId, ct))
            {
                return ServiceResult<CatalogProductDto>.NotFound("Category.NotFound", "Wskazana kategoria nie istnieje.");
            }

            var normalizedTargetName = targetName.ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
            var officialNameConflict = await _dbContext.Products
                .AsNoTracking()
                .AnyAsync(
                    p => p.CreatedByUserId == null && p.Id != product.Id && p.Name.Trim().ToLower() == normalizedTargetName,
                    ct);
#pragma warning restore CA1304, CA1311, CA1862

            if (officialNameConflict)
            {
                return ServiceResult<CatalogProductDto>.Failure(
                    ServiceError.Conflict("Product.NameConflict", "Oficjalny produkt o tej nazwie już istnieje w katalogu."));
            }

            if (dto?.ImageUrl is not null)
            {
                var requestedImageUrl = string.IsNullOrWhiteSpace(dto.ImageUrl) ? null : dto.ImageUrl;
                var imageResult = await _fileStorageService.ProcessImageAsync(requestedImageUrl, product.ImageUrl, "products", ct);
                if (imageResult.IsFailure)
                {
                    return ServiceResult<CatalogProductDto>.Failure(imageResult.Error);
                }

                product.ImageUrl = imageResult.Data;
            }

            var baseNameChanged = !string.Equals(product.Name, targetName, StringComparison.Ordinal);
            if (dto?.Translations is { Count: > 0 })
            {
                product.Name = targetName;
                await ApplyProductTranslationsAsync(product, dto.Translations, removeUnmanaged: baseNameChanged, ct);
            }
            else
            {
                ApplyProductRename(product, targetName);
            }

            product.CategoryId = targetCategoryId;
            product.Unit = UnitNormalization.NormalizeCanonical(
                !string.IsNullOrWhiteSpace(dto?.DefaultUnit) ? dto.DefaultUnit : product.Unit);
            product.DefaultShelfLifeDays = dto?.DefaultShelfLifeDays ?? product.DefaultShelfLifeDays ?? 7;
            product.CreatedByUserId = null;

            await _dbContext.SaveChangesAsync(ct);
            return await GetAdminDtoByIdAsync(product.Id, ct);
        }

        public async Task<ServiceResult<bool>> DeleteAsync(
            Guid id,
            ActorContext actor,
            CancellationToken ct = default)
        {
            var product = await _dbContext.Products.FindAsync([id], ct);
            if (product == null)
            {
                return ServiceResult<bool>.NotFound("Product.NotFound", $"Produkt o ID '{id}' nie został znaleziony.");
            }

            if (!actor.IsAdmin && (!actor.IsAuthenticated || product.CreatedByUserId != actor.UserId))
            {
                return ServiceResult<bool>.Failure(CommonErrors.Forbidden("Brak uprawnień do usunięcia tego produktu z katalogu."));
            }

            var imageUrl = product.ImageUrl;

            if (actor.IsAdmin && product.CreatedByUserId != null)
            {
                await _dbContext.ExecuteInTransactionAsync(async token =>
                {
                    var pantryItemIds = await _dbContext.PantryItems
                        .Where(pi => pi.ProductId == id)
                        .Select(pi => pi.Id)
                        .ToListAsync(token);

                    if (pantryItemIds.Count > 0)
                    {
                        await _dbContext.Notifications
                            .Where(n => n.PantryItemId != null && pantryItemIds.Contains(n.PantryItemId.Value))
                            .ExecuteDeleteAsync(token);

                        await _dbContext.PantryItems
                            .Where(pi => pi.ProductId == id)
                            .ExecuteDeleteAsync(token);
                    }

                    await _dbContext.ShoppingListItems
                        .Where(sli => sli.ProductId == id)
                        .ExecuteDeleteAsync(token);

                    await _dbContext.RecipeIngredients
                        .Where(ri => ri.ProductId == id)
                        .ExecuteDeleteAsync(token);

                    await _dbContext.ProductTranslations
                        .Where(pt => pt.ProductId == id)
                        .ExecuteDeleteAsync(token);

                    await _dbContext.Products
                        .Where(p => p.Id == id)
                        .ExecuteDeleteAsync(token);
                }, ct);

                await _fileStorageService.DeleteFileAsync(imageUrl, ct);
                return ServiceResult<bool>.Success(true);
            }

            var isUnreferenced = await FilterUnreferencedProducts(_dbContext.Products.Where(p => p.Id == id))
                .AnyAsync(ct);

            if (!isUnreferenced)
            {
                return ServiceResult<bool>.Failure(CommonErrors.Conflict("Product", "Nie można usunąć produktu, ponieważ jest powiązany z przepisami, lodówką lub listą zakupów."));
            }

            _dbContext.Products.Remove(product);
            await _dbContext.SaveChangesAsync(ct);
            await _fileStorageService.DeleteFileAsync(imageUrl, ct);

            return ServiceResult<bool>.Success(true);
        }

        public async Task<ServiceResult<IEnumerable<CategoryDto>>> GetCategoriesAsync(
            string lang = "pl",
            CancellationToken ct = default)
        {
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var categories = await _dbContext.Categories
                .AsNoTracking()
                .OrderBy(c => c.DisplayOrder)
                .Select(c => new CategoryDto
                {
                    Id = c.Id,
                    Name = c.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? c.Name,
                    ImageUrl = c.ImageUrl,
                    DisplayOrder = c.DisplayOrder,
                    IsPantryStaple = c.IsPantryStaple
                })
                .ToListAsync(ct);

            return ServiceResult<IEnumerable<CategoryDto>>.Success(categories);
        }

        public async Task<ServiceResult<ResolvedCatalogProduct>> ResolveOrCreateProductAsync(
            CustomProductResolutionItem item,
            Guid ownerUserId,
            CancellationToken ct = default)
        {
            var batchResult = await ResolveOrCreateProductsAsync([item], ownerUserId, ct);
            if (batchResult.IsFailure)
            {
                return ServiceResult<ResolvedCatalogProduct>.Failure(batchResult.Error);
            }

            return ServiceResult<ResolvedCatalogProduct>.Success(batchResult.Data[0]);
        }

        public async Task<ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>> ResolveOrCreateProductsAsync(
            IReadOnlyList<CustomProductResolutionItem> items,
            Guid ownerUserId,
            CancellationToken ct = default)
        {
            if (items.Count == 0)
            {
                return ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>.Success([]);
            }

            if (ownerUserId == Guid.Empty)
            {
                return ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>.Failure(CommonErrors.Unauthorized());
            }

            var validationError = await ValidateResolutionItemsAsync(items, ct);
            if (validationError is not null)
            {
                return ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>.Failure(validationError);
            }

            var normalizedEntries = items
                .Select(item =>
                {
                    var trimmed = item.Name.Trim();
                    return new NormalizedProductEntry(item, trimmed, trimmed.ToLowerInvariant());
                })
                .ToList();

            var existingByName = await FindExistingProductsByNameAsync(normalizedEntries, ownerUserId, ct);

            Guid? fallbackCategoryId = null;
            var needsFallbackCategory = normalizedEntries.Any(e =>
                !existingByName.ContainsKey(e.NormalizedName)
                && (!e.Item.CategoryId.HasValue || e.Item.CategoryId.Value == Guid.Empty));

            if (needsFallbackCategory)
            {
                fallbackCategoryId = await ResolveFallbackCategoryIdAsync(ct);
                if (!fallbackCategoryId.HasValue)
                {
                    return ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>.Failure(
                        ServiceError.Unexpected("Category.MissingFallback", "Brak skonfigurowanych kategorii produktów."));
                }
            }

            return await CreateMissingProductsAsync(normalizedEntries, existingByName, fallbackCategoryId, ownerUserId, ct);
        }

        private async Task<ServiceError?> ValidateResolutionItemsAsync(
            IReadOnlyList<CustomProductResolutionItem> items,
            CancellationToken ct)
        {
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Name))
                {
                    return ServiceError.Validation("Product.NameRequired", "Nazwa produktu jest wymagana.");
                }
            }

            var suppliedCategoryIds = items
                .Where(i => i.CategoryId.HasValue && i.CategoryId.Value != Guid.Empty)
                .Select(i => i.CategoryId!.Value)
                .Distinct()
                .ToList();

            if (suppliedCategoryIds.Count > 0)
            {
                var foundCategoryCount = await _dbContext.Categories
                    .AsNoTracking()
                    .CountAsync(c => suppliedCategoryIds.Contains(c.Id), ct);

                if (foundCategoryCount != suppliedCategoryIds.Count)
                {
                    return ServiceError.NotFound("Category.NotFound", "Wskazana kategoria nie istnieje.");
                }
            }

            return null;
        }

        private async Task<Dictionary<string, ResolvedCatalogProduct>> FindExistingProductsByNameAsync(
            List<NormalizedProductEntry> entries,
            Guid ownerUserId,
            CancellationToken ct)
        {
            var distinctNames = entries
                .Select(x => x.NormalizedName)
                .Distinct(StringComparer.Ordinal)
                .ToList();

#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
            var candidates = await _dbContext.Products
                .AsNoTracking()
                .Where(p => (p.CreatedByUserId == null || p.CreatedByUserId == ownerUserId)
                            && distinctNames.Contains(p.Name.Trim().ToLower()))
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.Unit,
                    p.DefaultShelfLifeDays,
                    p.CreatedByUserId
                })
                .ToListAsync(ct);
#pragma warning restore CA1304, CA1311, CA1862

            return candidates
                .GroupBy(p => p.Name.Trim().ToLowerInvariant(), StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var best = g.OrderBy(p => p.CreatedByUserId != null).First();
                        return new ResolvedCatalogProduct(
                            best.Id,
                            best.Name,
                            best.Unit,
                            best.DefaultShelfLifeDays ?? 7,
                            CreatedNew: false);
                    },
                    StringComparer.Ordinal);
        }

        private async Task<Guid?> ResolveFallbackCategoryIdAsync(CancellationToken ct)
        {
#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
            return await _dbContext.Categories
                .AsNoTracking()
                .Where(c => c.Name.ToLower() == "inne")
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(ct)
            ?? await _dbContext.Categories
                .AsNoTracking()
                .OrderBy(c => c.DisplayOrder)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(ct);
#pragma warning restore CA1304, CA1311, CA1862
        }

        private async Task<ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>> CreateMissingProductsAsync(
            List<NormalizedProductEntry> entries,
            Dictionary<string, ResolvedCatalogProduct> resolvedByName,
            Guid? fallbackCategoryId,
            Guid ownerUserId,
            CancellationToken ct)
        {
            var newProductsToInsert = new List<Product>();
            var resolved = new List<ResolvedCatalogProduct>(entries.Count);

            foreach (var entry in entries)
            {
                if (resolvedByName.TryGetValue(entry.NormalizedName, out var alreadyKnown))
                {
                    resolved.Add(alreadyKnown);
                    continue;
                }

                var targetCategoryId = entry.Item.CategoryId is { } catId && catId != Guid.Empty
                    ? catId
                    : fallbackCategoryId!.Value;

                string? persistedImageUrl = null;
                if (!string.IsNullOrWhiteSpace(entry.Item.ImageUrl))
                {
                    var imageResult = await _fileStorageService.ProcessImageAsync(entry.Item.ImageUrl, null, "products", ct);
                    if (imageResult.IsFailure)
                    {
                        foreach (var pending in newProductsToInsert.Where(p => _fileStorageService.IsManagedUrl(p.ImageUrl)))
                        {
                            await _fileStorageService.DeleteFileAsync(pending.ImageUrl, ct);
                        }

                        return ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>.Failure(imageResult.Error);
                    }

                    persistedImageUrl = imageResult.Data;
                }

                var product = new Product
                {
                    Id = Guid.NewGuid(),
                    Name = entry.TrimmedName,
                    CategoryId = targetCategoryId,
                    ImageUrl = persistedImageUrl,
                    Unit = UnitNormalization.NormalizeCanonical(entry.Item.Unit),
                    DefaultShelfLifeDays = entry.Item.DefaultShelfLifeDays,
                    CreatedByUserId = ownerUserId,
                    CreatedAt = DateTime.UtcNow
                };

                newProductsToInsert.Add(product);
                resolvedByName[entry.NormalizedName] = new ResolvedCatalogProduct(
                    product.Id,
                    product.Name,
                    product.Unit,
                    product.DefaultShelfLifeDays ?? 7,
                    CreatedNew: false);

                resolved.Add(new ResolvedCatalogProduct(
                    product.Id,
                    product.Name,
                    product.Unit,
                    product.DefaultShelfLifeDays ?? 7,
                    CreatedNew: true));
            }

            if (newProductsToInsert.Count > 0)
            {
                _dbContext.Products.AddRange(newProductsToInsert);
                await _dbContext.SaveChangesAsync(ct);
            }

            return ServiceResult<IReadOnlyList<ResolvedCatalogProduct>>.Success(resolved);
        }

        private readonly record struct NormalizedProductEntry(
            CustomProductResolutionItem Item,
            string TrimmedName,
            string NormalizedName);

        public async Task<ServiceResult<bool>> UpdateOwnerCustomProductAsync(
            Guid productId,
            Guid ownerUserId,
            UpdateOwnerCustomProductCommand command,
            CancellationToken ct = default)
        {
            var product = await _dbContext.Products
                .Include(p => p.Translations)
                .FirstOrDefaultAsync(p => p.Id == productId, ct);

            if (product == null)
            {
                return ServiceResult<bool>.NotFound("Product.NotFound", $"Produkt o ID '{productId}' nie został znaleziony.");
            }

            if (product.CreatedByUserId == null)
            {
                return ServiceResult<bool>.Success(false);
            }

            if (product.CreatedByUserId != ownerUserId)
            {
                return ServiceResult<bool>.Failure(CommonErrors.Forbidden("Brak uprawnień do edycji tego produktu w katalogu."));
            }

            if (command.CategoryId is { } catId && catId != Guid.Empty)
            {
                if (!await _dbContext.Categories.AnyAsync(c => c.Id == catId, ct))
                {
                    return ServiceResult<bool>.NotFound("Category.NotFound", "Wskazana kategoria nie istnieje.");
                }

                product.CategoryId = catId;
            }

            if (!string.IsNullOrWhiteSpace(command.Name))
            {
                ApplyProductRename(product, command.Name.Trim());
            }

            if (!string.IsNullOrWhiteSpace(command.Unit))
            {
                product.Unit = UnitNormalization.NormalizeCanonical(command.Unit);
            }

            if (command.ImageUrl != product.ImageUrl)
            {
                var imageResult = await _fileStorageService.ProcessImageAsync(
                    command.ImageUrl,
                    product.ImageUrl,
                    "products",
                    ct);
                if (imageResult.IsFailure)
                {
                    return ServiceResult<bool>.Failure(imageResult.Error);
                }

                product.ImageUrl = imageResult.Data;
            }

            await _dbContext.SaveChangesAsync(ct);
            return ServiceResult<bool>.Success(true);
        }

        public async Task<IReadOnlySet<Guid>> GetVisibleProductIdsAsync(
            IEnumerable<Guid> candidateProductIds,
            Guid viewerUserId,
            CancellationToken ct = default)
        {
            var ids = candidateProductIds
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();

            if (ids.Count == 0)
            {
                return new HashSet<Guid>();
            }

            return await _dbContext.Products
                .AsNoTracking()
                .Where(p => ids.Contains(p.Id)
                            && (p.CreatedByUserId == null || (viewerUserId != Guid.Empty && p.CreatedByUserId == viewerUserId)))
                .Select(p => p.Id)
                .ToHashSetAsync(ct);
        }

        public async Task<int> TryCleanupOrphanedCustomProductsAsync(
            IEnumerable<Guid> candidateProductIds,
            Guid ownerUserId,
            CancellationToken ct = default)
        {
            if (ownerUserId == Guid.Empty)
            {
                return 0;
            }

            var ids = candidateProductIds
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();

            if (ids.Count == 0)
            {
                return 0;
            }

            var orphaned = await FilterUnreferencedProducts(
                    _dbContext.Products.Where(p => ids.Contains(p.Id) && p.CreatedByUserId == ownerUserId))
                .ToListAsync(ct);

            if (orphaned.Count == 0)
            {
                return 0;
            }

            var imageUrls = orphaned
                .Select(p => p.ImageUrl)
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .ToList();

            _dbContext.Products.RemoveRange(orphaned);
            await _dbContext.SaveChangesAsync(ct);

            foreach (var imageUrl in imageUrls)
            {
                await _fileStorageService.DeleteFileAsync(imageUrl, ct);
            }

            return orphaned.Count;
        }

        private IQueryable<Product> FilterUnreferencedProducts(IQueryable<Product> query)
            => query.Where(p => !_dbContext.PantryItems.Any(pi => pi.ProductId == p.Id)
                             && !_dbContext.RecipeIngredients.Any(ri => ri.ProductId == p.Id)
                             && !_dbContext.ShoppingListItems.Any(sli => sli.ProductId == p.Id));

        private void ApplyProductRename(Product product, string trimmedNewName)
        {
            if (!string.Equals(product.Name, trimmedNewName, StringComparison.Ordinal))
            {
                product.Name = trimmedNewName;
                if (product.Translations.Count > 0)
                {
                    _dbContext.ProductTranslations.RemoveRange(product.Translations);
                }
            }
        }

        private async Task ApplyProductTranslationsAsync(
            Product product,
            Dictionary<string, string?> submittedTranslations,
            bool removeUnmanaged = false,
            CancellationToken ct = default)
        {
            var activeLanguages = await _localizationService.GetActiveLanguagesAsync(ct);
            var nonDefaultByCode = activeLanguages
                .Where(l => !l.IsDefault)
                .ToDictionary(l => l.Code.Trim(), l => l.Id, StringComparer.OrdinalIgnoreCase);

            var normalizedByLangId = new Dictionary<Guid, string?>();
            foreach (var (langCode, rawValue) in submittedTranslations)
            {
                if (nonDefaultByCode.TryGetValue(langCode.Trim(), out var langId))
                {
                    normalizedByLangId[langId] = rawValue;
                }
            }

            var existingByLangId = product.Translations.ToDictionary(t => t.LanguageId);

            if (removeUnmanaged)
            {
                foreach (var (langId, existing) in existingByLangId.ToList())
                {
                    if (!normalizedByLangId.ContainsKey(langId))
                    {
                        _dbContext.ProductTranslations.Remove(existing);
                        product.Translations.Remove(existing);
                        existingByLangId.Remove(langId);
                    }
                }
            }

            foreach (var (langId, rawValue) in normalizedByLangId)
            {
                var trimmed = rawValue?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    if (existingByLangId.TryGetValue(langId, out var existing))
                    {
                        _dbContext.ProductTranslations.Remove(existing);
                        product.Translations.Remove(existing);
                        existingByLangId.Remove(langId);
                    }
                    continue;
                }

                var truncated = trimmed.Length > 200 ? trimmed[..200] : trimmed;
                if (existingByLangId.TryGetValue(langId, out var toUpdate))
                {
                    toUpdate.Name = truncated;
                }
                else
                {
                    var added = new ProductTranslation
                    {
                        Id = Guid.NewGuid(),
                        ProductId = product.Id,
                        LanguageId = langId,
                        Name = truncated
                    };
                    _dbContext.ProductTranslations.Add(added);
                    product.Translations.Add(added);
                    existingByLangId[langId] = added;
                }
            }
        }

        private async Task<ServiceResult<CatalogProductDto>> GetAdminDtoByIdAsync(Guid id, CancellationToken ct)
        {
            var raw = await _dbContext.Products
                .AsNoTracking()
                .Where(p => p.Id == id)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.ImageUrl,
                    p.Unit,
                    p.DefaultShelfLifeDays,
                    p.CategoryId,
                    CategoryName = p.Category.Name,
                    CategoryImageUrl = p.Category.ImageUrl,
                    p.CreatedByUserId,
                    Translations = p.Translations
                        .Select(t => new { Code = t.Language.Code, t.Name })
                        .ToList()
                })
                .FirstOrDefaultAsync(ct);

            return raw != null
                ? ServiceResult<CatalogProductDto>.Success(new CatalogProductDto
                {
                    Id = raw.Id,
                    Name = raw.Name,
                    ImageUrl = raw.ImageUrl,
                    DefaultUnit = raw.Unit,
                    DefaultShelfLifeDays = raw.DefaultShelfLifeDays ?? 7,
                    CategoryId = raw.CategoryId,
                    CategoryName = raw.CategoryName,
                    CategoryImageUrl = raw.CategoryImageUrl,
                    CreatedByUserId = raw.CreatedByUserId,
                    Translations = raw.Translations
                        .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase)
                })
                : ServiceResult<CatalogProductDto>.NotFound("Product.NotFound", $"Produkt w katalogu o ID '{id}' nie został znaleziony.");
        }
    }
}

using Granary.Api.Extensions;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Catalog
{
    public interface IAdminCategoryService
    {
        Task<ServiceResult<PagedResult<CategoryDto>>> GetAllForAdminAsync(
            AdminCategoriesQueryDto query,
            string lang = "pl",
            CancellationToken ct = default);

        Task<ServiceResult<CategoryDto>> CreateAsync(
            UpdateCategoryJsonDto dto,
            UploadedFile? imageFile = null,
            CancellationToken ct = default);

        Task<ServiceResult<CategoryDto>> UpdateAsync(
            Guid id,
            UpdateCategoryJsonDto dto,
            UploadedFile? imageFile = null,
            CancellationToken ct = default);

        Task<ServiceResult<bool>> DeleteAsync(
            Guid id,
            CancellationToken ct = default);
    }

    public class AdminCategoryService : IAdminCategoryService
    {
        private const string FallbackCategoryName = "Inne";

        private readonly GranaryDbContext _context;
        private readonly IFileStorageService _fileStorageService;
        private readonly ILocalizationService _localizationService;

        public AdminCategoryService(
            GranaryDbContext context,
            IFileStorageService fileStorageService,
            ILocalizationService localizationService)
        {
            _context = context;
            _fileStorageService = fileStorageService;
            _localizationService = localizationService;
        }

        public async Task<ServiceResult<PagedResult<CategoryDto>>> GetAllForAdminAsync(
            AdminCategoriesQueryDto query,
            string lang = "pl",
            CancellationToken ct = default)
        {
            const int maxPageSize = 100;
            var page = Math.Max(query.Page, 1);
            var pageSize = Math.Clamp(query.PageSize, 1, maxPageSize);
            var targetLangId = (await _localizationService.ResolveLanguageAsync(lang, ct)).Id;

            var categoriesQuery = _context.Categories.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var pattern = query.Search.Trim().ToContainsPattern();
                categoriesQuery = categoriesQuery.Where(c =>
                    EF.Functions.ILike(c.Name, pattern, "\\") ||
                    c.Translations.Any(t => EF.Functions.ILike(t.Name, pattern, "\\")));
            }

            var totalCount = await categoriesQuery.CountAsync(ct);

            var raw = await categoriesQuery
                .OrderBy(category => category.DisplayOrder)
                .ThenBy(category => category.Name)
                .ThenBy(category => category.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(category => new
                {
                    category.Id,
                    category.Name,
                    LocalizedName = category.Translations
                        .Where(t => t.LanguageId == targetLangId)
                        .Select(t => t.Name)
                        .FirstOrDefault() ?? category.Name,
                    category.ImageUrl,
                    category.DisplayOrder,
                    category.IsPantryStaple,
                    Translations = category.Translations
                        .Select(t => new { Code = t.Language.Code, t.Name })
                        .ToList()
                })
                .ToListAsync(ct);

            var categories = raw.Select(category => new CategoryDto
            {
                Id = category.Id,
                Name = category.Name,
                LocalizedName = category.LocalizedName,
                ImageUrl = category.ImageUrl,
                DisplayOrder = category.DisplayOrder,
                IsPantryStaple = category.IsPantryStaple,
                Translations = category.Translations
                    .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase)
            }).ToList();

            return ServiceResult<PagedResult<CategoryDto>>.Success(new PagedResult<CategoryDto>
            {
                Items = categories,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            });
        }

        public async Task<ServiceResult<CategoryDto>> CreateAsync(
            UpdateCategoryJsonDto dto,
            UploadedFile? imageFile = null,
            CancellationToken ct = default)
        {
            var validationError = ValidateCategoryPayload(dto, out var name);
            if (validationError is not null)
            {
                return ServiceResult<CategoryDto>.Failure(validationError);
            }

            var normalizedName = name.ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
            var exists = await _context.Categories
                .AsNoTracking()
                .AnyAsync(c => c.Name.Trim().ToLower() == normalizedName, ct);
#pragma warning restore CA1304, CA1311, CA1862

            if (exists)
            {
                return ServiceResult<CategoryDto>.Failure(
                    ServiceError.Conflict("Category.AlreadyExists", "Kategoria o tej nazwie już istnieje."));
            }

            var imageResult = await ResolveImageUrlAsync(dto.ImageUrl, existingImageUrl: null, imageFile, ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<CategoryDto>.Failure(imageResult.Error);
            }

            var category = new Category
            {
                Id = Guid.NewGuid(),
                Name = name,
                DisplayOrder = dto.DisplayOrder,
                ImageUrl = imageResult.Data,
                IsPantryStaple = dto.IsPantryStaple
            };

            _context.Categories.Add(category);

            if (dto.Translations is { Count: > 0 })
            {
                await ApplyCategoryTranslationsAsync(category, dto.Translations, removeUnmanaged: false, ct);
            }

            await _context.SaveChangesAsync(ct);

            return await BuildAdminCategoryDtoAsync(category, ct);
        }

        public async Task<ServiceResult<CategoryDto>> UpdateAsync(
            Guid id,
            UpdateCategoryJsonDto dto,
            UploadedFile? imageFile = null,
            CancellationToken ct = default)
        {
            var validationError = ValidateCategoryPayload(dto, out var name);
            if (validationError is not null)
            {
                return ServiceResult<CategoryDto>.Failure(validationError);
            }

            var category = await _context.Categories
                .Include(item => item.Translations)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            if (category == null)
            {
                return ServiceResult<CategoryDto>.NotFound("Category.NotFound", "Nie znaleziono kategorii.");
            }

            var normalizedName = name.ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
            var duplicateExists = await _context.Categories
                .AsNoTracking()
                .AnyAsync(c => c.Id != id && c.Name.Trim().ToLower() == normalizedName, ct);
#pragma warning restore CA1304, CA1311, CA1862

            if (duplicateExists)
            {
                return ServiceResult<CategoryDto>.Failure(
                    ServiceError.Conflict("Category.AlreadyExists", "Kategoria o tej nazwie już istnieje."));
            }

            var imageResult = await ResolveImageUrlAsync(dto.ImageUrl, category.ImageUrl, imageFile, ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<CategoryDto>.Failure(imageResult.Error);
            }

            var imageUrl = imageResult.Data;
            var oldImageToDelete = !string.Equals(category.ImageUrl?.Trim(), imageUrl, StringComparison.OrdinalIgnoreCase)
                && _fileStorageService.IsManagedUrl(category.ImageUrl)
                ? category.ImageUrl
                : null;

            var baseNameChanged = !string.Equals(category.Name, name, StringComparison.Ordinal);
            if (dto.Translations is { Count: > 0 })
            {
                await ApplyCategoryTranslationsAsync(category, dto.Translations, removeUnmanaged: baseNameChanged, ct);
            }
            else if (baseNameChanged && category.Translations.Count > 0)
            {
                _context.CategoryTranslations.RemoveRange(category.Translations);
            }

            category.Name = name;
            category.DisplayOrder = dto.DisplayOrder;
            category.ImageUrl = imageUrl;
            category.IsPantryStaple = dto.IsPantryStaple;

            await _context.SaveChangesAsync(ct);
            if (oldImageToDelete != null)
            {
                await _fileStorageService.DeleteFileAsync(oldImageToDelete, ct);
            }

            return await BuildAdminCategoryDtoAsync(category, ct);
        }

        public async Task<ServiceResult<bool>> DeleteAsync(Guid id, CancellationToken ct = default)
        {
            var category = await _context.Categories
                .Include(c => c.Translations)
                .FirstOrDefaultAsync(c => c.Id == id, ct);

            if (category == null)
            {
                return ServiceResult<bool>.NotFound("Category.NotFound", "Nie znaleziono kategorii.");
            }

            if (string.Equals(category.Name.Trim(), FallbackCategoryName, StringComparison.OrdinalIgnoreCase))
            {
                return ServiceResult<bool>.Failure(
                    ServiceError.Conflict("Category.CannotDeleteDefault", "Nie można usunąć domyślnej kategorii „Inne”."));
            }

            var hasProducts = await _context.Products
                .AsNoTracking()
                .AnyAsync(p => p.CategoryId == id, ct);

            if (hasProducts)
            {
                return ServiceResult<bool>.Failure(
                    ServiceError.Conflict("Category.HasProducts", "Nie można usunąć kategorii, ponieważ są do niej przypisane produkty."));
            }

            var imageUrlToDelete = _fileStorageService.IsManagedUrl(category.ImageUrl)
                ? category.ImageUrl
                : null;

            _context.CategoryTranslations.RemoveRange(category.Translations);
            _context.Categories.Remove(category);
            await _context.SaveChangesAsync(ct);

            if (imageUrlToDelete != null)
            {
                await _fileStorageService.DeleteFileAsync(imageUrlToDelete, ct);
            }

            return ServiceResult<bool>.Success(true);
        }

        private static ServiceError? ValidateCategoryPayload(UpdateCategoryJsonDto dto, out string trimmedName)
        {
            trimmedName = dto.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 100)
            {
                return ServiceError.Validation("Category.InvalidName", "Nazwa kategorii jest wymagana i może mieć maksymalnie 100 znaków.");
            }

            if (dto.DisplayOrder < 0)
            {
                return ServiceError.Validation("Category.InvalidDisplayOrder", "Kolejność wyświetlania nie może być ujemna.");
            }

            return null;
        }

        private async Task<ServiceResult<string?>> ResolveImageUrlAsync(
            string? requestedImageUrl,
            string? existingImageUrl,
            UploadedFile? imageFile,
            CancellationToken ct)
        {
            if (imageFile is not null)
            {
                var (validatedImage, imageError) = await RasterImageValidator.ReadAndValidateAsync(imageFile, ct);
                if (validatedImage is null)
                {
                    return ServiceResult<string?>.Failure(
                        RasterImageValidator.MapValidationError(
                            imageError,
                            empty: ("Category.ImageEmpty", "Przesłany plik obrazu jest pusty."),
                            tooLarge: ("Category.ImageTooLarge", "Obraz kategorii może mieć maksymalnie 5 MB."),
                            invalidType: ("Category.InvalidImageType", "Dozwolone są wyłącznie obrazy JPEG, PNG lub WebP.")));
                }

                await using var imageStream = new MemoryStream(validatedImage.Bytes);
                var uploadedUrl = await _fileStorageService.SaveStreamAsync(
                    imageStream,
                    validatedImage.ContentType,
                    $"category{validatedImage.Extension}",
                    "categories",
                    ct);

                if (string.IsNullOrWhiteSpace(uploadedUrl))
                {
                    return ServiceResult<string?>.Failure(
                        ServiceError.External("Storage.UploadFailed", "Nie udało się zapisać obrazu kategorii."));
                }

                return ServiceResult<string?>.Success(uploadedUrl);
            }

            if (string.IsNullOrWhiteSpace(requestedImageUrl))
            {
                return ServiceResult<string?>.Success(null);
            }

            var trimmedImageUrl = requestedImageUrl.Trim();
            var isPreservedExisting = existingImageUrl is not null
                && string.Equals(trimmedImageUrl, existingImageUrl.Trim(), StringComparison.Ordinal);
            var isManagedOrLocal = _fileStorageService.IsManagedUrl(trimmedImageUrl)
                || FileStorageServiceBase.IsSafeLocalAssetPath(trimmedImageUrl);
            var isSafeHttps = Uri.TryCreate(trimmedImageUrl, UriKind.Absolute, out var imageUri)
                && imageUri.Scheme == Uri.UriSchemeHttps
                && string.IsNullOrEmpty(imageUri.UserInfo);

            if (trimmedImageUrl.Length > 500 || (!isPreservedExisting && !isManagedOrLocal && !isSafeHttps))
            {
                return ServiceResult<string?>.Validation("Category.InvalidImageUrl", "Podaj poprawny adres obrazu zaczynający się od https://.");
            }

            return ServiceResult<string?>.Success(trimmedImageUrl);
        }

        private async Task<ServiceResult<CategoryDto>> BuildAdminCategoryDtoAsync(Category category, CancellationToken ct)
        {
            var savedTranslations = await _context.CategoryTranslations
                .AsNoTracking()
                .Where(t => t.CategoryId == category.Id)
                .Select(t => new { Code = t.Language.Code, t.Name })
                .ToListAsync(ct);

            return ServiceResult<CategoryDto>.Success(new CategoryDto
            {
                Id = category.Id,
                Name = category.Name,
                LocalizedName = category.Name,
                ImageUrl = category.ImageUrl,
                DisplayOrder = category.DisplayOrder,
                IsPantryStaple = category.IsPantryStaple,
                Translations = savedTranslations
                    .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase)
            });
        }

        private async Task ApplyCategoryTranslationsAsync(
            Category category,
            Dictionary<string, string?> submittedTranslations,
            bool removeUnmanaged,
            CancellationToken ct)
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

            var existingByLangId = category.Translations.ToDictionary(t => t.LanguageId);

            if (removeUnmanaged)
            {
                foreach (var (langId, existing) in existingByLangId.ToList())
                {
                    if (!normalizedByLangId.ContainsKey(langId))
                    {
                        _context.CategoryTranslations.Remove(existing);
                        category.Translations.Remove(existing);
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
                        _context.CategoryTranslations.Remove(existing);
                        category.Translations.Remove(existing);
                        existingByLangId.Remove(langId);
                    }
                    continue;
                }

                var truncated = trimmed.Length > 100 ? trimmed[..100] : trimmed;
                if (existingByLangId.TryGetValue(langId, out var toUpdate))
                {
                    toUpdate.Name = truncated;
                }
                else
                {
                    var added = new CategoryTranslation
                    {
                        Id = Guid.NewGuid(),
                        CategoryId = category.Id,
                        LanguageId = langId,
                        Name = truncated
                    };
                    _context.CategoryTranslations.Add(added);
                    category.Translations.Add(added);
                    existingByLangId[langId] = added;
                }
            }
        }
    }
}

using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Catalog
{
    public interface IAdminCategoryService
    {
        Task<ServiceResult<IEnumerable<CategoryDto>>> GetAllForAdminAsync();
        Task<ServiceResult<CategoryDto>> UpdateAsync(
            Guid id,
            UpdateCategoryJsonDto dto,
            UploadedFile? imageFile = null,
            CancellationToken ct = default);
    }

    public class AdminCategoryService : IAdminCategoryService
    {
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

        public async Task<ServiceResult<IEnumerable<CategoryDto>>> GetAllForAdminAsync()
        {
            var raw = await _context.Categories
                .AsNoTracking()
                .OrderBy(category => category.DisplayOrder)
                .ThenBy(category => category.Name)
                .Select(category => new
                {
                    category.Id,
                    category.Name,
                    category.ImageUrl,
                    category.DisplayOrder,
                    category.IsPantryStaple,
                    Translations = category.Translations
                        .Select(t => new { Code = t.Language.Code, t.Name })
                        .ToList()
                })
                .ToListAsync();

            var categories = raw.Select(category => new CategoryDto
            {
                Id = category.Id,
                Name = category.Name,
                ImageUrl = category.ImageUrl,
                DisplayOrder = category.DisplayOrder,
                IsPantryStaple = category.IsPantryStaple,
                Translations = category.Translations
                    .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase)
            }).ToList();

            return ServiceResult<IEnumerable<CategoryDto>>.Success(categories);
        }

        public async Task<ServiceResult<CategoryDto>> UpdateAsync(
            Guid id,
            UpdateCategoryJsonDto dto,
            UploadedFile? imageFile = null,
            CancellationToken ct = default)
        {
            var name = dto.Name?.Trim();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
            {
                return ServiceResult<CategoryDto>.Validation("Category.InvalidName", "Nazwa kategorii jest wymagana i może mieć maksymalnie 100 znaków.");
            }
            if (dto.DisplayOrder < 0)
            {
                return ServiceResult<CategoryDto>.Validation("Category.InvalidDisplayOrder", "Kolejność wyświetlania nie może być ujemna.");
            }

            var category = await _context.Categories
                .Include(item => item.Translations)
                .FirstOrDefaultAsync(item => item.Id == id, ct);
            if (category == null)
            {
                return ServiceResult<CategoryDto>.NotFound("Category.NotFound", "Nie znaleziono kategorii.");
            }

            string? imageUrl;
            if (imageFile is not null)
            {
                var (validatedImage, imageError) = await RasterImageValidator.ReadAndValidateAsync(imageFile, ct);
                if (validatedImage is null)
                {
                    return ServiceResult<CategoryDto>.Failure(
                        RasterImageValidator.MapValidationError(
                            imageError,
                            empty: ("Category.ImageEmpty", "Przesłany plik obrazu jest pusty."),
                            tooLarge: ("Category.ImageTooLarge", "Obraz kategorii może mieć maksymalnie 5 MB."),
                            invalidType: ("Category.InvalidImageType", "Dozwolone są wyłącznie obrazy JPEG, PNG lub WebP.")));
                }

                await using var imageStream = new MemoryStream(validatedImage.Bytes);
                imageUrl = await _fileStorageService.SaveStreamAsync(
                    imageStream,
                    validatedImage.ContentType,
                    $"category{validatedImage.Extension}",
                    "categories",
                    ct);

                if (string.IsNullOrWhiteSpace(imageUrl))
                {
                    return ServiceResult<CategoryDto>.Failure(
                        Errors.ServiceError.External("Storage.UploadFailed", "Nie udało się zapisać obrazu kategorii."));
                }
            }
            else if (string.IsNullOrWhiteSpace(dto.ImageUrl))
            {
                imageUrl = null;
            }
            else
            {
                var trimmedImageUrl = dto.ImageUrl.Trim();
                var isPreservedExisting = string.Equals(trimmedImageUrl, category.ImageUrl?.Trim(), StringComparison.Ordinal);
                var isManagedOrLocal = _fileStorageService.IsManagedUrl(trimmedImageUrl)
                    || FileStorageServiceBase.IsSafeLocalAssetPath(trimmedImageUrl);
                var isSafeHttps = Uri.TryCreate(trimmedImageUrl, UriKind.Absolute, out var imageUri)
                    && imageUri.Scheme == Uri.UriSchemeHttps
                    && string.IsNullOrEmpty(imageUri.UserInfo);

                if (trimmedImageUrl.Length > 500 || (!isPreservedExisting && !isManagedOrLocal && !isSafeHttps))
                {
                    return ServiceResult<CategoryDto>.Validation("Category.InvalidImageUrl", "Podaj poprawny adres obrazu zaczynający się od https://.");
                }

                imageUrl = trimmedImageUrl;
            }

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

            var savedTranslations = await _context.CategoryTranslations
                .AsNoTracking()
                .Where(t => t.CategoryId == category.Id)
                .Select(t => new { Code = t.Language.Code, t.Name })
                .ToListAsync(ct);

            return ServiceResult<CategoryDto>.Success(new CategoryDto
            {
                Id = category.Id,
                Name = category.Name,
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

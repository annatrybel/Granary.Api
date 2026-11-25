using Granary.Api.Models;
using Granary.Api.Models.Dto.Catalog;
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

        public AdminCategoryService(GranaryDbContext context, IFileStorageService fileStorageService)
        {
            _context = context;
            _fileStorageService = fileStorageService;
        }

        public async Task<ServiceResult<IEnumerable<CategoryDto>>> GetAllForAdminAsync()
        {
            var categories = await _context.Categories
                .AsNoTracking()
                .OrderBy(category => category.DisplayOrder)
                .ThenBy(category => category.Name)
                .Select(category => new CategoryDto
                {
                    Id = category.Id,
                    Name = category.Name,
                    ImageUrl = category.ImageUrl,
                    DisplayOrder = category.DisplayOrder,
                    IsPantryStaple = category.IsPantryStaple
                })
                .ToListAsync();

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

            if (!string.Equals(category.Name, name, StringComparison.Ordinal) && category.Translations.Count > 0)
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

            return ServiceResult<CategoryDto>.Success(new CategoryDto
            {
                Id = category.Id,
                Name = category.Name,
                ImageUrl = category.ImageUrl,
                DisplayOrder = category.DisplayOrder,
                IsPantryStaple = category.IsPantryStaple
            });
        }
    }
}

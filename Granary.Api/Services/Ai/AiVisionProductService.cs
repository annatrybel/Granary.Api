using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Models.Enums;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Ai;

public class AiVisionProductService : IAiVisionProductService
{
    private const double MinTrigramSimilarity = 0.55;

    private readonly IGroqClient _groqClient;
    private readonly GranaryDbContext _dbContext;
    private readonly ILocalizationService _localizationService;

    public AiVisionProductService(
        IGroqClient groqClient,
        GranaryDbContext dbContext,
        ILocalizationService localizationService)
    {
        _groqClient = groqClient;
        _dbContext = dbContext;
        _localizationService = localizationService;
    }

    public async Task<ServiceResult<ScannedProductDto>> RecognizeProductFromImageAsync(
        UploadedFile? imageFile,
        string? lang = null,
        CancellationToken ct = default)
    {
        var (validatedImage, imageError) = await RasterImageValidator.ReadAndValidateAsync(imageFile, ct);
        if (validatedImage is null)
        {
            return ServiceResult<ScannedProductDto>.Failure(
                RasterImageValidator.MapValidationError(
                    imageError,
                    empty: ("Vision.ImageRequired", "Brak przesłanego zdjęcia."),
                    tooLarge: ("Vision.ImageTooLarge", "Zdjęcie może mieć maksymalnie 5 MB."),
                    invalidType: ("Vision.InvalidImageType", "Dozwolone są wyłącznie obrazy JPEG, PNG lub WebP.")));
        }

        var resolvedLang = await _localizationService.ResolveLanguageAsync(lang, ct);
        var dataUri = $"data:{validatedImage.ContentType};base64,{Convert.ToBase64String(validatedImage.Bytes)}";

        var groqResult = await _groqClient.CompleteVisionJsonAsync<VisionRecognitionPayload>(
            BuildVisionPrompt(resolvedLang),
            dataUri,
            upstreamErrorMessage: "Błąd komunikacji z modelem wizyjnym AI.",
            ct: ct);

        if (groqResult.IsFailure)
        {
            return ServiceResult<ScannedProductDto>.Failure(groqResult.Error);
        }

        var payload = groqResult.Data;
        var resources = BackendResources.ForLanguage(resolvedLang.Code);
        var fallbackName = resources.FallbackProductName;
        var fallbackCategory = resources.FallbackCategoryName;

        var recognizedName = string.IsNullOrWhiteSpace(payload.Name) ? fallbackName : payload.Name.Trim();
        var recognizedCategory = string.IsNullOrWhiteSpace(payload.CategoryName) ? fallbackCategory : payload.CategoryName.Trim();
        var suggestedLocation = NormalizeStorageLocation(payload.SuggestedLocation);
        var fallbackExpiryDays = payload.EstimatedExpiryDays ?? 7;
        var fallbackUnit = NormalizeCanonicalUnit(payload.DefaultUnit);

        var matchedProduct = await TryMatchGlobalProductAsync(recognizedName, resolvedLang.Id, ct);
        if (matchedProduct is not null)
        {
            return ServiceResult<ScannedProductDto>.Success(new ScannedProductDto
            {
                MatchedProductId = matchedProduct.Id,
                CategoryId = matchedProduct.CategoryId,
                Name = matchedProduct.Name,
                CategoryName = matchedProduct.CategoryName,
                SuggestedLocation = suggestedLocation,
                EstimatedExpiryDays = matchedProduct.DefaultShelfLifeDays ?? fallbackExpiryDays,
                DefaultUnit = string.IsNullOrWhiteSpace(matchedProduct.Unit)
                    ? fallbackUnit
                    : NormalizeCanonicalUnit(matchedProduct.Unit),
                ImageUrl = matchedProduct.ImageUrl
            });
        }

        var matchedCategory = await TryMatchCategoryAsync(recognizedCategory, resolvedLang.Id, ct);

        return ServiceResult<ScannedProductDto>.Success(new ScannedProductDto
        {
            MatchedProductId = null,
            CategoryId = matchedCategory?.Id,
            Name = recognizedName,
            CategoryName = matchedCategory?.Name ?? fallbackCategory,
            SuggestedLocation = suggestedLocation,
            EstimatedExpiryDays = fallbackExpiryDays,
            DefaultUnit = fallbackUnit,
            ImageUrl = dataUri
        });
    }

    private static string BuildVisionPrompt(ResolvedLanguage language) =>
        $$"""
        Analyze this food product image. Identify what it is and suggest storage details.
        Return STRICTLY a JSON object matching this schema, without any markdown:
        {
          "name": "Product name in {{language.Name}} ({{language.Code}})",
          "categoryName": "One of: Dairy & Eggs, Bakery, Fruits & Vegetables, Meat & Cold Cuts, Fish & Seafood, Frozen, Pantry & Dry Goods, Sauces & Condiments, Spices & Herbs, Beverages, Snacks, Other",
          "suggestedLocation": "One of: Fridge, Pantry, Freezer",
          "estimatedExpiryDays": 7,
          "defaultUnit": "One of: pcs, pkg, g, kg, ml, l"
        }
        """;

    internal static string NormalizeStorageLocation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return nameof(StorageLocation.Fridge);
        }

        var normalized = raw.Trim().ToLowerInvariant();
        if (normalized.Contains("freezer", StringComparison.Ordinal) || normalized.Contains("zamraż", StringComparison.Ordinal) || normalized.Contains("zamraz", StringComparison.Ordinal))
        {
            return nameof(StorageLocation.Freezer);
        }

        if (normalized.Contains("pantry", StringComparison.Ordinal) || normalized.Contains("spiż", StringComparison.Ordinal) || normalized.Contains("spiz", StringComparison.Ordinal))
        {
            return nameof(StorageLocation.Pantry);
        }

        return nameof(StorageLocation.Fridge);
    }

    internal static string NormalizeCanonicalUnit(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "pcs";
        }

        var cleaned = raw.Trim().ToLowerInvariant().Replace(".", string.Empty, StringComparison.Ordinal);
        return cleaned switch
        {
            "szt" or "sztuka" or "sztuki" or "sztuk" or "pc" or "pcs" or "piece" or "pieces" => "pcs",
            "op" or "opak" or "opakowanie" or "opakowania" or "pkg" or "pack" or "package" => "pkg",
            "g" or "gr" or "gram" or "gramy" or "grams" => "g",
            "kg" or "kilogram" or "kilograms" => "kg",
            "ml" or "mililitr" or "milliliter" or "milliliters" => "ml",
            "l" or "litr" or "liter" or "liters" => "l",
            _ => "pcs"
        };
    }

    private async Task<MatchedGlobalProduct?> TryMatchGlobalProductAsync(
        string recognizedName,
        Guid targetLangId,
        CancellationToken ct)
    {
        var normalized = recognizedName.ToLowerInvariant();
        var globalProducts = _dbContext.Products
            .AsNoTracking()
            .Where(p => p.CreatedByUserId == null);

#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
        var exactMatch = await ProjectToMatchedGlobalProduct(
                globalProducts.Where(p =>
                    p.Name.Trim().ToLower() == normalized ||
                    p.Translations.Any(t => t.Name.Trim().ToLower() == normalized)),
                targetLangId)
            .FirstOrDefaultAsync(ct);
#pragma warning restore CA1304, CA1311, CA1862

        if (exactMatch is not null)
        {
            return exactMatch;
        }

        var fuzzyCandidates = await globalProducts
            .Where(p =>
                EF.Functions.TrigramsSimilarity(p.Name, recognizedName) >= MinTrigramSimilarity ||
                p.Translations.Any(t => EF.Functions.TrigramsSimilarity(t.Name, recognizedName) >= MinTrigramSimilarity))
            .Select(p => new
            {
                Product = new MatchedGlobalProduct(
                    p.Id,
                    p.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Name,
                    p.CategoryId,
                    p.Category.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Category.Name,
                    p.Unit,
                    p.DefaultShelfLifeDays,
                    p.ImageUrl),
                BaseSimilarity = EF.Functions.TrigramsSimilarity(p.Name, recognizedName),
                TranslationSimilarity = p.Translations
                    .Select(t => (double?)EF.Functions.TrigramsSimilarity(t.Name, recognizedName))
                    .Max() ?? 0.0
            })
            .ToListAsync(ct);

        return fuzzyCandidates
            .OrderByDescending(c => Math.Max(c.BaseSimilarity, c.TranslationSimilarity))
            .Select(c => c.Product)
            .FirstOrDefault();
    }

    private static IQueryable<MatchedGlobalProduct> ProjectToMatchedGlobalProduct(
        IQueryable<Granary.Api.Models.DatabaseModels.Product> query,
        Guid targetLangId)
        => query.Select(p => new MatchedGlobalProduct(
            p.Id,
            p.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Name,
            p.CategoryId,
            p.Category.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? p.Category.Name,
            p.Unit,
            p.DefaultShelfLifeDays,
            p.ImageUrl));

    private async Task<MatchedCategory?> TryMatchCategoryAsync(
        string recognizedCategory,
        Guid targetLangId,
        CancellationToken ct)
    {
        var normalized = recognizedCategory.ToLowerInvariant();

#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
        var exact = await _dbContext.Categories
            .AsNoTracking()
            .Where(c => c.Name.Trim().ToLower() == normalized ||
                        c.Translations.Any(t => t.Name.Trim().ToLower() == normalized))
            .Select(c => new MatchedCategory(
                c.Id,
                c.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? c.Name))
            .FirstOrDefaultAsync(ct);

        if (exact is not null)
        {
            return exact;
        }

        return await _dbContext.Categories
            .AsNoTracking()
            .Where(c =>
                c.Name.ToLower().Contains(normalized) ||
                normalized.Contains(c.Name.ToLower()) ||
                c.Translations.Any(t =>
                    t.Name.ToLower().Contains(normalized) ||
                    normalized.Contains(t.Name.ToLower())))
            .OrderBy(c => c.DisplayOrder)
            .Select(c => new MatchedCategory(
                c.Id,
                c.Translations.Where(t => t.LanguageId == targetLangId).Select(t => t.Name).FirstOrDefault() ?? c.Name))
            .FirstOrDefaultAsync(ct);
#pragma warning restore CA1304, CA1311, CA1862
    }

    private sealed record MatchedGlobalProduct(
        Guid Id,
        string Name,
        Guid CategoryId,
        string CategoryName,
        string Unit,
        int? DefaultShelfLifeDays,
        string? ImageUrl);

    private sealed record MatchedCategory(Guid Id, string Name);

    [method: JsonConstructor]
    private sealed record VisionRecognitionPayload(
        string? Name,
        string? CategoryName,
        string? SuggestedLocation,
        int? EstimatedExpiryDays,
        string? DefaultUnit);
}

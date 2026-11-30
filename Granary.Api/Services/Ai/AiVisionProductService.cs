using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Services.Ai;

public class AiVisionProductService : IAiVisionProductService
{
    private const double MinTrigramSimilarity = 0.55;

    private const string VisionPrompt = @"Analyze this food product image. Identify what it is and suggest storage details.
Return STRICTLY a JSON object matching this schema, without any markdown:
{
  ""name"": ""Product name in Polish (e.g. Pomidory, Mleko 3.2%, Banany, Ser gouda)"",
  ""categoryName"": ""One of: Nabiał, Warzywa, Owoce, Mięso, Pieczywo, Napoje, Mrożonki, Inne"",
  ""suggestedLocation"": ""One of: Lodówka, Spiżarnia, Zamrażarka"",
  ""estimatedExpiryDays"": 7,
  ""defaultUnit"": ""szt.""
}";

    private readonly IGroqClient _groqClient;
    private readonly GranaryDbContext _dbContext;

    public AiVisionProductService(IGroqClient groqClient, GranaryDbContext dbContext)
    {
        _groqClient = groqClient;
        _dbContext = dbContext;
    }

    public async Task<ServiceResult<ScannedProductDto>> RecognizeProductFromImageAsync(UploadedFile? imageFile, CancellationToken ct = default)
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

        var dataUri = $"data:{validatedImage.ContentType};base64,{Convert.ToBase64String(validatedImage.Bytes)}";

        var groqResult = await _groqClient.CompleteVisionJsonAsync<VisionRecognitionPayload>(
            VisionPrompt,
            dataUri,
            upstreamErrorMessage: "Błąd komunikacji z modelem wizyjnym AI.",
            ct: ct);

        if (groqResult.IsFailure)
        {
            return ServiceResult<ScannedProductDto>.Failure(groqResult.Error);
        }

        var payload = groqResult.Data;
        var recognizedName = string.IsNullOrWhiteSpace(payload.Name) ? "Produkt" : payload.Name.Trim();
        var recognizedCategory = string.IsNullOrWhiteSpace(payload.CategoryName) ? "Inne" : payload.CategoryName.Trim();
        var suggestedLocation = string.IsNullOrWhiteSpace(payload.SuggestedLocation) ? "Lodówka" : payload.SuggestedLocation.Trim();
        var fallbackExpiryDays = payload.EstimatedExpiryDays ?? 7;
        var fallbackUnit = string.IsNullOrWhiteSpace(payload.DefaultUnit) ? "szt." : payload.DefaultUnit.Trim();

        var matchedProduct = await TryMatchGlobalProductAsync(recognizedName, ct);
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
                DefaultUnit = string.IsNullOrWhiteSpace(matchedProduct.Unit) ? fallbackUnit : matchedProduct.Unit,
                ImageUrl = matchedProduct.ImageUrl
            });
        }

        var matchedCategory = await TryMatchCategoryAsync(recognizedCategory, ct);

        return ServiceResult<ScannedProductDto>.Success(new ScannedProductDto
        {
            MatchedProductId = null,
            CategoryId = matchedCategory?.Id,
            Name = recognizedName,
            CategoryName = matchedCategory?.Name ?? recognizedCategory,
            SuggestedLocation = suggestedLocation,
            EstimatedExpiryDays = fallbackExpiryDays,
            DefaultUnit = fallbackUnit,
            ImageUrl = dataUri
        });
    }

    private async Task<MatchedGlobalProduct?> TryMatchGlobalProductAsync(string recognizedName, CancellationToken ct)
    {
        var normalized = recognizedName.ToLowerInvariant();
        var globalProducts = _dbContext.Products
            .AsNoTracking()
            .Where(p => p.CreatedByUserId == null);

#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
        var exactMatch = await ProjectToMatchedGlobalProduct(
                globalProducts.Where(p =>
                    p.Name.Trim().ToLower() == normalized ||
                    p.Translations.Any(t => t.Name.Trim().ToLower() == normalized)))
            .FirstOrDefaultAsync(ct);
#pragma warning restore CA1304, CA1311, CA1862

        if (exactMatch is not null)
        {
            return exactMatch;
        }

        return await ProjectToMatchedGlobalProduct(
                globalProducts
                    .Where(p =>
                        EF.Functions.TrigramsSimilarity(p.Name, recognizedName) >= MinTrigramSimilarity ||
                        p.Translations.Any(t => EF.Functions.TrigramsSimilarity(t.Name, recognizedName) >= MinTrigramSimilarity))
                    .OrderByDescending(p => EF.Functions.TrigramsSimilarity(p.Name, recognizedName)))
            .FirstOrDefaultAsync(ct);
    }

    private static IQueryable<MatchedGlobalProduct> ProjectToMatchedGlobalProduct(
        IQueryable<Granary.Api.Models.DatabaseModels.Product> query)
        => query.Select(p => new MatchedGlobalProduct(
            p.Id,
            p.Name,
            p.CategoryId,
            p.Category.Name,
            p.Unit,
            p.DefaultShelfLifeDays,
            p.ImageUrl));

    private async Task<MatchedCategory?> TryMatchCategoryAsync(string recognizedCategory, CancellationToken ct)
    {
        var normalized = recognizedCategory.ToLowerInvariant();

#pragma warning disable CA1304, CA1311, CA1862 // Translated to PostgreSQL LOWER() by EF Core
        var exact = await _dbContext.Categories
            .AsNoTracking()
            .Where(c => c.Name.Trim().ToLower() == normalized ||
                        c.Translations.Any(t => t.Name.Trim().ToLower() == normalized))
            .Select(c => new MatchedCategory(c.Id, c.Name))
            .FirstOrDefaultAsync(ct);

        if (exact is not null)
        {
            return exact;
        }

        return await _dbContext.Categories
            .AsNoTracking()
            .Where(c => c.Name.ToLower().Contains(normalized) || normalized.Contains(c.Name.ToLower()))
            .OrderBy(c => c.DisplayOrder)
            .Select(c => new MatchedCategory(c.Id, c.Name))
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

using System.Text.Json.Serialization;
using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;

namespace Granary.Api.Services.Ai;

public interface IAiVisionProductService
{
    Task<ServiceResult<ScannedProductDto>> RecognizeProductFromImageAsync(UploadedFile? imageFile, CancellationToken ct = default);
}

public class AiVisionProductService : IAiVisionProductService
{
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

    public AiVisionProductService(IGroqClient groqClient)
    {
        _groqClient = groqClient;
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
        return ServiceResult<ScannedProductDto>.Success(new ScannedProductDto
        {
            Name = string.IsNullOrWhiteSpace(payload.Name) ? "Produkt" : payload.Name,
            CategoryName = string.IsNullOrWhiteSpace(payload.CategoryName) ? "Inne" : payload.CategoryName,
            SuggestedLocation = string.IsNullOrWhiteSpace(payload.SuggestedLocation) ? "Lodówka" : payload.SuggestedLocation,
            EstimatedExpiryDays = payload.EstimatedExpiryDays ?? 7,
            DefaultUnit = string.IsNullOrWhiteSpace(payload.DefaultUnit) ? "szt." : payload.DefaultUnit,
            ImageUrl = dataUri
        });
    }

    [method: JsonConstructor]
    private sealed record VisionRecognitionPayload(
        string? Name,
        string? CategoryName,
        string? SuggestedLocation,
        int? EstimatedExpiryDays,
        string? DefaultUnit);
}

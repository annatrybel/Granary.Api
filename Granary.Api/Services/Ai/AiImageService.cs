using Granary.Api.Models.Dto.Recipes;
using System.Text.Json.Serialization;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Ai
{
    public interface IAiImageService
    {
        Task<ServiceResult<GeneratedRecipeImageDto>> GenerateRecipeImageAsync(
            string? recipeTitle,
            CancellationToken ct = default);

        Task<ServiceResult<string>> GenerateProductImageAsync(
            string? productName,
            CancellationToken ct = default);
    }

    public class AiImageService : IAiImageService
    {
        private const string NegativePrompt =
            "nsfw, ugly, dirty, human, face, text, logo, watermark, bad quality, messy";

        private readonly IGroqClient _groqClient;
        private readonly IPollinationsImageClient _pollinationsClient;

        public AiImageService(
            IGroqClient groqClient,
            IPollinationsImageClient pollinationsClient)
        {
            _groqClient = groqClient;
            _pollinationsClient = pollinationsClient;
        }

        public async Task<ServiceResult<GeneratedRecipeImageDto>> GenerateRecipeImageAsync(
            string? recipeTitle,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(recipeTitle))
            {
                return ServiceResult<GeneratedRecipeImageDto>.Validation(
                    "Recipe.TitleRequired",
                    "Tytuł przepisu jest wymagany.");
            }

            const string systemPrompt = @"
Jesteś moderatorem bezpieczeństwa i ekspertem od fotografii kulinarnej dla aplikacji Zero-Waste.
Oceń nazwę dania wpisanego przez użytkownika:
1. Jeśli zawiera wulgaryzmy, przemoc, NSFW lub PRZEDMIOTY NIEJADALNE/ŚMIECI:
   Zwróć: {""isValid"": false, ""prompt"": """"}
2. Jeśli to prawdziwa potrawa, obiad, zupa, deser lub napój:
   Stwórz wykwintny angielski prompt fotografii kulinarnej (Gourmet plated dish food photography).
   Skup się na: apetycznym platingu, ciepłym świetle studyjnym, estetyce magazynu kulinarnego, kadrze potrawy na stole.
   Zwróć: {""isValid"": true, ""prompt"": ""...twój angielski prompt...""}

Zwróć WYŁĄCZNIE czysty JSON.";

            var imageResult = await GenerateImageCoreAsync(recipeTitle, systemPrompt, width: 700, height: 450, ct);
            return imageResult.IsSuccess
                ? ServiceResult<GeneratedRecipeImageDto>.Success(new GeneratedRecipeImageDto(imageResult.Data))
                : ServiceResult<GeneratedRecipeImageDto>.Failure(imageResult.Error);
        }

        public Task<ServiceResult<string>> GenerateProductImageAsync(
            string? productName,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(productName))
            {
                return Task.FromResult(ServiceResult<string>.Validation(
                    "Pantry.ProductNameRequired",
                    "Nazwa produktu jest wymagana."));
            }

            const string systemPrompt = @"
Jesteś moderatorem bezpieczeństwa i ekspertem od fotografii produktowej e-commerce dla spiżarni.
Oceń nazwę artykułu spożywczego/składnika:
1. Jeśli zawiera wulgaryzmy, przemoc, NSFW lub PRZEDMIOTY NIEJADALNE/ŚMIECI:
   Zwróć: {""isValid"": false, ""prompt"": """"}
2. Jeśli to poprawny artykuł spożywczy, owoc, warzywo, nabiał, pieczywo lub składnik:
   Stwórz wyrazisty angielski prompt fotografii produktowej składnika (Commercial grocery studio shot).
   Skup się na: czystym neutralnym tle kuchennym, świeżości, naturalnych kolorach, pojedynczym przedmiocie w kadrze.
   Zwróć: {""isValid"": true, ""prompt"": ""...twój angielski prompt...""}

Zwróć WYŁĄCZNIE czysty JSON.";

            return GenerateImageCoreAsync(productName, systemPrompt, width: 500, height: 500, ct);
        }

        private async Task<ServiceResult<string>> GenerateImageCoreAsync(
            string itemName,
            string systemPrompt,
            int width,
            int height,
            CancellationToken ct)
        {
            var moderationResult = await _groqClient.CompleteChatJsonAsync<ModerationPromptResult>(
                systemPrompt,
                $"Nazwa: {itemName}",
                upstreamErrorMessage: "Błąd komunikacji z modelem AI.",
                ct: ct);

            if (moderationResult.IsFailure)
            {
                return ServiceResult<string>.Failure(moderationResult.Error);
            }

            if (!moderationResult.Data.IsValid)
            {
                return ServiceResult<string>.Failure(ServiceError.Validation(
                    "AiImage.ModerationRejected",
                    "Podana nazwa nie jest artykułem spożywczym lub narusza zasady bezpieczeństwa."));
            }

            var promptText = string.IsNullOrWhiteSpace(moderationResult.Data.Prompt)
                ? itemName
                : moderationResult.Data.Prompt;

            var imageRequest = new PollinationsImageRequest(
                promptText,
                width,
                height,
                Random.Shared.Next(100000, 999999),
                NegativePrompt);

            var imageResult = await _pollinationsClient.FetchImageAsync(imageRequest, ct);
            if (imageResult.IsFailure)
            {
                return ServiceResult<string>.Failure(imageResult.Error);
            }

            var base64 = Convert.ToBase64String(imageResult.Data.Bytes);
            return ServiceResult<string>.Success($"data:{imageResult.Data.ContentType};base64,{base64}");
        }

        [method: JsonConstructor]
        private sealed record ModerationPromptResult(bool IsValid, string? Prompt);
    }
}

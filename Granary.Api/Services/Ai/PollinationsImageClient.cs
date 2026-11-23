using Granary.Api.Models.Settings;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Ai;

public sealed record PollinationsImageRequest(
    string Prompt,
    int Width,
    int Height,
    int Seed,
    string NegativePrompt);

public sealed record GeneratedImagePayload(
    byte[] Bytes,
    string ContentType);

public interface IPollinationsImageClient
{
    Task<ServiceResult<GeneratedImagePayload>> FetchImageAsync(
        PollinationsImageRequest request,
        CancellationToken ct = default);
}

public sealed class PollinationsImageClient : IPollinationsImageClient
{
    private readonly HttpClient _httpClient;
    private readonly AiOptions _aiOptions;
    private readonly ILogger<PollinationsImageClient> _logger;

    public PollinationsImageClient(
        HttpClient httpClient,
        IOptions<AiOptions> aiOptions,
        ILogger<PollinationsImageClient> logger)
    {
        _httpClient = httpClient;
        _aiOptions = aiOptions.Value;
        _logger = logger;
    }

    public async Task<ServiceResult<GeneratedImagePayload>> FetchImageAsync(
        PollinationsImageRequest request,
        CancellationToken ct = default)
    {
        var encodedPrompt = Uri.EscapeDataString(request.Prompt);
        var encodedNegative = Uri.EscapeDataString(request.NegativePrompt);
        var keyParam = !string.IsNullOrWhiteSpace(_aiOptions.PollinationsApiKey)
            ? $"&key={Uri.EscapeDataString(_aiOptions.PollinationsApiKey.Trim())}"
            : string.Empty;

        var relativeUrl =
            $"prompt/{encodedPrompt}?width={request.Width}&height={request.Height}&model=turbo&seed={request.Seed}&nologo=true&safe=true&negative={encodedNegative}{keyParam}";

        try
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Get, relativeUrl);
            using var response = await _httpClient.SendAsync(httpRequest, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Błąd pobierania obrazu z Pollinations ({StatusCode}).", response.StatusCode);
                return ServiceResult<GeneratedImagePayload>.Failure(
                    ServiceError.External("AiImage.ProviderFailed", "Nie udało się wygenerować obrazu u dostawcy zewnętrznego."));
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0)
            {
                _logger.LogWarning("Pollinations zwróciło pustą odpowiedź.");
                return ServiceResult<GeneratedImagePayload>.Failure(
                    ServiceError.External("AiImage.ProviderFailed", "Dostawca obrazów zwrócił pustą odpowiedź."));
            }

            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (string.IsNullOrWhiteSpace(contentType) || !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Pollinations zwróciło nieobrazowy Content-Type: {ContentType}", contentType ?? "<brak>");
                return ServiceResult<GeneratedImagePayload>.Failure(
                    ServiceError.External("AiImage.ProviderFailed", "Dostawca obrazów zwrócił nieprawidłowy typ odpowiedzi."));
            }

            return ServiceResult<GeneratedImagePayload>.Success(new GeneratedImagePayload(bytes, contentType));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Wyjątek podczas komunikacji z Pollinations AI.");
            return ServiceResult<GeneratedImagePayload>.Failure(
                ServiceError.External("AiImage.ProviderFailed", "Nie udało się wygenerować obrazu u dostawcy zewnętrznego."));
        }
    }
}

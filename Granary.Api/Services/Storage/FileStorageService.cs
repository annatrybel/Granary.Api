using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Storage;

public class FileStorageService : FileStorageServiceBase
{
    private readonly HttpClient _httpClient;
    private readonly FileStorageSettings _settings;
    private readonly ILogger<FileStorageService> _logger;

    public FileStorageService(
        HttpClient httpClient,
        IOptions<FileStorageSettings> options,
        ILogger<FileStorageService> logger)
        : base(options.Value.Url, options.Value.Bucket)
    {
        _httpClient = httpClient;
        _settings = options.Value;
        _logger = logger;
    }

    protected override async Task<string?> UploadStreamCoreAsync(
        Stream content,
        string storagePath,
        string contentType,
        string fileName,
        CancellationToken ct)
    {
        try
        {
            return await UploadToStorageAsync(content, storagePath, contentType, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas zapisu pliku {FileName} do Supabase Storage", fileName);
            return null;
        }
    }

    public override async Task DeleteFileAsync(string? storagePathOrUrl, CancellationToken ct = default)
    {
        var storagePath = ExtractStoragePath(storagePathOrUrl);
        if (string.IsNullOrWhiteSpace(storagePath))
        {
            return;
        }

        try
        {
            var deleteEndpoint = $"{ConfiguredBaseUrl}/storage/v1/object/{ConfiguredBucket}";

            using var request = new HttpRequestMessage(HttpMethod.Delete, deleteEndpoint);
            request.Headers.Add("apikey", _settings.Key);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.Key);

            var payload = new { prefixes = new[] { storagePath } };
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(ct);
                _logger.LogWarning("Błąd usuwania pliku {Path} z Supabase: {Status} - {Error}", storagePath, response.StatusCode, err);
            }
            else
            {
                _logger.LogInformation("Pomyślnie usunięto plik {Path} z Supabase Storage", storagePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Wyjątek podczas usuwania pliku {Key} z Supabase Storage", storagePathOrUrl);
        }
    }

    private async Task<string?> UploadToStorageAsync(
        Stream stream,
        string storagePath,
        string contentType,
        CancellationToken ct)
    {
        var uploadUrl = $"{ConfiguredBaseUrl}/storage/v1/object/{ConfiguredBucket}/{storagePath}";

        using var request = new HttpRequestMessage(HttpMethod.Post, uploadUrl);
        request.Headers.Add("apikey", _settings.Key);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.Key);
        request.Headers.Add("x-upsert", "true");

        using var content = new StreamContent(stream);
        content.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType, out var parsed)
            ? parsed
            : new MediaTypeHeaderValue("image/jpeg");
        request.Content = content;

        using var response = await _httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(ct);
            _logger.LogError("Błąd uploadu do Supabase ({StatusCode}): {Body}", response.StatusCode, errorBody);
            return null;
        }

        return BuildPublicUrl(storagePath);
    }
}

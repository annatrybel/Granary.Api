using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Ai;

public interface IGroqClient
{
    bool IsConfigured { get; }

    Task<ServiceResult<T>> CompleteChatJsonAsync<T>(
        string systemPrompt,
        string userPrompt,
        string? model = null,
        int? maxTokens = null,
        string? upstreamErrorMessage = null,
        CancellationToken ct = default) where T : class;

    Task<ServiceResult<T>> CompleteVisionJsonAsync<T>(
        string prompt,
        string imageDataUri,
        string? model = null,
        string? upstreamErrorMessage = null,
        CancellationToken ct = default) where T : class;
}

public sealed class GroqClient : IGroqClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly AiOptions _aiOptions;
    private readonly ILogger<GroqClient> _logger;

    public GroqClient(
        HttpClient httpClient,
        IOptions<AiOptions> aiOptions,
        ILogger<GroqClient> logger)
    {
        _httpClient = httpClient;
        _aiOptions = aiOptions.Value;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_aiOptions.GroqApiKey);

    public Task<ServiceResult<T>> CompleteChatJsonAsync<T>(
        string systemPrompt,
        string userPrompt,
        string? model = null,
        int? maxTokens = null,
        string? upstreamErrorMessage = null,
        CancellationToken ct = default) where T : class
    {
        var effectiveModel = string.IsNullOrWhiteSpace(model) ? _aiOptions.GroqModel : model.Trim();
        var requestBody = new
        {
            model = effectiveModel,
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            },
            temperature = 0.1,
            max_tokens = maxTokens,
            response_format = new { type = "json_object" }
        };

        return SendJsonCompletionAsync<T>(
            requestBody,
            upstreamErrorMessage ?? "Błąd komunikacji z modelem AI.",
            ct);
    }

    public Task<ServiceResult<T>> CompleteVisionJsonAsync<T>(
        string prompt,
        string imageDataUri,
        string? model = null,
        string? upstreamErrorMessage = null,
        CancellationToken ct = default) where T : class
    {
        var effectiveModel = string.IsNullOrWhiteSpace(model) ? _aiOptions.GroqVisionModel : model.Trim();
        var requestBody = new
        {
            model = effectiveModel,
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new
                        {
                            type = "image_url",
                            image_url = new { url = imageDataUri }
                        }
                    }
                }
            },
            temperature = 0.1,
            response_format = new { type = "json_object" }
        };

        return SendJsonCompletionAsync<T>(
            requestBody,
            upstreamErrorMessage ?? "Błąd komunikacji z modelem wizyjnym AI.",
            ct);
    }

    private async Task<ServiceResult<T>> SendJsonCompletionAsync<T>(
        object requestBody,
        string upstreamErrorMessage,
        CancellationToken ct) where T : class
    {
        if (!IsConfigured)
        {
            return ServiceResult<T>.Failure(ServiceError.External("Ai.NotConfigured", "Brak skonfigurowanego klucza Groq."));
        }

        var apiKey = _aiOptions.GroqApiKey;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            request.Content = new StringContent(JsonSerializer.Serialize(requestBody, JsonOptions), Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Błąd API Groq ({StatusCode}): {Response}", response.StatusCode, responseBody);
                return ServiceResult<T>.Failure(ServiceError.External("Ai.UpstreamError", upstreamErrorMessage));
            }

            return ParseChatCompletionContent<T>(responseBody);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Błąd podczas komunikacji z Groq API.");
            return ServiceResult<T>.Failure(ServiceError.External("Ai.UpstreamError", upstreamErrorMessage));
        }
    }

    private ServiceResult<T> ParseChatCompletionContent<T>(string responseBody) where T : class
    {
        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            if (string.IsNullOrWhiteSpace(content))
            {
                return ServiceResult<T>.Failure(ServiceError.External("Ai.EmptyResponse", "Pusta odpowiedź z modelu AI."));
            }

            return DeserializeJsonContent<T>(content);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException)
        {
            _logger.LogError(ex, "Nieprawidłowa struktura odpowiedzi z Groq API.");
            return ServiceResult<T>.Failure(ServiceError.External("Ai.InvalidResponse", "Nieprawidłowy format odpowiedzi JSON z modelu AI."));
        }
    }

    internal static ServiceResult<T> DeserializeJsonContent<T>(string rawContent) where T : class
    {
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return ServiceResult<T>.Failure(ServiceError.External("Ai.EmptyResponse", "Pusta odpowiedź z modelu AI."));
        }

        var json = ExtractJsonObject(rawContent);
        try
        {
            var parsed = JsonSerializer.Deserialize<T>(json, JsonOptions);
            return parsed is null
                ? ServiceResult<T>.Failure(ServiceError.External("Ai.InvalidResponse", "Nieprawidłowy format odpowiedzi JSON z modelu AI."))
                : ServiceResult<T>.Success(parsed);
        }
        catch (JsonException)
        {
            return ServiceResult<T>.Failure(ServiceError.External("Ai.InvalidResponse", "Nieprawidłowy format odpowiedzi JSON z modelu AI."));
        }
    }

    private static string ExtractJsonObject(string content)
    {
        var trimmed = content.Trim();
        var jsonStart = trimmed.IndexOf('{');
        var jsonEnd = trimmed.LastIndexOf('}');
        if (jsonStart >= 0 && jsonEnd > jsonStart)
        {
            return trimmed.Substring(jsonStart, jsonEnd - jsonStart + 1);
        }

        return trimmed;
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Ai;

public sealed class GroqClient : IGroqClient
{
    private const int MaxRetryAttempts = 3;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(15);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly AiOptions _aiOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GroqClient> _logger;

    public GroqClient(
        HttpClient httpClient,
        IOptions<AiOptions> aiOptions,
        TimeProvider timeProvider,
        ILogger<GroqClient> logger)
    {
        _httpClient = httpClient;
        _aiOptions = aiOptions.Value;
        _timeProvider = timeProvider;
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

        var apiKey = _aiOptions.GroqApiKey.Trim();
        var serializedBody = JsonSerializer.Serialize(requestBody, JsonOptions);

        for (var attempt = 0; attempt <= MaxRetryAttempts; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                request.Content = new StringContent(serializedBody, Encoding.UTF8, "application/json");

                using var response = await _httpClient.SendAsync(request, ct);
                var responseBody = await response.Content.ReadAsStringAsync(ct);

                if (response.IsSuccessStatusCode)
                {
                    return ParseChatCompletionContent<T>(responseBody);
                }

                if (IsTransientStatusCode(response.StatusCode) && attempt < MaxRetryAttempts)
                {
                    var delay = ComputeRetryDelay(response, attempt);
                    _logger.LogWarning(
                        "Przejściowy błąd API Groq ({StatusCode}) przy próbie {Attempt}/{MaxAttempts}. Ponawiam za {DelayMs} ms.",
                        (int)response.StatusCode,
                        attempt + 1,
                        MaxRetryAttempts + 1,
                        (int)delay.TotalMilliseconds);
                    await Task.Delay(delay, _timeProvider, ct);
                    continue;
                }

                _logger.LogError("Błąd API Groq ({StatusCode}): {Response}", response.StatusCode, responseBody);
                return ServiceResult<T>.Failure(ServiceError.External("Ai.UpstreamError", upstreamErrorMessage));
            }
            catch (Exception ex) when (IsTransientException(ex, ct) && attempt < MaxRetryAttempts)
            {
                var delay = ComputeExponentialBackoff(attempt);
                _logger.LogWarning(
                    ex,
                    "Przejściowy wyjątek sieciowy Groq przy próbie {Attempt}/{MaxAttempts}. Ponawiam za {DelayMs} ms.",
                    attempt + 1,
                    MaxRetryAttempts + 1,
                    (int)delay.TotalMilliseconds);
                await Task.Delay(delay, _timeProvider, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogError(ex, "Błąd podczas komunikacji z Groq API.");
                return ServiceResult<T>.Failure(ServiceError.External("Ai.UpstreamError", upstreamErrorMessage));
            }
        }

        return ServiceResult<T>.Failure(ServiceError.External("Ai.UpstreamError", upstreamErrorMessage));
    }

    private static bool IsTransientStatusCode(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.TooManyRequests
        || statusCode == HttpStatusCode.RequestTimeout
        || (int)statusCode >= 500;

    private static bool IsTransientException(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException
        || (ex is TaskCanceledException && !ct.IsCancellationRequested);

    private TimeSpan ComputeRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta <= MaxRetryDelay ? delta : MaxRetryDelay;
        }

        if (retryAfter?.Date is { } retryDate)
        {
            var remaining = retryDate - _timeProvider.GetUtcNow();
            if (remaining > TimeSpan.Zero)
            {
                return remaining <= MaxRetryDelay ? remaining : MaxRetryDelay;
            }
        }

        return ComputeExponentialBackoff(attempt);
    }

    private static TimeSpan ComputeExponentialBackoff(int attempt)
    {
        var baseSeconds = Math.Pow(2, attempt); // 1s, 2s, 4s
        var jitterMs = Random.Shared.Next(100, 400);
        var delay = TimeSpan.FromSeconds(baseSeconds) + TimeSpan.FromMilliseconds(jitterMs);
        return delay <= MaxRetryDelay ? delay : MaxRetryDelay;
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

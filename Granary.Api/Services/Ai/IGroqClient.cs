using Granary.Api.Services.Results;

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
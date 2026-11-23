using Granary.Api.Models.Settings;
using Granary.Api.Services.Ai;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.Extensions.Options;

namespace Granary.Api.IntegrationTests.Fakes;

public sealed record RecordedGroqChatRequest(
    string SystemPrompt,
    string UserPrompt,
    string? Model,
    int? MaxTokens);

public sealed record RecordedGroqVisionRequest(
    string Prompt,
    string ImageDataUri,
    string? Model);

public sealed class FakeGroqClient(IOptions<AiOptions> aiOptions) : IGroqClient
{
    private readonly Lock _sync = new();
    private readonly Queue<string> _queuedChatJson = new();
    private readonly Queue<string> _queuedVisionJson = new();
    private readonly List<RecordedGroqChatRequest> _recordedChatRequests = [];
    private readonly List<RecordedGroqVisionRequest> _recordedVisionRequests = [];
    private Func<RecordedGroqChatRequest, ServiceResult<string>>? _chatResponder;
    private Func<RecordedGroqVisionRequest, ServiceResult<string>>? _visionResponder;
    private ServiceError? _nextChatError;
    private ServiceError? _nextVisionError;

    public Func<RecordedGroqChatRequest, ServiceResult<string>>? ChatResponder
    {
        get { lock (_sync) { return _chatResponder; } }
        set { lock (_sync) { _chatResponder = value; } }
    }

    public Func<RecordedGroqVisionRequest, ServiceResult<string>>? VisionResponder
    {
        get { lock (_sync) { return _visionResponder; } }
        set { lock (_sync) { _visionResponder = value; } }
    }

    public ServiceError? NextChatError
    {
        get { lock (_sync) { return _nextChatError; } }
        set { lock (_sync) { _nextChatError = value; } }
    }

    public ServiceError? NextVisionError
    {
        get { lock (_sync) { return _nextVisionError; } }
        set { lock (_sync) { _nextVisionError = value; } }
    }

    public IReadOnlyCollection<RecordedGroqChatRequest> RecordedChatRequests
    {
        get { lock (_sync) { return _recordedChatRequests.ToArray(); } }
    }

    public IReadOnlyCollection<RecordedGroqVisionRequest> RecordedVisionRequests
    {
        get { lock (_sync) { return _recordedVisionRequests.ToArray(); } }
    }

    public bool IsConfigured
    {
        get
        {
            lock (_sync)
            {
                return !string.IsNullOrWhiteSpace(aiOptions.Value.GroqApiKey)
                    || _queuedChatJson.Count > 0
                    || _queuedVisionJson.Count > 0
                    || _chatResponder is not null
                    || _visionResponder is not null
                    || _nextChatError is not null
                    || _nextVisionError is not null;
            }
        }
    }

    public void EnqueueChatJson(string rawJson)
    {
        lock (_sync) { _queuedChatJson.Enqueue(rawJson); }
    }

    public void EnqueueVisionJson(string rawJson)
    {
        lock (_sync) { _queuedVisionJson.Enqueue(rawJson); }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _queuedChatJson.Clear();
            _queuedVisionJson.Clear();
            _recordedChatRequests.Clear();
            _recordedVisionRequests.Clear();
            _chatResponder = null;
            _visionResponder = null;
            _nextChatError = null;
            _nextVisionError = null;
        }
    }

    public Task<ServiceResult<T>> CompleteChatJsonAsync<T>(
        string systemPrompt,
        string userPrompt,
        string? model = null,
        int? maxTokens = null,
        string? upstreamErrorMessage = null,
        CancellationToken ct = default) where T : class
    {
        var request = new RecordedGroqChatRequest(systemPrompt, userPrompt, model, maxTokens);
        return ExecuteFakeCompletionAsync<RecordedGroqChatRequest, T>(
            request,
            _recordedChatRequests,
            _queuedChatJson,
            () =>
            {
                var err = _nextChatError;
                _nextChatError = null;
                return err;
            },
            () => _chatResponder,
            "chat");
    }

    public Task<ServiceResult<T>> CompleteVisionJsonAsync<T>(
        string prompt,
        string imageDataUri,
        string? model = null,
        string? upstreamErrorMessage = null,
        CancellationToken ct = default) where T : class
    {
        var request = new RecordedGroqVisionRequest(prompt, imageDataUri, model);
        return ExecuteFakeCompletionAsync<RecordedGroqVisionRequest, T>(
            request,
            _recordedVisionRequests,
            _queuedVisionJson,
            () =>
            {
                var err = _nextVisionError;
                _nextVisionError = null;
                return err;
            },
            () => _visionResponder,
            "vision");
    }

    private Task<ServiceResult<TResponse>> ExecuteFakeCompletionAsync<TRequest, TResponse>(
        TRequest request,
        List<TRequest> recordedRequests,
        Queue<string> queuedJson,
        Func<ServiceError?> consumeNextError,
        Func<Func<TRequest, ServiceResult<string>>?> getResponder,
        string channelName)
        where TResponse : class
    {
        ServiceError? nextError;
        Func<TRequest, ServiceResult<string>>? responder;
        string? queued;
        bool hasQueued;

        lock (_sync)
        {
            var hasApiKey = !string.IsNullOrWhiteSpace(aiOptions.Value.GroqApiKey);
            nextError = consumeNextError();
            responder = getResponder();
            hasQueued = queuedJson.TryDequeue(out queued);

            if (!hasApiKey && nextError is null && responder is null && !hasQueued)
            {
                return Task.FromResult(ServiceResult<TResponse>.Failure(
                    ServiceError.External("Ai.NotConfigured", "Brak skonfigurowanego klucza Groq.")));
            }

            recordedRequests.Add(request);
        }

        if (nextError is not null)
        {
            return Task.FromResult(ServiceResult<TResponse>.Failure(nextError));
        }

        if (responder is not null)
        {
            var custom = responder(request);
            return Task.FromResult(custom.IsFailure
                ? ServiceResult<TResponse>.Failure(custom.Error)
                : GroqClient.DeserializeJsonContent<TResponse>(custom.Data));
        }

        if (hasQueued && queued is not null)
        {
            return Task.FromResult(GroqClient.DeserializeJsonContent<TResponse>(queued));
        }

        throw new InvalidOperationException($"FakeGroqClient has no queued {channelName} response or responder configured.");
    }
}

using System.Threading.Channels;
using Granary.Api.Models.Dto.Translations;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Ai;

public interface IAiTranslationSyncCoordinator
{
    Task<ServiceResult<AiTranslationSyncStatusDto>> EnqueueSyncAsync(CancellationToken ct = default);

    AiTranslationSyncStatusDto GetStatus();
}

public sealed class AiTranslationSyncCoordinator : IAiTranslationSyncCoordinator, IDisposable
{
    private readonly Channel<Guid> _channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.Wait
    });

    private readonly SemaphoreSlim _executionLock = new(1, 1);
    private readonly Lock _statusLock = new();
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AiTranslationSyncCoordinator> _logger;

    private AiTranslationSyncStatusDto _status = new(
        JobId: null,
        State: AiTranslationSyncState.Idle,
        CurrentStage: null,
        ProductsCount: 0,
        CategoriesCount: 0,
        DietsCount: 0,
        RecipesCount: 0,
        TotalCount: 0,
        Message: null,
        Errors: [],
        StartedAtUtc: null,
        CompletedAtUtc: null);

    public AiTranslationSyncCoordinator(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<AiTranslationSyncCoordinator> logger)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public AiTranslationSyncStatusDto GetStatus()
    {
        lock (_statusLock)
        {
            return _status;
        }
    }

    public async Task<ServiceResult<AiTranslationSyncStatusDto>> EnqueueSyncAsync(CancellationToken ct = default)
    {
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var groqClient = scope.ServiceProvider.GetRequiredService<IGroqClient>();
            if (!groqClient.IsConfigured)
            {
                return ServiceResult<AiTranslationSyncStatusDto>.Failure(
                    ServiceError.External("Ai.NotConfigured", "Brak skonfigurowanego klucza API Groq."));
            }
        }

        Guid jobId;
        AiTranslationSyncStatusDto snapshot;

        lock (_statusLock)
        {
            if (_status.State is AiTranslationSyncState.Queued or AiTranslationSyncState.Running)
            {
                return ServiceResult<AiTranslationSyncStatusDto>.Success(_status);
            }

            jobId = Guid.NewGuid();
            if (!_channel.Writer.TryWrite(jobId))
            {
                return ServiceResult<AiTranslationSyncStatusDto>.Failure(
                    ServiceError.Unexpected(
                        "Server.InternalError",
                        "Nie udało się dodać zadania synchronizacji tłumaczeń do kolejki."));
            }

            _status = new AiTranslationSyncStatusDto(
                JobId: jobId,
                State: AiTranslationSyncState.Queued,
                CurrentStage: "queued",
                ProductsCount: 0,
                CategoriesCount: 0,
                DietsCount: 0,
                RecipesCount: 0,
                TotalCount: 0,
                Message: null,
                Errors: [],
                StartedAtUtc: _timeProvider.GetUtcNow().UtcDateTime,
                CompletedAtUtc: null);
            snapshot = _status;
        }

        return ServiceResult<AiTranslationSyncStatusDto>.Success(snapshot);
    }

    internal ChannelReader<Guid> Reader => _channel.Reader;

    internal async Task ExecuteJobAsync(Guid jobId, CancellationToken stoppingToken)
    {
        await _executionLock.WaitAsync(stoppingToken);
        try
        {
            UpdateStatus(current => current with
            {
                JobId = jobId,
                State = AiTranslationSyncState.Running,
                CurrentStage = "products",
                StartedAtUtc = current.StartedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime,
                CompletedAtUtc = null
            });

            await using var scope = _scopeFactory.CreateAsyncScope();
            var translationService = scope.ServiceProvider.GetRequiredService<IAiTranslationService>();

            var result = await translationService.SyncMissingTranslationsWithAiAsync(
                onProgress: progress => UpdateStatus(current => current with
                {
                    State = AiTranslationSyncState.Running,
                    CurrentStage = progress.Stage,
                    ProductsCount = progress.ProductsCount,
                    CategoriesCount = progress.CategoriesCount,
                    DietsCount = progress.DietsCount,
                    RecipesCount = progress.RecipesCount,
                    TotalCount = progress.ProductsCount + progress.CategoriesCount + progress.DietsCount + progress.RecipesCount,
                    Errors = progress.Errors
                }),
                ct: stoppingToken);

            var completedAt = _timeProvider.GetUtcNow().UtcDateTime;

            if (result.IsFailure)
            {
                UpdateStatus(current => current with
                {
                    State = AiTranslationSyncState.Failed,
                    CurrentStage = null,
                    Message = result.Error.Description,
                    Errors = [result.Error.Description],
                    CompletedAtUtc = completedAt
                });
                return;
            }

            var data = result.Data;
            var errors = data.Errors ?? [];
            UpdateStatus(current => current with
            {
                State = errors.Count > 0 ? AiTranslationSyncState.CompletedWithErrors : AiTranslationSyncState.Completed,
                CurrentStage = null,
                ProductsCount = data.ProductsCount,
                CategoriesCount = data.CategoriesCount,
                DietsCount = data.DietsCount,
                RecipesCount = data.RecipesCount,
                TotalCount = data.Count,
                Message = data.Message,
                Errors = errors,
                CompletedAtUtc = completedAt
            });
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            UpdateStatus(current => current with
            {
                State = AiTranslationSyncState.Failed,
                CurrentStage = null,
                Message = "Synchronizacja została przerwana podczas zamykania serwera.",
                CompletedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Nieoczekiwany błąd podczas asynchronicznej synchronizacji tłumaczeń AI (JobId: {JobId}).", jobId);
            const string safeErrorMessage = "Wystąpił nieoczekiwany błąd podczas synchronizacji tłumaczeń.";
            UpdateStatus(current => current with
            {
                State = AiTranslationSyncState.Failed,
                CurrentStage = null,
                Message = safeErrorMessage,
                Errors = [safeErrorMessage],
                CompletedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
            });
        }
        finally
        {
            _executionLock.Release();
        }
    }

    private void UpdateStatus(Func<AiTranslationSyncStatusDto, AiTranslationSyncStatusDto> updater)
    {
        lock (_statusLock)
        {
            _status = updater(_status);
        }
    }

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        _executionLock.Dispose();
    }
}

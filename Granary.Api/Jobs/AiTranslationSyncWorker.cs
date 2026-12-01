using Granary.Api.Services.Ai;

namespace Granary.Api.Jobs;

public sealed class AiTranslationSyncWorker : BackgroundService
{
    private readonly AiTranslationSyncCoordinator _coordinator;
    private readonly ILogger<AiTranslationSyncWorker> _logger;

    public AiTranslationSyncWorker(
        AiTranslationSyncCoordinator coordinator,
        ILogger<AiTranslationSyncWorker> logger)
    {
        _coordinator = coordinator;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var jobId in _coordinator.Reader.ReadAllAsync(stoppingToken))
            {
                await _coordinator.ExecuteJobAsync(jobId, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd krytyczny w pętli AiTranslationSyncWorker.");
        }
    }
}

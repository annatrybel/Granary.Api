using Granary.Api.Services.Auth;
using Granary.Api.Services.Notifications;

namespace Granary.Api.Jobs;

public class ExpiryNotificationWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExpiryNotificationWorker> _logger;

    public ExpiryNotificationWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ILogger<ExpiryNotificationWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue("BackgroundJobs:Enabled", true))
        {
            return;
        }

        // Catch-up pass on startup so missed 08:00 UTC ticks (e.g. sleeping container or restart) are processed immediately
        await RunSinglePassAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var utcNow = _timeProvider.GetUtcNow();
            var nextRunUtc = new DateTimeOffset(utcNow.UtcDateTime.Date.AddHours(8), TimeSpan.Zero);
            if (utcNow >= nextRunUtc)
            {
                nextRunUtc = nextRunUtc.AddDays(1);
            }

            await Task.Delay(nextRunUtc - utcNow, _timeProvider, stoppingToken);
            await RunSinglePassAsync(stoppingToken);
        }
    }

    private async Task RunSinglePassAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            await notificationService.ProcessDueExpiryAlertsAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas sprawdzania ważności produktów.");
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var cleanupService = scope.ServiceProvider.GetRequiredService<IAccountCleanupService>();
            await cleanupService.CleanupAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Błąd podczas okresowego czyszczenia nieaktywowanych kont i starych tokenów.");
        }
    }
}

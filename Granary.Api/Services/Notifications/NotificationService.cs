using System.Text.Json;
using System.Text.Json.Serialization;
using Granary.Api.Models;
using Granary.Api.Models.DatabaseModels;
using Granary.Api.Models.Dto.Profile;
using Granary.Api.Models.Enums;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Pantry;
using Granary.Api.Services.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Notifications;

public sealed class NotificationService : INotificationService
{
    private readonly GranaryDbContext _dbContext;
    private readonly IWebPushTransport _webPushTransport;
    private readonly ILocalizationService _localizationService;
    private readonly IPantryItemService _pantryService;
    private readonly VapidOptions _vapidOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        GranaryDbContext dbContext,
        IWebPushTransport webPushTransport,
        ILocalizationService localizationService,
        IPantryItemService pantryService,
        IOptions<VapidOptions> vapidOptions,
        TimeProvider timeProvider,
        ILogger<NotificationService> logger)
    {
        _dbContext = dbContext;
        _webPushTransport = webPushTransport;
        _localizationService = localizationService;
        _pantryService = pantryService;
        _vapidOptions = vapidOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ServiceResult<List<NotificationDto>>> GetUserNotificationsAsync(
         Guid userId,
         bool onlyUnread,
         string? lang = null,
         CancellationToken ct = default)
    {
        var requestedLang = lang;
        if (string.IsNullOrWhiteSpace(requestedLang))
        {
            requestedLang = await _dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.Language)
                .FirstOrDefaultAsync(ct);
        }

        var targetLangId = (await _localizationService.ResolveLanguageAsync(requestedLang, ct)).Id;
        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var query = _dbContext.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId);

        if (onlyUnread)
        {
            query = query.Where(n => !n.IsRead);
        }

        var list = await query
            .OrderByDescending(n => n.CreatedAtUtc)
            .Select(n => new NotificationDto
            {
                Id = n.Id,
                PantryItemId = n.PantryItemId,
                ProductName = n.PantryItem != null
                    ? n.PantryItem.Product.Translations
                        .Where(t => t.LanguageId == targetLangId)
                        .Select(t => t.Name)
                        .FirstOrDefault() ?? n.PantryItem.Product.Name
                    : n.ProductName,
                DaysRemaining = n.PantryItem != null && n.PantryItem.Status == PantryItemStatus.Active
                    ? n.PantryItem.ExpirationDate.DayNumber - today.DayNumber
                    : n.DaysRemaining,
                IsRead = n.IsRead,
                CreatedAtUtc = n.CreatedAtUtc
            })
            .ToListAsync(ct);

        return ServiceResult<List<NotificationDto>>.Success(list);
    }

    public async Task<ServiceResult<bool>> MarkNotificationAsReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken ct = default)
    {
        var notification = await _dbContext.Notifications
            .FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId, ct);

        if (notification == null)
        {
            return ServiceResult<bool>.NotFound("Notification.NotFound", "Nie znaleziono powiadomienia.");
        }

        notification.IsRead = true;
        await _dbContext.SaveChangesAsync(ct);

        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<bool>> SavePushSubscriptionAsync(
        Guid userId,
        PushSubscriptionDto dto,
        CancellationToken ct = default)
    {
        if (dto is null ||
            string.IsNullOrWhiteSpace(dto.Endpoint) ||
            string.IsNullOrWhiteSpace(dto.P256dh) ||
            string.IsNullOrWhiteSpace(dto.Auth))
        {
            return ServiceResult<bool>.Validation(
                "WebPush.InvalidSubscription",
                "Subskrypcja WebPush wymaga poprawnych wartości Endpoint, P256dh oraz Auth.");
        }

        var endpoint = dto.Endpoint.Trim();
        if (!IsAllowedPushEndpoint(endpoint, _vapidOptions.AllowedEndpointHosts))
        {
            return ServiceResult<bool>.Validation(
                "WebPush.InvalidSubscription",
                "Podany adres endpoint subskrypcji WebPush nie jest dozwolony.");
        }

        var p256dh = dto.P256dh.Trim();
        var auth = dto.Auth.Trim();

        var existing = await _dbContext.DevicePushSubscriptions
            .FirstOrDefaultAsync(s => s.UserId == userId && s.Endpoint == endpoint, ct);

        if (existing is null)
        {
            _dbContext.DevicePushSubscriptions.Add(new DevicePushSubscription
            {
                UserId = userId,
                Endpoint = endpoint,
                P256dh = p256dh,
                Auth = auth
            });
        }
        else
        {
            existing.P256dh = p256dh;
            existing.Auth = auth;
        }

        await _dbContext.SaveChangesAsync(ct);
        return ServiceResult<bool>.Success(true);
    }

    private static bool IsAllowedPushEndpoint(string endpoint, IEnumerable<string>? configuredAllowedHosts)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }

        var host = uri.Host.TrimEnd('.');
        if (string.IsNullOrWhiteSpace(host)
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(host, "fcm.googleapis.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".fcm.googleapis.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "updates.push.services.mozilla.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".push.services.mozilla.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".notify.windows.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".push.apple.com", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (configuredAllowedHosts is null)
        {
            return false;
        }

        foreach (var rawPattern in configuredAllowedHosts)
        {
            var pattern = rawPattern?.Trim().TrimEnd('.');
            if (string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }

            if (pattern.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = pattern[1..];
                if (host.Length > suffix.Length && host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (string.Equals(host, pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public Task<ServiceResult<PushPublicKeyDto>> GetPushPublicKeyAsync()
    {
        var key = _vapidOptions.PublicKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            return Task.FromResult(ServiceResult<PushPublicKeyDto>.NotFound(
                "WebPush.NotConfigured",
                "Klucz VAPID nie został skonfigurowany na serwerze."));
        }

        return Task.FromResult(ServiceResult<PushPublicKeyDto>.Success(new PushPublicKeyDto(key)));
    }

    public async Task<ServiceResult<bool>> UpdateExpiryNotificationsAsync(
        Guid userId,
        bool enabled,
        CancellationToken ct = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null)
        {
            return ServiceResult<bool>.NotFound("User.NotFound", "Nie znaleziono profilu użytkownika.");
        }

        user.ExpiryNotifications = enabled;
        await _dbContext.SaveChangesAsync(ct);

        return ServiceResult<bool>.Success(true);
    }

    public async Task<ExpiryAlertRunSummary> ProcessDueExpiryAlertsAsync(CancellationToken ct = default)
    {
        var (notificationsCreated, pushMessagesDelivered, expiredSubscriptionsRemoved) =
            await SyncDueAlertsCoreAsync(filterUserId: null, ct);

        var historyItemsPurged = await _pantryService.PurgeExpiredHistoryAsync(ct);

        return new ExpiryAlertRunSummary(
            notificationsCreated,
            pushMessagesDelivered,
            expiredSubscriptionsRemoved,
            historyItemsPurged);
    }

    private async Task<(int NotificationsCreated, int PushMessagesDelivered, int ExpiredSubscriptionsRemoved)> SyncDueAlertsCoreAsync(
        Guid? filterUserId,
        CancellationToken ct)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);
        var thresholdDate = today.AddDays(3);

        var candidatesQuery = _dbContext.PantryItems
            .AsNoTracking()
            .Where(p => p.Status == PantryItemStatus.Active &&
                        p.ExpirationDate >= today &&
                        p.ExpirationDate <= thresholdDate);

        if (filterUserId.HasValue)
        {
            candidatesQuery = candidatesQuery.Where(p => p.UserId == filterUserId.Value);
        }

        var candidates = await candidatesQuery
            .Select(p => new
            {
                p.Id,
                p.UserId,
                p.ExpirationDate,
                p.User.ExpiryNotifications,
                UserLanguage = p.User.Language,
                ProductName = p.Product.Name,
                Translations = p.Product.Translations.Select(t => new
                {
                    t.LanguageId,
                    t.Name
                }).ToList()
            })
            .ToListAsync(ct);

        if (candidates.Count == 0)
        {
            return (0, 0, 0);
        }

        var candidateIds = candidates.Select(c => c.Id).ToList();
        var alreadyNotifiedIds = (await _dbContext.Notifications
            .AsNoTracking()
            .Where(n => n.PantryItemId != null && candidateIds.Contains(n.PantryItemId.Value))
            .Select(n => n.PantryItemId!.Value)
            .ToListAsync(ct))
            .ToHashSet();

        var dueCandidates = candidates
            .Where(c => !alreadyNotifiedIds.Contains(c.Id))
            .ToList();

        if (dueCandidates.Count == 0)
        {
            return (0, 0, 0);
        }

        var resolvedLangByRaw = new Dictionary<string, ResolvedLanguage>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLang in dueCandidates
            .Select(c => c.UserLanguage ?? string.Empty)
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            resolvedLangByRaw[rawLang] = await _localizationService.ResolveLanguageAsync(rawLang, ct);
        }

        var pendingAlerts = new List<PendingAlert>(dueCandidates.Count);
        foreach (var item in dueCandidates)
        {
            var resolvedLang = resolvedLangByRaw[item.UserLanguage ?? string.Empty];
            var localizedProductName = item.Translations
                .FirstOrDefault(t => t.LanguageId == resolvedLang.Id)?.Name
                ?? item.ProductName
                ?? BackendResources.ForLanguage(resolvedLang.Code).FallbackProductName;

            var daysRemaining = item.ExpirationDate.DayNumber - today.DayNumber;
            var notification = new Notification
            {
                UserId = item.UserId,
                PantryItemId = item.Id,
                ProductName = localizedProductName,
                DaysRemaining = daysRemaining,
                IsRead = false,
                CreatedAtUtc = utcNow
            };

            _dbContext.Notifications.Add(notification);
            pendingAlerts.Add(new PendingAlert(notification, item.ExpiryNotifications, resolvedLang.Code));
        }

        await _dbContext.SaveChangesAsync(ct);

        var (pushDelivered, expiredRemoved) = await DispatchPushAlertsAsync(pendingAlerts, ct);
        return (pendingAlerts.Count, pushDelivered, expiredRemoved);
    }

    private async Task<(int PushMessagesDelivered, int ExpiredSubscriptionsRemoved)> DispatchPushAlertsAsync(
        List<PendingAlert> pendingAlerts,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_vapidOptions.PublicKey) ||
            string.IsNullOrWhiteSpace(_vapidOptions.PrivateKey))
        {
            return (0, 0);
        }

        var optedInUserIds = pendingAlerts
            .Where(a => a.ExpiryNotifications)
            .Select(a => a.Notification.UserId)
            .Distinct()
            .ToList();

        if (optedInUserIds.Count == 0)
        {
            return (0, 0);
        }

        var subscriptionsByUser = (await _dbContext.DevicePushSubscriptions
            .AsNoTracking()
            .Where(s => optedInUserIds.Contains(s.UserId))
            .ToListAsync(ct))
            .GroupBy(s => s.UserId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var credentials = new VapidCredentials(
            _vapidOptions.Subject,
            _vapidOptions.PublicKey,
            _vapidOptions.PrivateKey);

        var pushMessagesDelivered = 0;
        var expiredSubscriptionIds = new HashSet<Guid>();

        foreach (var alert in pendingAlerts)
        {
            if (!alert.ExpiryNotifications ||
                !subscriptionsByUser.TryGetValue(alert.Notification.UserId, out var userSubscriptions))
            {
                continue;
            }

            var payload = BuildLocalizedPushPayload(
                alert.ResolvedLanguageCode,
                alert.Notification.ProductName,
                alert.Notification.DaysRemaining);

            foreach (var sub in userSubscriptions)
            {
                if (expiredSubscriptionIds.Contains(sub.Id))
                {
                    continue;
                }

                WebPushDeliveryStatus status;
                try
                {
                    status = await _webPushTransport.SendAsync(
                        new WebPushTarget(sub.Endpoint, sub.P256dh, sub.Auth),
                        payload,
                        credentials,
                        ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Nie udało się wysłać powiadomienia WebPush do {Endpoint}.", sub.Endpoint);
                    status = WebPushDeliveryStatus.Failed;
                }

                if (status == WebPushDeliveryStatus.Delivered)
                {
                    pushMessagesDelivered++;
                }
                else if (status == WebPushDeliveryStatus.SubscriptionExpired)
                {
                    expiredSubscriptionIds.Add(sub.Id);
                }
                else
                {
                    _logger.LogWarning("Dostarczenie powiadomienia WebPush do {Endpoint} nie powiodło się.", sub.Endpoint);
                }
            }
        }

        var expiredSubscriptionsRemoved = 0;
        if (expiredSubscriptionIds.Count > 0)
        {
            expiredSubscriptionsRemoved = await _dbContext.DevicePushSubscriptions
                .Where(s => expiredSubscriptionIds.Contains(s.Id))
                .ExecuteDeleteAsync(ct);
        }

        return (pushMessagesDelivered, expiredSubscriptionsRemoved);
    }

    private static string BuildLocalizedPushPayload(string langCode, string productName, int daysRemaining)
    {
        var res = BackendResources.ForLanguage(langCode);
        var title = res.ExpiryPushTitle;
        var body = daysRemaining <= 0
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, res.ExpiryPushTodayFormat, productName)
            : daysRemaining == 1
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, res.ExpiryPushTomorrowFormat, productName)
                : string.Format(System.Globalization.CultureInfo.InvariantCulture, res.ExpiryPushInDaysFormat, productName, daysRemaining);

        return JsonSerializer.Serialize(new PushNotificationEnvelope(
            new PushNotificationContent(
                title,
                body,
                "/icons/icon-192.png",
                new PushNotificationData(
                    "/magazyn",
                    new PushActionClickMap(new PushActionClickTarget("navigateLastFocusedOrOpen", "/magazyn"))))));
    }

    private sealed record PendingAlert(
        Notification Notification,
        bool ExpiryNotifications,
        string ResolvedLanguageCode);

    private sealed record PushNotificationEnvelope(
        [property: JsonPropertyName("notification")] PushNotificationContent Notification);

    private sealed record PushNotificationContent(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("body")] string Body,
        [property: JsonPropertyName("icon")] string Icon,
        [property: JsonPropertyName("data")] PushNotificationData Data);

    private sealed record PushNotificationData(
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("onActionClick")] PushActionClickMap OnActionClick);

    private sealed record PushActionClickMap(
        [property: JsonPropertyName("default")] PushActionClickTarget Default);

    private sealed record PushActionClickTarget(
        [property: JsonPropertyName("operation")] string Operation,
        [property: JsonPropertyName("url")] string Url);
}

using Granary.Api.Models.Dto.Profile;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Notifications;

public sealed record ExpiryAlertRunSummary(
    int NotificationsCreated,
    int PushMessagesDelivered,
    int ExpiredSubscriptionsRemoved,
    int HistoryItemsPurged);

public interface INotificationService
{
    Task<ServiceResult<List<NotificationDto>>> GetUserNotificationsAsync(
        Guid userId,
        bool onlyUnread,
        string? lang = null,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> MarkNotificationAsReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> SavePushSubscriptionAsync(
        Guid userId,
        PushSubscriptionDto dto,
        CancellationToken ct = default);

    Task<ServiceResult<PushPublicKeyDto>> GetPushPublicKeyAsync();

    Task<ServiceResult<bool>> UpdateExpiryNotificationsAsync(
        Guid userId,
        bool enabled,
        CancellationToken ct = default);

    Task<ExpiryAlertRunSummary> ProcessDueExpiryAlertsAsync(CancellationToken ct = default);
}

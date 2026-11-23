namespace Granary.Api.Services.Notifications;

public sealed record WebPushTarget(string Endpoint, string P256dh, string Auth);

public sealed record VapidCredentials(string Subject, string PublicKey, string PrivateKey);

public enum WebPushDeliveryStatus
{
    Delivered,
    SubscriptionExpired,
    Failed
}

public interface IWebPushTransport
{
    Task<WebPushDeliveryStatus> SendAsync(
        WebPushTarget target,
        string jsonPayload,
        VapidCredentials credentials,
        CancellationToken ct = default);
}

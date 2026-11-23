using System.Net;
using WebPush;

namespace Granary.Api.Services.Notifications;

public sealed class WebPushClientTransport : IWebPushTransport, IDisposable
{
    private readonly WebPushClient _client;
    private readonly ILogger<WebPushClientTransport> _logger;

    public WebPushClientTransport(HttpClient httpClient, ILogger<WebPushClientTransport> logger)
    {
        _client = new WebPushClient(httpClient);
        _logger = logger;
    }

    public async Task<WebPushDeliveryStatus> SendAsync(
        WebPushTarget target,
        string jsonPayload,
        VapidCredentials credentials,
        CancellationToken ct = default)
    {
        try
        {
            var pushSubscription = new PushSubscription(target.Endpoint, target.P256dh, target.Auth);
            var vapidDetails = new VapidDetails(credentials.Subject, credentials.PublicKey, credentials.PrivateKey);

            await _client.SendNotificationAsync(pushSubscription, jsonPayload, vapidDetails, ct);
            return WebPushDeliveryStatus.Delivered;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
        {
            return WebPushDeliveryStatus.SubscriptionExpired;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Nie udało się wysłać push do {Endpoint}.", target.Endpoint);
            return WebPushDeliveryStatus.Failed;
        }
    }

    public void Dispose() => _client.Dispose();
}

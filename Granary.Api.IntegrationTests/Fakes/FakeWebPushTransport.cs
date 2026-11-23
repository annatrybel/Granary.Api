using System.Collections.Concurrent;
using Granary.Api.Services.Notifications;

namespace Granary.Api.IntegrationTests.Fakes;

public sealed record SentWebPushMessage(string Endpoint, string JsonPayload);

public sealed class FakeWebPushTransport : IWebPushTransport
{
    private readonly ConcurrentQueue<SentWebPushMessage> _sentMessages = new();
    private readonly ConcurrentDictionary<string, WebPushDeliveryStatus> _endpointOverrides = new(StringComparer.Ordinal);

    public IReadOnlyCollection<SentWebPushMessage> SentMessages => _sentMessages.ToArray();

    public void MarkEndpointExpired(string endpoint) =>
        _endpointOverrides[endpoint] = WebPushDeliveryStatus.SubscriptionExpired;

    public void MarkEndpointFailed(string endpoint) =>
        _endpointOverrides[endpoint] = WebPushDeliveryStatus.Failed;

    public void Reset()
    {
        while (_sentMessages.TryDequeue(out _)) { }
        _endpointOverrides.Clear();
    }

    public Task<WebPushDeliveryStatus> SendAsync(
        WebPushTarget target,
        string jsonPayload,
        VapidCredentials credentials,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (_endpointOverrides.TryGetValue(target.Endpoint, out var status))
        {
            return Task.FromResult(status);
        }

        _sentMessages.Enqueue(new SentWebPushMessage(target.Endpoint, jsonPayload));
        return Task.FromResult(WebPushDeliveryStatus.Delivered);
    }
}

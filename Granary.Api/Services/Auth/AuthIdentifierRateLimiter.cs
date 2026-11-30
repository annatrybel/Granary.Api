using System.Collections.Concurrent;

namespace Granary.Api.Services.Auth;

public interface IAuthIdentifierRateLimiter
{
    bool TryConsume(string partitionKey);
}

public sealed class AuthIdentifierRateLimiter(TimeProvider timeProvider) : IAuthIdentifierRateLimiter
{
    private const int PermitLimit = 3;
    private const int PruneThreshold = 10_000;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, WindowCounter> _counters = new(StringComparer.Ordinal);

    public bool TryConsume(string partitionKey)
    {
        if (string.IsNullOrWhiteSpace(partitionKey))
        {
            return true;
        }

        var now = timeProvider.GetUtcNow();
        if (_counters.Count > PruneThreshold)
        {
            PruneExpired(now);
        }

        var counter = _counters.GetOrAdd(partitionKey, _ => new WindowCounter(now));
        return counter.TryConsume(now, PermitLimit, Window);
    }

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var entry in _counters)
        {
            if (entry.Value.IsExpired(now, Window))
            {
                _counters.TryRemove(entry.Key, out _);
            }
        }
    }

    private sealed class WindowCounter(DateTimeOffset windowStart)
    {
        private readonly Lock _sync = new();
        private DateTimeOffset _windowStart = windowStart;
        private int _count;

        public bool IsExpired(DateTimeOffset now, TimeSpan window)
        {
            lock (_sync)
            {
                return now - _windowStart >= window;
            }
        }

        public bool TryConsume(DateTimeOffset now, int limit, TimeSpan window)
        {
            lock (_sync)
            {
                if (now - _windowStart >= window)
                {
                    _windowStart = now;
                    _count = 0;
                }

                if (_count >= limit)
                {
                    return false;
                }

                _count++;
                return true;
            }
        }
    }
}

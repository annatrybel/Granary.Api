namespace Granary.Api.IntegrationTests.Fakes;

public sealed class ConfigurableTimeProvider : TimeProvider
{
    public static readonly DateTimeOffset DefaultBaselineUtc = TimeProvider.System.GetUtcNow();

    private readonly Lock _sync = new();
    private DateTimeOffset _utcNow = DefaultBaselineUtc;

    public ConfigurableTimeProvider()
    {
    }

    public ConfigurableTimeProvider(DateTimeOffset initialUtcNow)
    {
        _utcNow = initialUtcNow.ToUniversalTime();
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _utcNow;
        }
    }

    public void SetUtcNow(DateTimeOffset utcNow)
    {
        lock (_sync)
        {
            _utcNow = utcNow.ToUniversalTime();
        }
    }

    public void Advance(TimeSpan delta)
    {
        lock (_sync)
        {
            _utcNow = _utcNow.Add(delta);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _utcNow = DefaultBaselineUtc;
        }
    }
}

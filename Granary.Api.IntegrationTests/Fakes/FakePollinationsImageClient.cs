using Granary.Api.Services.Ai;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;

namespace Granary.Api.IntegrationTests.Fakes;

public sealed class FakePollinationsImageClient : IPollinationsImageClient
{
    public static readonly byte[] DefaultPngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02];

    private readonly Lock _sync = new();
    private readonly List<PollinationsImageRequest> _recordedRequests = [];
    private GeneratedImagePayload _nextPayload = new(DefaultPngBytes, "image/png");
    private ServiceError? _nextFailure;

    public GeneratedImagePayload NextPayload
    {
        get { lock (_sync) { return _nextPayload; } }
        set { lock (_sync) { _nextPayload = value; } }
    }

    public ServiceError? NextFailure
    {
        get { lock (_sync) { return _nextFailure; } }
        set { lock (_sync) { _nextFailure = value; } }
    }

    public IReadOnlyCollection<PollinationsImageRequest> RecordedRequests
    {
        get { lock (_sync) { return _recordedRequests.ToArray(); } }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _recordedRequests.Clear();
            _nextPayload = new GeneratedImagePayload(DefaultPngBytes, "image/png");
            _nextFailure = null;
        }
    }

    public Task<ServiceResult<GeneratedImagePayload>> FetchImageAsync(
        PollinationsImageRequest request,
        CancellationToken ct = default)
    {
        ServiceError? failure;
        GeneratedImagePayload payload;

        lock (_sync)
        {
            _recordedRequests.Add(request);
            failure = _nextFailure;
            _nextFailure = null;
            payload = _nextPayload;
        }

        return Task.FromResult(failure is not null
            ? ServiceResult<GeneratedImagePayload>.Failure(failure)
            : ServiceResult<GeneratedImagePayload>.Success(payload));
    }
}

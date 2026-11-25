using Granary.Api.Services.Results;

namespace Granary.Api.Services.Ai
{
    public interface IPollinationsImageClient
    {
        Task<ServiceResult<GeneratedImagePayload>> FetchImageAsync(
            PollinationsImageRequest request,
            CancellationToken ct = default);
    }
}

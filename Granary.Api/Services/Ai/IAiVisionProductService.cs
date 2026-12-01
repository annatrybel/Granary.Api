using Granary.Api.Models.Dto.Catalog;
using Granary.Api.Services.Results;
using Granary.Api.Services.Storage;

namespace Granary.Api.Services.Ai
{
    public interface IAiVisionProductService
    {
        Task<ServiceResult<ScannedProductDto>> RecognizeProductFromImageAsync(
            UploadedFile? imageFile,
            string? lang = null,
            CancellationToken ct = default);
    }
}

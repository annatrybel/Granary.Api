using Granary.Api.Services.Results;

namespace Granary.Api.Services.Storage;

public interface IFileStorageService
{
    Task<string?> SaveStreamAsync(
        Stream content,
        string contentType,
        string fileName,
        string subfolder = "avatars",
        CancellationToken ct = default);

    Task DeleteFileAsync(
        string? storagePathOrUrl,
        CancellationToken ct = default);

    Task<ServiceResult<string?>> ProcessImageAsync(
        string? newImageUrl,
        string? oldImageUrl = null,
        string subfolder = "images",
        CancellationToken ct = default);

    bool IsManagedUrl(string? url);
}

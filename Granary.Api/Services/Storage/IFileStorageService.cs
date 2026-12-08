using Granary.Api.Services.Results;

namespace Granary.Api.Services.Storage;

public sealed record ImageUploadErrorDescriptors(
    (string Code, string Message) Empty,
    (string Code, string Message) TooLarge,
    (string Code, string Message) InvalidType,
    string UploadFailedMessage = "Nie udało się zapisać obrazu w magazynie plików.");

public interface IFileStorageService
{
    Task<string?> SaveStreamAsync(
        Stream content,
        string contentType,
        string fileName,
        string subfolder = "avatars",
        CancellationToken ct = default);

    Task<ServiceResult<string>> SaveUploadedImageAsync(
        UploadedFile? file,
        string subfolder,
        string fileNamePrefix,
        ImageUploadErrorDescriptors errors,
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

using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Storage;

public abstract class FileStorageServiceBase : IFileStorageService
{
    private readonly string _baseUrl;
    private readonly string _bucketName;

    protected FileStorageServiceBase(string publicBaseUrl, string bucketName)
    {
        _baseUrl = (publicBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        _bucketName = (bucketName ?? string.Empty).Trim().Trim('/');
        PublicBucketPrefix = string.IsNullOrWhiteSpace(_baseUrl) || string.IsNullOrWhiteSpace(_bucketName)
            ? string.Empty
            : $"{_baseUrl}/storage/v1/object/public/{_bucketName}/";
    }

    protected string ConfiguredBaseUrl => _baseUrl;

    protected string ConfiguredBucket => _bucketName;

    protected string PublicBucketPrefix { get; }

    public async Task<string?> SaveStreamAsync(
        Stream content,
        string contentType,
        string fileName,
        string subfolder = "avatars",
        CancellationToken ct = default)
    {
        if (content == null || (content.CanSeek && content.Length == 0))
        {
            return null;
        }

        var (effectiveContentType, _) = ResolveImageMedia(contentType);
        var storagePath = BuildStoragePath(subfolder, effectiveContentType);
        return await UploadStreamCoreAsync(content, storagePath, effectiveContentType, fileName, ct);
    }

    public async Task<ServiceResult<string>> SaveUploadedImageAsync(
        UploadedFile? file,
        string subfolder,
        string fileNamePrefix,
        ImageUploadErrorDescriptors errors,
        CancellationToken ct = default)
    {
        var (validatedImage, imageError) = await RasterImageValidator.ReadAndValidateAsync(file, ct);
        if (validatedImage is null)
        {
            return ServiceResult<string>.Failure(
                RasterImageValidator.MapValidationError(
                    imageError,
                    empty: errors.Empty,
                    tooLarge: errors.TooLarge,
                    invalidType: errors.InvalidType));
        }

        await using var imageStream = new MemoryStream(validatedImage.Bytes);
        var uploadedUrl = await SaveStreamAsync(
            imageStream,
            validatedImage.ContentType,
            $"{fileNamePrefix}{validatedImage.Extension}",
            subfolder,
            ct);

        if (string.IsNullOrWhiteSpace(uploadedUrl))
        {
            return ServiceResult<string>.Failure(
                ServiceError.External("Storage.UploadFailed", errors.UploadFailedMessage));
        }

        return ServiceResult<string>.Success(uploadedUrl);
    }

    public abstract Task DeleteFileAsync(
        string? storagePathOrUrl,
        CancellationToken ct = default);

    public async Task<ServiceResult<string?>> ProcessImageAsync(
        string? newImageUrl,
        string? oldImageUrl = null,
        string subfolder = "images",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newImageUrl))
        {
            if (IsManagedUrl(oldImageUrl))
            {
                await DeleteFileAsync(oldImageUrl, ct);
            }

            return ServiceResult<string?>.Success(null);
        }

        var trimmedNew = newImageUrl.Trim();
        if (string.Equals(trimmedNew, oldImageUrl?.Trim(), StringComparison.Ordinal))
        {
            return ServiceResult<string?>.Success(oldImageUrl);
        }

        if (IsManagedUrl(trimmedNew) || IsSafeLocalAssetPath(trimmedNew))
        {
            if (IsManagedUrl(oldImageUrl) && !string.Equals(oldImageUrl!.Trim(), trimmedNew, StringComparison.Ordinal))
            {
                await DeleteFileAsync(oldImageUrl, ct);
            }

            return ServiceResult<string?>.Success(trimmedNew);
        }

        if (trimmedNew.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryDecodeBase64Bytes(trimmedNew, out var decodedBytes, out var decodeError))
            {
                return decodeError == RasterImageValidationError.TooLarge
                    ? ServiceResult<string?>.Validation("Storage.ImageTooLarge", "Obraz może mieć maksymalnie 5 MB.")
                    : ServiceResult<string?>.Validation("Storage.InvalidImageData", "Przesłane dane obrazu Base64 są nieprawidłowe.");
            }

            if (!RasterImageValidator.TryValidate(decodedBytes, out var validated, out var validationError))
            {
                return validationError == RasterImageValidationError.TooLarge
                    ? ServiceResult<string?>.Validation("Storage.ImageTooLarge", "Obraz może mieć maksymalnie 5 MB.")
                    : ServiceResult<string?>.Validation("Storage.InvalidImageData", "Dozwolone są wyłącznie prawidłowe obrazy JPEG, PNG lub WebP.");
            }

            var generatedName = $"{Guid.NewGuid():N}{validated!.Extension}";
            var persistentUrl = await SaveDecodedBase64Async(
                validated.Bytes,
                validated.ContentType,
                generatedName,
                subfolder,
                ct);

            if (string.IsNullOrWhiteSpace(persistentUrl))
            {
                return ServiceResult<string?>.Failure(
                    ServiceError.External("Storage.UploadFailed", "Nie udało się zapisać obrazu w magazynie plików."));
            }

            if (IsManagedUrl(oldImageUrl))
            {
                await DeleteFileAsync(oldImageUrl, ct);
            }

            return ServiceResult<string?>.Success(persistentUrl);
        }

        return ServiceResult<string?>.Validation(
            "Storage.ExternalUrlNotAllowed",
            "Zewnętrzne adresy URL obrazów nie są obsługiwane. Prześlij plik graficzny.");
    }

    public bool IsManagedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrEmpty(PublicBucketPrefix))
        {
            return false;
        }

        return url.Trim().StartsWith(PublicBucketPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSafeLocalAssetPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return trimmed.StartsWith("/icons/", StringComparison.Ordinal)
               && !trimmed.StartsWith("//", StringComparison.Ordinal)
               && !trimmed.Contains("..", StringComparison.Ordinal)
               && !trimmed.Contains('\\', StringComparison.Ordinal);
    }

    protected abstract Task<string?> UploadStreamCoreAsync(
        Stream content,
        string storagePath,
        string contentType,
        string fileName,
        CancellationToken ct);

    protected string? ExtractStoragePath(string? fileUrlOrKey)
    {
        if (string.IsNullOrWhiteSpace(fileUrlOrKey))
        {
            return null;
        }

        var clean = fileUrlOrKey.Trim();
        if (!string.IsNullOrEmpty(PublicBucketPrefix) &&
            clean.StartsWith(PublicBucketPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var relative = clean.Substring(PublicBucketPrefix.Length).TrimStart('/');
            return string.IsNullOrWhiteSpace(relative) ? null : relative;
        }

        if (Uri.TryCreate(clean, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return null;
        }

        var normalized = clean.TrimStart('/');
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    protected string BuildStoragePath(string subfolder, string? contentType)
    {
        var (_, extension) = ResolveImageMedia(contentType);
        return $"{subfolder.Trim('/')}/{Guid.NewGuid():N}{extension}";
    }

    protected string BuildPublicUrl(string storagePath)
        => $"{PublicBucketPrefix}{storagePath.TrimStart('/')}";

    protected virtual async Task<string?> SaveDecodedBase64Async(
        byte[] bytes,
        string contentType,
        string fileName,
        string subfolder,
        CancellationToken ct)
    {
        await using var stream = new MemoryStream(bytes);
        return await SaveStreamAsync(stream, contentType, fileName, subfolder, ct);
    }

    private static bool TryDecodeBase64Bytes(
        string base64Data,
        out byte[] bytes,
        out RasterImageValidationError error)
    {
        bytes = [];
        error = RasterImageValidationError.InvalidType;

        var commaIndex = base64Data.IndexOf(',');
        if (commaIndex <= 0 || commaIndex >= base64Data.Length - 1)
        {
            return false;
        }

        var header = base64Data[..commaIndex];
        if (!header.Contains(";base64", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rawSpan = base64Data.AsSpan(commaIndex + 1).Trim();
        if (rawSpan.IsEmpty || !System.Buffers.Text.Base64.IsValid(rawSpan, out var decodedLength))
        {
            return false;
        }

        if (decodedLength == 0)
        {
            return false;
        }

        if (decodedLength > RasterImageValidator.MaxImageSizeBytes)
        {
            error = RasterImageValidationError.TooLarge;
            return false;
        }

        var buffer = new byte[decodedLength];
        if (!Convert.TryFromBase64Chars(rawSpan, buffer, out var bytesWritten) || bytesWritten == 0)
        {
            return false;
        }

        bytes = bytesWritten == buffer.Length ? buffer : buffer[..bytesWritten];
        return true;
    }

    private static (string ContentType, string Extension) ResolveImageMedia(string? mediaDescriptor)
    {
        if (!string.IsNullOrWhiteSpace(mediaDescriptor))
        {
            if (mediaDescriptor.Contains("png", StringComparison.OrdinalIgnoreCase))
            {
                return ("image/png", ".png");
            }
            if (mediaDescriptor.Contains("webp", StringComparison.OrdinalIgnoreCase))
            {
                return ("image/webp", ".webp");
            }
        }

        return ("image/jpeg", ".jpg");
    }
}

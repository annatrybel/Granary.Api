using Granary.Api.Services.Errors;

namespace Granary.Api.Services.Storage;

public enum RasterImageValidationError
{
    Empty,
    TooLarge,
    InvalidType
}

public sealed record ValidatedRasterImage(
    byte[] Bytes,
    string ContentType,
    string Extension);

public static class RasterImageValidator
{
    public const long MaxImageSizeBytes = 5 * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool TryValidate(
        ReadOnlySpan<byte> bytes,
        out ValidatedRasterImage? image,
        out RasterImageValidationError error)
    {
        if (bytes.Length == 0)
        {
            image = null;
            error = RasterImageValidationError.Empty;
            return false;
        }

        if (bytes.Length > MaxImageSizeBytes)
        {
            image = null;
            error = RasterImageValidationError.TooLarge;
            return false;
        }

        if (IsPng(bytes))
        {
            image = new ValidatedRasterImage(bytes.ToArray(), "image/png", ".png");
            error = default;
            return true;
        }

        if (IsJpeg(bytes))
        {
            image = new ValidatedRasterImage(bytes.ToArray(), "image/jpeg", ".jpg");
            error = default;
            return true;
        }

        if (IsWebp(bytes))
        {
            image = new ValidatedRasterImage(bytes.ToArray(), "image/webp", ".webp");
            error = default;
            return true;
        }

        image = null;
        error = RasterImageValidationError.InvalidType;
        return false;
    }

    public static async Task<(ValidatedRasterImage? Image, RasterImageValidationError? Error)> ReadAndValidateAsync(
        UploadedFile? file,
        CancellationToken ct = default)
    {
        if (file is null || file.Length <= 0)
        {
            return (null, RasterImageValidationError.Empty);
        }

        if (file.Length > MaxImageSizeBytes)
        {
            return (null, RasterImageValidationError.TooLarge);
        }

        using var buffer = new MemoryStream((int)Math.Min(file.Length, MaxImageSizeBytes));
        var chunk = new byte[81920];
        long totalRead = 0;

        while (true)
        {
            var maxToRead = (int)Math.Min(chunk.Length, MaxImageSizeBytes + 1 - totalRead);
            if (maxToRead <= 0)
            {
                return (null, RasterImageValidationError.TooLarge);
            }

            var read = await file.Content.ReadAsync(chunk.AsMemory(0, maxToRead), ct);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > MaxImageSizeBytes)
            {
                return (null, RasterImageValidationError.TooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        if (totalRead == 0)
        {
            return (null, RasterImageValidationError.Empty);
        }

        return TryValidate(buffer.GetBuffer().AsSpan(0, (int)totalRead), out var validated, out var error)
            ? (validated, null)
            : (null, error);
    }

    public static ServiceError MapValidationError(
        RasterImageValidationError? error,
        (string Code, string Message) empty,
        (string Code, string Message) tooLarge,
        (string Code, string Message) invalidType)
        => error switch
        {
            RasterImageValidationError.TooLarge => ServiceError.Validation(tooLarge.Code, tooLarge.Message),
            RasterImageValidationError.InvalidType => ServiceError.Validation(invalidType.Code, invalidType.Message),
            _ => ServiceError.Validation(empty.Code, empty.Message)
        };

    private static bool IsPng(ReadOnlySpan<byte> bytes)
        => bytes.Length >= PngSignature.Length && bytes[..PngSignature.Length].SequenceEqual(PngSignature);

    private static bool IsJpeg(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool IsWebp(ReadOnlySpan<byte> bytes)
        => bytes.Length >= 12
           && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
           && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P';
}

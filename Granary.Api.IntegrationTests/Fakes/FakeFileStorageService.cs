using System.Collections.Concurrent;
using Granary.Api.Services.Storage;

namespace Granary.Api.IntegrationTests.Fakes;

public enum StoredUploadKind
{
    Stream,
    Base64
}

public sealed record StoredObjectRecord(
    string StoragePath,
    string PublicUrl,
    string ContentType,
    long ByteLength,
    StoredUploadKind UploadKind);

public sealed class FakeFileStorageService : FileStorageServiceBase
{
    public const string PublicBaseUrl = "https://storage.granary.test";
    public const string BucketName = "images";

    private readonly Lock _sync = new();
    private readonly ConcurrentDictionary<string, StoredObjectRecord> _objects = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _deletedPaths = new();
    private bool _failNextUpload;

    public FakeFileStorageService()
        : base(PublicBaseUrl, BucketName)
    {
    }

    public bool FailNextUpload
    {
        get { lock (_sync) { return _failNextUpload; } }
        set { lock (_sync) { _failNextUpload = value; } }
    }

    public IReadOnlyCollection<StoredObjectRecord> UploadedObjects => _objects.Values.ToArray();

    public IReadOnlyCollection<string> DeletedPaths => _deletedPaths.ToArray();

    public void Reset()
    {
        _objects.Clear();
        while (_deletedPaths.TryDequeue(out _)) { }
        lock (_sync) { _failNextUpload = false; }
    }

    protected override async Task<string?> UploadStreamCoreAsync(
        Stream content,
        string storagePath,
        string contentType,
        string fileName,
        CancellationToken ct)
    {
        if (ConsumeFailNextUpload())
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0)
        {
            return null;
        }

        return RecordObject(storagePath, contentType, buffer.Length, StoredUploadKind.Stream);
    }

    public override Task DeleteFileAsync(string? storagePathOrUrl, CancellationToken ct = default)
    {
        var storagePath = ExtractStoragePath(storagePathOrUrl);
        if (!string.IsNullOrWhiteSpace(storagePath))
        {
            _objects.TryRemove(storagePath, out _);
            _deletedPaths.Enqueue(storagePath);
        }

        return Task.CompletedTask;
    }

    protected override Task<string?> SaveDecodedBase64Async(
        byte[] bytes,
        string contentType,
        string fileName,
        string subfolder,
        CancellationToken ct)
    {
        if (ConsumeFailNextUpload())
        {
            return Task.FromResult<string?>(null);
        }

        var storagePath = BuildStoragePath(subfolder, contentType);
        var url = RecordObject(storagePath, contentType, bytes.Length, StoredUploadKind.Base64);
        return Task.FromResult<string?>(url);
    }

    private bool ConsumeFailNextUpload()
    {
        lock (_sync)
        {
            if (!_failNextUpload)
            {
                return false;
            }

            _failNextUpload = false;
            return true;
        }
    }

    private string RecordObject(
        string storagePath,
        string contentType,
        long byteLength,
        StoredUploadKind uploadKind)
    {
        var publicUrl = BuildPublicUrl(storagePath);
        _objects[storagePath] = new StoredObjectRecord(storagePath, publicUrl, contentType, byteLength, uploadKind);
        return publicUrl;
    }
}

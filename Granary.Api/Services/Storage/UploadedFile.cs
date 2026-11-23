namespace Granary.Api.Services.Storage;

public sealed record UploadedFile(
    Stream Content,
    string ContentType,
    string FileName,
    long Length) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

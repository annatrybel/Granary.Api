namespace Granary.Api.Services.Ai;

public sealed record PollinationsImageRequest(
    string Prompt,
    int Width,
    int Height,
    int Seed,
    string NegativePrompt);

public sealed record GeneratedImagePayload(
    byte[] Bytes,
    string ContentType);
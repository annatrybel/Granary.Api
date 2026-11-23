using System.Text;

namespace Granary.Api.IntegrationTests.Utils;

public static class TestMediaBytes
{
    public static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    public static readonly byte[] TinyJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    public static readonly byte[] TinyWebp = [0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50];

    public static readonly byte[] SvgPayload = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");

    public static readonly byte[] HtmlPayload = Encoding.UTF8.GetBytes("<!doctype html><html><body>xss</body></html>");

    public static byte[] CreateOversizedPng(int sizeBytes = 5 * 1024 * 1024 + 1)
    {
        var buffer = new byte[sizeBytes];
        TinyPng.CopyTo(buffer, 0);
        return buffer;
    }

    public static string TinyPngDataUri =>
        $"data:image/png;base64,{Convert.ToBase64String(TinyPng)}";

    public static string SvgDataUri =>
        $"data:image/png;base64,{Convert.ToBase64String(SvgPayload)}";

    public static string CreateOversizedPngDataUri(int sizeBytes = 6 * 1024 * 1024) =>
        $"data:image/png;base64,{Convert.ToBase64String(CreateOversizedPng(sizeBytes))}";
}

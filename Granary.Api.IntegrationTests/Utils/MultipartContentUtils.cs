using System.Net.Http.Headers;

namespace Granary.Api.IntegrationTests.Utils;

public static class MultipartContentUtils
{
    public static MultipartFormDataContent CreateImageUpload(
        string fieldName,
        string fileName,
        byte[] bytes,
        string contentType = "image/png",
        params (string Key, string Value)[] fields)
    {
        var form = CreateFieldsOnly(fields);
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(fileContent, fieldName, fileName);
        return form;
    }

    public static MultipartFormDataContent CreateFieldsOnly(params (string Key, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (key, value) in fields)
        {
            form.Add(new StringContent(value), key);
        }

        return form;
    }
}

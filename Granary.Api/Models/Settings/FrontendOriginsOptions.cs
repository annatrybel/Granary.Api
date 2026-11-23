namespace Granary.Api.Models.Settings;

public class FrontendOriginsOptions
{
    public const string SectionName = "FrontendOrigins";

    public string UserBaseUrl { get; set; } = string.Empty;
    public string? AdminBaseUrl { get; set; }
}

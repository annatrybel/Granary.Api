namespace Granary.Api.Models.Settings;

public class VapidOptions
{
    public const string SectionName = "Vapid";

    public string Subject { get; set; } = "mailto:admin@granary.pl";
    public string PublicKey { get; set; } = string.Empty;
    public string PrivateKey { get; set; } = string.Empty;
    public string[] AllowedEndpointHosts { get; set; } = [];
}

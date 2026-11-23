namespace Granary.Api.Models.Settings;

public sealed class ForwardedHeadersProxyOptions
{
    public const string SectionName = "ForwardedHeaders";

    public bool TrustAllProxies { get; set; }
    public int ForwardLimit { get; set; } = 1;
    public string[] KnownProxies { get; set; } = [];
    public string[] KnownNetworks { get; set; } = [];
}

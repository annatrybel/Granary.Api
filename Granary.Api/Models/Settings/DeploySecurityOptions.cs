namespace Granary.Api.Models.Settings;

public class DeploySecurityOptions
{
    public const string SectionName = "DeploySecurity";

    public string? DeploySecret { get; set; }
}

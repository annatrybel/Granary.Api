namespace Granary.Api.Models.Settings;

public class EmailOptions
{
    public const string SectionName = "EmailConfiguration";

    public string From { get; set; } = string.Empty;
    public string SmtpServer { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? AdminEmail { get; set; }
    public string? SupportEmail { get; set; }
    public string? GoogleScriptWebhookUrl { get; set; }
    public string? GoogleScriptSecret { get; set; }
    public string BrandName { get; set; } = "Granary";
    public string? LogoUrl { get; set; }
}

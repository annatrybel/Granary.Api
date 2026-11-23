using System.Net;
using Granary.Api.Models.Settings;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Auth;

public interface IFrontendUrlBuilder
{
    string[] GetAllowedOrigins();
    string? ResolveAllowedOrigin(string? candidate = null);
    string BuildPasswordResetUrl(string token, string email, string? frontendOrigin = null);
    string BuildConfirmEmailUrl(string token, string email, string? frontendOrigin = null);
    string BuildAccountSetupUrl(string token, string email, bool isAdmin = false);
    string BuildPantryInvitationUrl(Guid inviterUserId);
    string BuildExternalLoginSuccessUrl(string origin, string accessToken, string refreshToken);
    string BuildExternalLoginErrorUrl(string origin, string errorMessage);
}

public class FrontendUrlBuilder : IFrontendUrlBuilder
{
    private readonly FrontendOriginsOptions _options;

    public FrontendUrlBuilder(IOptions<FrontendOriginsOptions> options)
    {
        _options = options.Value;
    }

    public string[] GetAllowedOrigins()
    {
        var userOrigin = ExtractOrigin(_options.UserBaseUrl);
        var adminOrigin = ExtractOrigin(_options.AdminBaseUrl);

        return new[] { userOrigin, adminOrigin }
            .Where(url => !string.IsNullOrEmpty(url))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()!;
    }

    public string? ResolveAllowedOrigin(string? candidate = null)
    {
        var allowedOrigins = GetAllowedOrigins();
        if (allowedOrigins.Length == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(candidate))
        {
            var candidateOrigin = ExtractOrigin(candidate);
            if (candidateOrigin is not null)
            {
                var matched = allowedOrigins.FirstOrDefault(o =>
                    string.Equals(o, candidateOrigin, StringComparison.OrdinalIgnoreCase));

                if (matched is not null)
                {
                    return matched;
                }
            }

            return null;
        }

        return allowedOrigins[0];
    }

    public static bool IsValidHttpOrigin(string? value) => ExtractOrigin(value) is not null;

    public static string? ExtractOrigin(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
            string.IsNullOrEmpty(uri.UserInfo))
        {
            return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        }

        return null;
    }

    public string BuildPasswordResetUrl(string token, string email, string? frontendOrigin = null)
        => BuildTokenUrl("reset-password", token, email, frontendOrigin);

    public string BuildConfirmEmailUrl(string token, string email, string? frontendOrigin = null)
        => BuildTokenUrl("confirm-email", token, email, frontendOrigin);

    public string BuildAccountSetupUrl(string token, string email, bool isAdmin = false)
    {
        var targetOrigin = isAdmin && !string.IsNullOrWhiteSpace(_options.AdminBaseUrl)
            ? _options.AdminBaseUrl
            : _options.UserBaseUrl;

        var baseUrl = ExtractOrigin(targetOrigin)
            ?? throw new InvalidOperationException("Brak poprawnego adresu bazowego frontendu w konfiguracji.");

        return FormatTokenUrl(baseUrl, "reset-password", token, email);
    }

    public string BuildPantryInvitationUrl(Guid inviterUserId)
    {
        var baseUrl = ResolveAllowedOrigin()
            ?? throw new InvalidOperationException("Brak poprawnego adresu frontendu w konfiguracji.");

        return $"{baseUrl}/join/{inviterUserId}";
    }

    public string BuildExternalLoginSuccessUrl(string origin, string accessToken, string refreshToken)
    {
        var safeOrigin = ResolveAllowedOrigin(origin)
            ?? throw new InvalidOperationException("Niedozwolony adres powrotny frontendu.");

        return $"{safeOrigin}/login-success#token={Uri.EscapeDataString(accessToken)}&refreshToken={Uri.EscapeDataString(refreshToken)}";
    }

    public string BuildExternalLoginErrorUrl(string origin, string errorMessage)
    {
        var safeOrigin = ResolveAllowedOrigin(origin)
            ?? throw new InvalidOperationException("Niedozwolony adres powrotny frontendu.");

        return $"{safeOrigin}/login?error={Uri.EscapeDataString(errorMessage)}";
    }

    private string BuildTokenUrl(string path, string token, string email, string? frontendOrigin)
    {
        var baseUrl = ResolveAllowedOrigin(frontendOrigin)
            ?? throw new InvalidOperationException("Brak poprawnego lub dozwolonego adresu frontendu w konfiguracji.");

        return FormatTokenUrl(baseUrl, path, token, email);
    }

    private static string FormatTokenUrl(string baseUrl, string path, string token, string email)
        => $"{baseUrl}/{path}?token={WebUtility.UrlEncode(token)}&email={WebUtility.UrlEncode(email)}";
}

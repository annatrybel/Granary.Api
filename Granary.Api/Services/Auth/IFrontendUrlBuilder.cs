namespace Granary.Api.Services.Auth
{
    public interface IFrontendUrlBuilder
    {
        string[] GetAllowedOrigins();
        string? ResolveAllowedOrigin(string? candidate = null);
        string BuildPasswordResetUrl(string token, string email, string? frontendOrigin = null);
        string BuildAccountSetupUrl(string token, string email, bool isAdmin = false);
        string BuildEmailChangeConfirmUrl(Guid userId, string newEmail, string token);
        string BuildPantryInvitationUrl(Guid inviterUserId);
        string BuildExternalLoginSuccessUrl(string origin, string accessToken, string refreshToken);
        string BuildExternalLoginErrorUrl(string origin, string errorMessage);
    }
}

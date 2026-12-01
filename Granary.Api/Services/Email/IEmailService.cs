using Granary.Api.Models.Dto.Contact;
using Granary.Api.Services.Results;

namespace Granary.Api.Services.Email
{
    public interface IEmailService
    {
        Task<ServiceResult> SendContactMessageToAdminAsync(
            ContactMessageDto message,
            string? verifiedCallerEmail = null,
            string? callerLanguageCode = null);

        Task<ServiceResult> SendSharedPantryInvitationAsync(
            string senderName,
            string recipientEmail,
            string pantryName,
            string invitationUrl,
            bool userExists,
            string? languageCode = null);

        Task<ServiceResult> SendAccountSetupAsync(
            string recipientEmail,
            string? userName,
            string setupUrl,
            string? languageCode = null);

        Task<ServiceResult> SendPasswordResetEmailAsync(
            string recipientEmail,
            string? userName,
            string resetUrl,
            string? languageCode = null);

        Task<ServiceResult> SendAccountActivationEmailAsync(
            string recipientEmail,
            string? userName,
            string activationUrl,
            string? languageCode = null);

        Task<ServiceResult> SendEmailChangeConfirmationAsync(
            string recipientEmail,
            string? userName,
            string confirmUrl,
            string? languageCode = null);
    }
}

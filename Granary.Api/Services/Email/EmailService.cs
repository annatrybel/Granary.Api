using System.Net;
using Granary.Api.Models.Dto.Contact;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Results;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Email
{
    public class EmailService : IEmailService
    {
        private readonly IEmailSender _emailSender;
        private readonly ILogger<EmailService> _logger;
        private readonly EmailOptions _emailOptions;

        public EmailService(
            IEmailSender emailSender,
            ILogger<EmailService> logger,
            IOptions<EmailOptions> emailOptions)
        {
            _emailSender = emailSender;
            _logger = logger;
            _emailOptions = emailOptions.Value;
        }


        public async Task<ServiceResult> SendContactMessageToAdminAsync(ContactMessageDto message, string? verifiedCallerEmail = null)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(message.Email) || string.IsNullOrWhiteSpace(message.Message))
                {
                    return ServiceResult.Validation("Email.MissingContent", "Adres e-mail oraz treść wiadomości są wymagane.");
                }

                string adminEmail = _emailOptions.AdminEmail
                                 ?? _emailOptions.SupportEmail
                                 ?? _emailOptions.From;

                if (string.IsNullOrEmpty(adminEmail))
                {
                    _logger.LogError("Adres email administratora nie został skonfigurowany w appsettings.json.");
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string plainSubject = StripHeaderLineBreaks(
                    string.IsNullOrWhiteSpace(message.Subject) ? "Zapytanie z Centrum Pomocy" : message.Subject);
                string safeName = WebUtility.HtmlEncode(message.Name?.Trim() ?? "Użytkownik");
                string safeEmail = WebUtility.HtmlEncode(message.Email.Trim());
                string safeAccountEmail = WebUtility.HtmlEncode(verifiedCallerEmail ?? "brak zweryfikowanego konta");
                string safeSubject = WebUtility.HtmlEncode(plainSubject);
                string safeMessage = WebUtility.HtmlEncode(message.Message.Trim()).Replace("\n", "<br/>");

                string emailSubject = $"[Smart Pantry Wsparcie] {plainSubject}";
                string emailBody = $"""

                                                        <div style='font-family: Arial, sans-serif; color: #1B1C18; line-height: 1.6; max-width: 600px;'>
                                                            <h2 style='color: #536500; border-bottom: 2px solid #536500; padding-bottom: 8px;'>Nowa wiadomość z Centrum Pomocy</h2>
                                                            <p><strong>Użytkownik:</strong> {safeName} ({safeAccountEmail})</p>
                                                            <p><strong>Adres zwrotny:</strong> <a href='mailto:{safeEmail}' style='color: #536500;'>{safeEmail}</a></p>
                                                            <p><strong>Wybrany temat:</strong> {safeSubject}</p>
                                                            <p><strong>Treść zgłoszenia:</strong></p>
                                                            <div style='background-color: #F6F3F2; padding: 16px; border-left: 4px solid #536500; border-radius: 6px; margin: 12px 0;'>
                                                                {safeMessage}
                                                            </div>
                                                            <hr style='border: none; border-top: 1px solid #E1E3D5; margin: 20px 0;'>
                                                            <p style='font-size: 11px; color: #757962;'>Wiadomość wysłana z poziomu profilu użytkownika w aplikacji Smart Pantry.</p>
                                                        </div>
                                                    
                                    """;

                await _emailSender.SendEmailAsync(adminEmail, emailSubject, emailBody);
                if (!string.IsNullOrWhiteSpace(verifiedCallerEmail))
                {
                    await SendContactConfirmationToUserAsync(verifiedCallerEmail, message.Name, safeSubject, safeMessage);
                }

                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Wystąpił błąd podczas wysyłania wiadomości kontaktowej.");
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        private async Task SendContactConfirmationToUserAsync(string verifiedRecipientEmail, string? senderName, string safeSubject, string safeMessageHtml)
        {
            try
            {
                string confirmationSubject = "Potwierdzenie otrzymania wiadomości – Smart Pantry";
                string confirmationBody = $"""

                                                               <div style='font-family: Arial, sans-serif; color: #1B1C18; line-height: 1.6; max-width: 600px;'>
                                                                   <h2 style='color: #536500;'>Dziękujemy za kontakt!</h2>
                                                                   <p>Witaj <strong>{WebUtility.HtmlEncode(senderName ?? "Użytkowniku")}</strong>,</p>
                                                                   <p>Otrzymaliśmy Twoją wiadomość w sprawie: <em>{safeSubject}</em>. Nasz zespół odpowie na nią bezpośrednio na ten adres e-mail.</p>
                                                                   <div style='background-color: #F6F3F2; padding: 14px; border-left: 4px solid #536500; border-radius: 4px; margin: 16px 0; font-size: 13px;'>
                                                                       {safeMessageHtml}
                                                                   </div>
                                                                   <hr style='border: none; border-top: 1px solid #E1E3D5; margin: 20px 0;'>
                                                                   <p style='color: #536500; font-weight: bold;'>Zespół Smart Pantry</p>
                                                               </div>
                                                           
                                           """;

                await _emailSender.SendEmailAsync(verifiedRecipientEmail, confirmationSubject, confirmationBody);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Nie udało się wysłać automatycznego potwierdzenia do użytkownika {UserEmail}.", verifiedRecipientEmail);
            }
        }

        public async Task<ServiceResult> SendAccountActivationEmailAsync(string recipientEmail, string userName, string activationUrl)
        {
            try
            {
                string templatePath = ResolveTemplatePath("AccountActivationEmail.html");
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = await File.ReadAllTextAsync(templatePath);
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(userName));
                body = body.Replace("{ActivationUrl}", WebUtility.HtmlEncode(activationUrl));

                await _emailSender.SendEmailAsync(recipientEmail, "Aktywuj swoje konto – Smart Pantry", body);
                _logger.LogInformation("Wysłano e-mail aktywacyjny na adres {RecipientEmail}", recipientEmail);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd wysyłania e-maila aktywacyjnego do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        public async Task<ServiceResult> SendPasswordResetEmailAsync(string recipientEmail, string userName, string resetUrl)
        {
            try
            {
                string templatePath = ResolveTemplatePath("ForgotPasswordEmail.html");
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = await File.ReadAllTextAsync(templatePath);
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(userName));
                body = body.Replace("{CallbackUrl}", WebUtility.HtmlEncode(resetUrl));

                await _emailSender.SendEmailAsync(recipientEmail, "Reset hasła – Smart Pantry", body);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd wysyłania linku resetu hasła do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        public async Task<ServiceResult> SendSharedPantryInvitationAsync(
            string senderName,
            string recipientEmail,
            string pantryName,
            string invitationUrl,
            bool userExists)
        {
            try
            {
                string cleanSenderName = StripHeaderLineBreaks(senderName);
                string cleanPantryName = StripHeaderLineBreaks(pantryName);
                string subject = $"{cleanSenderName} zaprasza Cię do wspólnej spiżarni '{cleanPantryName}'!";
                string templateFileName = userExists
                    ? "SharedPantryInvitationExistingUser.html"
                    : "SharedPantryInvitationNewUser.html";

                string? emailBody = await CreateInvitationBodyAsync(senderName, pantryName, invitationUrl, templateFileName);

                if (emailBody == null)
                {
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                await _emailSender.SendEmailAsync(recipientEmail, subject, emailBody);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd podczas wysyłania zaproszenia do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        private async Task<string?> CreateInvitationBodyAsync(string? senderName, string pantryName, string invitationUrl, string templateFileName)
        {
            string templatePath = ResolveTemplatePath(templateFileName);
            if (!File.Exists(templatePath))
            {
                _logger.LogError("Nie znaleziono pliku szablonu email: {TemplatePath}", templatePath);
                return null;
            }

            string content = await File.ReadAllTextAsync(templatePath);
            content = content.Replace("{InviterName}", WebUtility.HtmlEncode(senderName ?? "Współdomownik"));
            content = content.Replace("{PantryName}", WebUtility.HtmlEncode(pantryName));
            content = content.Replace("{InvitationUrl}", WebUtility.HtmlEncode(invitationUrl));

            return content;
        }

        public async Task<ServiceResult> SendAccountSetupAsync(string recipientEmail, string userName, string setupUrl)
        {
            try
            {
                string templatePath = ResolveTemplatePath("AccountSetupEmail.html");
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = await File.ReadAllTextAsync(templatePath);
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(userName));
                body = body.Replace("{SetupUrl}", WebUtility.HtmlEncode(setupUrl));

                await _emailSender.SendEmailAsync(recipientEmail, "Smart Pantry - ustaw hasło do swojego konta", body);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd wysyłania linku do ustawienia hasła do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        public async Task<ServiceResult> SendEmailChangeConfirmationAsync(string recipientEmail, string userName, string confirmUrl)
        {
            try
            {
                string templatePath = ResolveTemplatePath("ChangeEmailConfirmation.html");
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = await File.ReadAllTextAsync(templatePath);
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(userName));
                body = body.Replace("{ConfirmUrl}", WebUtility.HtmlEncode(confirmUrl));

                await _emailSender.SendEmailAsync(recipientEmail, "Potwierdź zmianę adresu e-mail – Smart Pantry", body);
                _logger.LogInformation("Wysłano link potwierdzający zmianę e-maila na adres {RecipientEmail}", recipientEmail);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd wysyłania linku potwierdzającego zmianę e-maila do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        private static string StripHeaderLineBreaks(string? value)
            => string.IsNullOrEmpty(value)
                ? string.Empty
                : value.Replace("\r", string.Empty, StringComparison.Ordinal)
                       .Replace("\n", string.Empty, StringComparison.Ordinal)
                       .Trim();

        private static string ResolveTemplatePath(string templateFileName)
        {
            string primaryPath = Path.Combine(AppContext.BaseDirectory, "Templates", templateFileName);
            if (File.Exists(primaryPath)) return primaryPath;

            return Path.Combine(Directory.GetCurrentDirectory(), "Templates", templateFileName);
        }
    }
}
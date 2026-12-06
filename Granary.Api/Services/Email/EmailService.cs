using System.Globalization;
using System.Net;
using Granary.Api.Models.Dto.Contact;
using Granary.Api.Models.Settings;
using Granary.Api.Services.Errors;
using Granary.Api.Services.Localization;
using Granary.Api.Services.Results;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Email
{
    public class EmailService : IEmailService
    {
        private const string DefaultBrandName = "Granary";

        private readonly IEmailSender _emailSender;
        private readonly ILogger<EmailService> _logger;
        private readonly EmailOptions _emailOptions;
        private readonly FrontendOriginsOptions _frontendOrigins;

        public EmailService(
            IEmailSender emailSender,
            ILogger<EmailService> logger,
            IOptions<EmailOptions> emailOptions,
            IOptions<FrontendOriginsOptions> frontendOriginsOptions)
        {
            _emailSender = emailSender;
            _logger = logger;
            _emailOptions = emailOptions.Value;
            _frontendOrigins = frontendOriginsOptions.Value;
        }

        public async Task<ServiceResult> SendContactMessageToAdminAsync(
            ContactMessageDto message,
            string? verifiedCallerEmail = null,
            string? callerLanguageCode = null)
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

                string brandName = ResolveBrandName();
                string safeBrandName = WebUtility.HtmlEncode(brandName);
                string emailSubject = $"[{brandName} Wsparcie] {plainSubject}";
                string emailBody = $"""

                                                        <div style='font-family: Arial, sans-serif; color: #1B1C18; line-height: 1.6; max-width: 600px;'>
                                                            {BuildBrandLogoHtml()}
                                                            <h2 style='color: #536500; border-bottom: 2px solid #536500; padding-bottom: 8px;'>Nowa wiadomość z Centrum Pomocy</h2>
                                                            <p><strong>Użytkownik:</strong> {safeName} ({safeAccountEmail})</p>
                                                            <p><strong>Adres zwrotny:</strong> <a href='mailto:{safeEmail}' style='color: #536500;'>{safeEmail}</a></p>
                                                            <p><strong>Wybrany temat:</strong> {safeSubject}</p>
                                                            <p><strong>Treść zgłoszenia:</strong></p>
                                                            <div style='background-color: #F6F3F2; padding: 16px; border-left: 4px solid #536500; border-radius: 6px; margin: 12px 0;'>
                                                                {safeMessage}
                                                            </div>
                                                            <hr style='border: none; border-top: 1px solid #E1E3D5; margin: 20px 0;'>
                                                            <p style='font-size: 11px; color: #757962;'>Wiadomość wysłana z poziomu profilu użytkownika w aplikacji {safeBrandName}.</p>
                                                        </div>
                                                    
                                    """;

                await _emailSender.SendEmailAsync(adminEmail, emailSubject, emailBody);
                if (!string.IsNullOrWhiteSpace(verifiedCallerEmail))
                {
                    await SendContactConfirmationToUserAsync(
                        verifiedCallerEmail,
                        message.Name,
                        safeSubject,
                        safeMessage,
                        callerLanguageCode);
                }

                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Wystąpił błąd podczas wysyłania wiadomości kontaktowej.");
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        private async Task SendContactConfirmationToUserAsync(
            string verifiedRecipientEmail,
            string? senderName,
            string safeSubject,
            string safeMessageHtml,
            string? languageCode)
        {
            try
            {
                var res = BackendResources.ForLanguage(languageCode);
                var safeDisplayName = WebUtility.HtmlEncode(
                    string.IsNullOrWhiteSpace(senderName) ? res.DefaultUserGreeting : senderName.Trim());
                var greetingHtml = string.Format(CultureInfo.InvariantCulture, res.EmailContactConfirmationGreetingFormat, safeDisplayName);
                var bodyHtml = string.Format(CultureInfo.InvariantCulture, res.EmailContactConfirmationBodyFormat, safeSubject);

                string confirmationBody = $"""

                                                               <div style='font-family: Arial, sans-serif; color: #1B1C18; line-height: 1.6; max-width: 600px;'>
                                                                   {BuildBrandLogoHtml()}
                                                                   <h2 style='color: #536500;'>{res.EmailContactConfirmationHeading}</h2>
                                                                   <p>{greetingHtml}</p>
                                                                   <p>{bodyHtml}</p>
                                                                   <div style='background-color: #F6F3F2; padding: 14px; border-left: 4px solid #536500; border-radius: 4px; margin: 16px 0; font-size: 13px;'>
                                                                       {safeMessageHtml}
                                                                   </div>
                                                                   <hr style='border: none; border-top: 1px solid #E1E3D5; margin: 20px 0;'>
                                                                   <p style='color: #536500; font-weight: bold;'>{WebUtility.HtmlEncode(ApplyBrandToText(res.EmailSignatureTeam))}</p>
                                                               </div>
                                                           
                                           """;

                await _emailSender.SendEmailAsync(
                    verifiedRecipientEmail,
                    ApplyBrandToText(res.EmailContactConfirmationSubject),
                    confirmationBody);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Nie udało się wysłać automatycznego potwierdzenia do użytkownika {UserEmail}.", verifiedRecipientEmail);
            }
        }

        public async Task<ServiceResult> SendAccountActivationEmailAsync(
            string recipientEmail,
            string? userName,
            string activationUrl,
            string? languageCode = null)
        {
            try
            {
                var res = BackendResources.ForLanguage(languageCode);
                string templatePath = ResolveTemplatePath("AccountActivationEmail.html", res.LanguageCode);
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = ApplyBranding(await File.ReadAllTextAsync(templatePath));
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(ResolveUserGreeting(userName, res)));
                body = body.Replace("{ActivationUrl}", WebUtility.HtmlEncode(activationUrl));

                await _emailSender.SendEmailAsync(recipientEmail, ApplyBrandToText(res.EmailAccountActivationSubject), body);
                _logger.LogInformation("Wysłano e-mail aktywacyjny na adres {RecipientEmail} ({Lang})", recipientEmail, res.LanguageCode);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd wysyłania e-maila aktywacyjnego do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        public async Task<ServiceResult> SendPasswordResetEmailAsync(
            string recipientEmail,
            string? userName,
            string resetUrl,
            string? languageCode = null)
        {
            try
            {
                var res = BackendResources.ForLanguage(languageCode);
                string templatePath = ResolveTemplatePath("ForgotPasswordEmail.html", res.LanguageCode);
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = ApplyBranding(await File.ReadAllTextAsync(templatePath));
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(ResolveUserGreeting(userName, res)));
                body = body.Replace("{CallbackUrl}", WebUtility.HtmlEncode(resetUrl));

                await _emailSender.SendEmailAsync(recipientEmail, ApplyBrandToText(res.EmailPasswordResetSubject), body);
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
            bool userExists,
            string? languageCode = null)
        {
            try
            {
                var res = BackendResources.ForLanguage(languageCode);
                string cleanSenderName = StripHeaderLineBreaks(senderName);
                string cleanPantryName = StripHeaderLineBreaks(pantryName);
                string subject = string.Format(
                    CultureInfo.InvariantCulture,
                    res.EmailSharedPantryInvitationSubjectFormat,
                    cleanSenderName,
                    cleanPantryName);
                string templateFileName = userExists
                    ? "SharedPantryInvitationExistingUser.html"
                    : "SharedPantryInvitationNewUser.html";

                string? emailBody = await CreateInvitationBodyAsync(
                    senderName,
                    pantryName,
                    invitationUrl,
                    templateFileName,
                    res);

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

        private async Task<string?> CreateInvitationBodyAsync(
            string? senderName,
            string pantryName,
            string invitationUrl,
            string templateFileName,
            BackendResourcePack res)
        {
            string templatePath = ResolveTemplatePath(templateFileName, res.LanguageCode);
            if (!File.Exists(templatePath))
            {
                _logger.LogError("Nie znaleziono pliku szablonu email: {TemplatePath}", templatePath);
                return null;
            }

            string content = ApplyBranding(await File.ReadAllTextAsync(templatePath));
            content = content.Replace("{InviterName}", WebUtility.HtmlEncode(
                string.IsNullOrWhiteSpace(senderName) ? res.DefaultInviterName : senderName));
            content = content.Replace("{PantryName}", WebUtility.HtmlEncode(pantryName));
            content = content.Replace("{InvitationUrl}", WebUtility.HtmlEncode(invitationUrl));

            return content;
        }

        public async Task<ServiceResult> SendAccountSetupAsync(
            string recipientEmail,
            string? userName,
            string setupUrl,
            string? languageCode = null)
        {
            try
            {
                var res = BackendResources.ForLanguage(languageCode);
                string templatePath = ResolveTemplatePath("AccountSetupEmail.html", res.LanguageCode);
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = ApplyBranding(await File.ReadAllTextAsync(templatePath));
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(ResolveUserGreeting(userName, res)));
                body = body.Replace("{SetupUrl}", WebUtility.HtmlEncode(setupUrl));

                await _emailSender.SendEmailAsync(recipientEmail, ApplyBrandToText(res.EmailAccountSetupSubject), body);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd wysyłania linku do ustawienia hasła do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        public async Task<ServiceResult> SendEmailChangeConfirmationAsync(
            string recipientEmail,
            string? userName,
            string confirmUrl,
            string? languageCode = null)
        {
            try
            {
                var res = BackendResources.ForLanguage(languageCode);
                string templatePath = ResolveTemplatePath("ChangeEmailConfirmation.html", res.LanguageCode);
                if (!File.Exists(templatePath))
                {
                    _logger.LogError("Nie znaleziono szablonu email: {TemplatePath}", templatePath);
                    return ServiceResult.Failure(EmailError.ConfigurationError());
                }

                string body = ApplyBranding(await File.ReadAllTextAsync(templatePath));
                body = body.Replace("{UserName}", WebUtility.HtmlEncode(ResolveUserGreeting(userName, res)));
                body = body.Replace("{ConfirmUrl}", WebUtility.HtmlEncode(confirmUrl));

                await _emailSender.SendEmailAsync(recipientEmail, ApplyBrandToText(res.EmailChangeConfirmationSubject), body);
                _logger.LogInformation("Wysłano link potwierdzający zmianę e-maila na adres {RecipientEmail} ({Lang})", recipientEmail, res.LanguageCode);
                return ServiceResult.Success();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Błąd wysyłania linku potwierdzającego zmianę e-maila do {RecipientEmail}", recipientEmail);
                return ServiceResult.Failure(EmailError.SendFailed());
            }
        }

        private string ResolveBrandName()
            => string.IsNullOrWhiteSpace(_emailOptions.BrandName)
                ? DefaultBrandName
                : _emailOptions.BrandName.Trim();

        private string? ResolveLogoUrl()
        {
            if (!string.IsNullOrWhiteSpace(_emailOptions.LogoUrl))
            {
                return _emailOptions.LogoUrl.Trim();
            }

            if (!string.IsNullOrWhiteSpace(_frontendOrigins.UserBaseUrl))
            {
                return $"{_frontendOrigins.UserBaseUrl.TrimEnd('/')}/icons/icon-192.png";
            }

            return null;
        }

        private string BuildBrandLogoHtml()
        {
            var logoUrl = ResolveLogoUrl();
            if (string.IsNullOrWhiteSpace(logoUrl))
            {
                return string.Empty;
            }

            var safeLogoUrl = WebUtility.HtmlEncode(logoUrl);
            var safeBrandName = WebUtility.HtmlEncode(ResolveBrandName());
            return $"<div style=\"margin: 0 auto 16px auto; text-align: center;\"><img src=\"{safeLogoUrl}\" alt=\"{safeBrandName}\" width=\"56\" height=\"56\" style=\"width: 56px; height: 56px; border-radius: 14px; display: inline-block;\" /></div>";
        }

        private string ApplyBranding(string template)
        {
            var safeBrandName = WebUtility.HtmlEncode(ResolveBrandName());
            return template
                .Replace("{BrandLogoHtml}", BuildBrandLogoHtml(), StringComparison.Ordinal)
                .Replace("{BrandName}", safeBrandName, StringComparison.Ordinal);
        }

        private string ApplyBrandToText(string text)
        {
            var brandName = ResolveBrandName();
            return string.Equals(brandName, DefaultBrandName, StringComparison.Ordinal)
                ? text
                : text.Replace(DefaultBrandName, brandName, StringComparison.Ordinal);
        }

        private static string ResolveUserGreeting(string? userName, BackendResourcePack res)
            => string.IsNullOrWhiteSpace(userName) ? res.DefaultUserGreeting : userName.Trim();

        private static string StripHeaderLineBreaks(string? value)
            => string.IsNullOrEmpty(value)
                ? string.Empty
                : value.Replace("\r", string.Empty, StringComparison.Ordinal)
                       .Replace("\n", string.Empty, StringComparison.Ordinal)
                       .Trim();

        private static string ResolveTemplatePath(string templateFileName, string langCode)
        {
            var locale = BackendResources.NormalizeLanguageCode(langCode);
            string[] candidates =
            [
                Path.Combine(AppContext.BaseDirectory, "Templates", locale, templateFileName),
                Path.Combine(Directory.GetCurrentDirectory(), "Templates", locale, templateFileName),
                Path.Combine(AppContext.BaseDirectory, "Templates", BackendResources.DefaultLanguageCode, templateFileName),
                Path.Combine(Directory.GetCurrentDirectory(), "Templates", BackendResources.DefaultLanguageCode, templateFileName)
            ];

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return candidates[0];
        }
    }
}

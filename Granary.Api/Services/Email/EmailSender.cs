using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text.Json;
using Granary.Api.Models.Settings;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Email
{
    public class EmailSender : IEmailSender
    {
        private readonly EmailOptions _options;
        private readonly HttpClient _httpClient;

        public EmailSender(IOptions<EmailOptions> options, HttpClient httpClient)
        {
            _options = options.Value;
            _httpClient = httpClient;
        }

        public async Task SendEmailAsync(string email, string subject, string htmlMessage)
        {
            if (!string.IsNullOrWhiteSpace(_options.GoogleScriptWebhookUrl))
            {
                await SendViaGoogleScriptAsync(email, subject, htmlMessage);
                return;
            }

            await SendViaSmtpAsync(email, subject, htmlMessage);
        }

        private async Task SendViaGoogleScriptAsync(string email, string subject, string htmlMessage)
        {
            if (string.IsNullOrWhiteSpace(_options.GoogleScriptSecret))
            {
                throw new InvalidOperationException("Brak sekretu Google Script (GOOGLE_SCRIPT_EMAIL_SECRET).");
            }

            string? senderName = null;
            if (!string.IsNullOrWhiteSpace(_options.From) && MailAddress.TryCreate(_options.From, out var parsedFrom))
            {
                senderName = string.IsNullOrWhiteSpace(parsedFrom.DisplayName) ? null : parsedFrom.DisplayName;
            }

            var payload = new
            {
                secret = _options.GoogleScriptSecret,
                to = email,
                subject,
                htmlBody = htmlMessage,
                senderName
            };

            using var response = await _httpClient.PostAsJsonAsync(_options.GoogleScriptWebhookUrl, payload);
            var body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Błąd HTTP podczas wywołania Google Script ({(int)response.StatusCode}): {body}");
            }

            try
            {
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("ok", out var okProp) || !okProp.GetBoolean())
                {
                    var error = doc.RootElement.TryGetProperty("error", out var errProp)
                        ? errProp.GetString()
                        : body;
                    throw new InvalidOperationException($"Google Script zwrócił błąd wysyłki e-maila: {error}");
                }
            }
            catch (JsonException)
            {
                throw new InvalidOperationException(
                    "Google Script zwrócił niepoprawną odpowiedź (sprawdź, czy wdrożenie ma dostęp ustawiony na 'Anyone' / 'Każdy').");
            }
        }

        private async Task SendViaSmtpAsync(string email, string subject, string htmlMessage)
        {
            if (string.IsNullOrWhiteSpace(_options.From) || string.IsNullOrWhiteSpace(_options.SmtpServer))
            {
                throw new InvalidOperationException("Brak poprawnej konfiguracji SMTP (EmailConfiguration:From / SmtpServer) ani GoogleScriptWebhookUrl.");
            }

            using var mailMessage = new MailMessage(_options.From, email)
            {
                Subject = subject,
                Body = htmlMessage,
                IsBodyHtml = true
            };

            using var smtp = new SmtpClient(_options.SmtpServer, _options.Port)
            {
                EnableSsl = _options.EnableSsl,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(_options.Username, _options.Password),
                Timeout = 15_000
            };

            await smtp.SendMailAsync(mailMessage);
        }
    }
}
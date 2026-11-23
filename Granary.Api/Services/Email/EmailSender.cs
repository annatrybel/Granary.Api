using System.Net;
using System.Net.Mail;
using Granary.Api.Models.Settings;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Options;

namespace Granary.Api.Services.Email
{
    public class EmailSender : IEmailSender
    {
        private readonly EmailOptions _options;

        public EmailSender(IOptions<EmailOptions> options)
        {
            _options = options.Value;
        }

        public async Task SendEmailAsync(string email, string subject, string htmlMessage)
        {
            if (string.IsNullOrWhiteSpace(_options.From) || string.IsNullOrWhiteSpace(_options.SmtpServer))
            {
                throw new InvalidOperationException("Brak poprawnej konfiguracji SMTP (EmailConfiguration:From / SmtpServer).");
            }

            using var mailMessage = new MailMessage(_options.From, email);
            mailMessage.Subject = subject;
            mailMessage.Body = htmlMessage;
            mailMessage.IsBodyHtml = true;

            using var smtp = new SmtpClient(_options.SmtpServer, _options.Port);
            smtp.EnableSsl = _options.EnableSsl;
            smtp.UseDefaultCredentials = false;
            smtp.Credentials = new NetworkCredential(_options.Username, _options.Password);

            await smtp.SendMailAsync(mailMessage);
        }
    }
}
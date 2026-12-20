using Byohar.Application.Interfaces.Email;
using Byohar.Application.Models.Email;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Byohar.Infrastructure.Services.Email;

public class EmailSender : IEmailSender
{
    private readonly EmailSettings _emailSettings;
    private readonly ILogger<EmailSender> _log;

    public EmailSender(IOptions<EmailSettings> emailSettings, ILogger<EmailSender> log)
    {
        _emailSettings = emailSettings.Value;
        _log = log;
    }

    public void SendEmail(EmailMessage email)
    {
        Task.Run(async () =>
        {
            using (var client = new MailKit.Net.Smtp.SmtpClient())
            {
                try
                {
                    // Connect to the SMTP server
                    await client.ConnectAsync(_emailSettings.SmtpServer, _emailSettings.SmtpPort, SecureSocketOptions.StartTls);

                    // Authenticate with the server
                    await client.AuthenticateAsync(_emailSettings.SmtpUsername, _emailSettings.SmtpPassword);

                    // Create the email message
                    var message = new MimeMessage();
                    message.From.Add(new MailboxAddress(_emailSettings.FromName, _emailSettings.FromAddress));
                    message.To.Add(MailboxAddress.Parse(email.To));
                    message.Subject = email.Subject;

                    var bodyBuilder = new BodyBuilder
                    {
                        HtmlBody = email.Body
                    };
                    message.Body = bodyBuilder.ToMessageBody();

                    // Send the email asynchronously
                    await client.SendAsync(message);
                }
                catch (Exception ex)
                {
                    // Sent in the background: without this a failure would vanish.
                    _log.LogError(ex, "Email \"{Subject}\" could not be sent", email.Subject);
                }
                finally
                {
                    // Ensure the client is always disconnected
                    if (client.IsConnected) await client.DisconnectAsync(true);
                }
            }
        });
    }
}
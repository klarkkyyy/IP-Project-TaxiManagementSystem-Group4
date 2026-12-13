using System.Net;
using System.Net.Mail;

namespace LARGA.Dispatch.Services;

/// <summary>
/// Integration 5 - Email through SMTP (Gmail by default). Settings live in the "Email" section of
/// appsettings.Local.json (see appsettings.Local.json.example). With no settings it only logs the
/// message, so the app still works without email set up.
/// </summary>
public class EmailService(IConfiguration config, ILogger<EmailService> logger)
{
    /// <summary>Returns a short status message that the UI can show to the dispatcher.</summary>
    public async Task<string> SendAsync(string to, EmailContent email)
    {
        string subject = email.Subject;
        string body = email.Text;

        string? username = config["Email:Username"];
        string? password = config["Email:Password"];

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogInformation("Email not sent (SMTP not configured) to {To}: {Subject}\n{Body}", to, subject, body);
            return $"Email to {to} was logged only (SMTP not configured).";
        }

        try
        {
            using SmtpClient client = new(config["Email:Host"] ?? "smtp.gmail.com", config.GetValue("Email:Port", 587))
            {
                EnableSsl = true,
                Credentials = new NetworkCredential(username, password)
            };
            using MailMessage message = new(new MailAddress(username, "LARGA Dispatch"), new MailAddress(to))
            {
                Subject = subject,
                Body = body // plain-text version for mail apps that do not show HTML
            };
            // HTML version; mail apps that can show it pick it over the plain text.
            message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
                email.Html, System.Text.Encoding.UTF8, "text/html"));
            message.BodyEncoding = System.Text.Encoding.UTF8;
            message.SubjectEncoding = System.Text.Encoding.UTF8;
            // Some hosts block the SMTP port, which would otherwise leave the booking waiting for minutes.
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
            await client.SendMailAsync(message, timeout.Token);
            return $"Email sent to {to}.";
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Email to {To} timed out", to);
            return $"Email to {to} failed: the mail server did not respond.";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Email to {To} failed", to);
            return $"Email to {to} failed: {ex.Message}";
        }
    }
}

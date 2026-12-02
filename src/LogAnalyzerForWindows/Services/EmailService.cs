using Microsoft.Extensions.Logging;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Mail;

namespace LogAnalyzerForWindows.Services;

internal sealed partial class EmailService(ISettingsService settingsService, ILogger<EmailService> logger) : IEmailService
{

    public async Task SendEmailAsync(
        string recipientName,
        string recipientEmail,
        string subject,
        string body,
        string attachmentPath,
        CancellationToken cancellationToken = default)
    {
        var smtp = settingsService.GetSmtpSettings();

        if (!settingsService.IsSmtpConfigured())
        {
            LogSmtpNotConfigured(logger);
            throw new InvalidOperationException(
                "Email service is not configured. Please configure SMTP settings in Settings.");
        }

        try
        {
            var emailSender = new EmailSender(
                smtp.Server,
                smtp.Port,
                smtp.FromEmail,
                smtp.FromName,
                smtp.Password,
                smtp.UseTls);

            await emailSender
                .SendEmailAsync(recipientName, recipientEmail, subject, body, attachmentPath, cancellationToken)
                .ConfigureAwait(false);
            LogEmailSent(logger);
        }
        catch (InvalidOperationException ex)
        {
            LogEmailFailed(logger, ex);
            throw;
        }
        catch (IOException ex)
        {
            LogEmailFailed(logger, ex);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot send email: SMTP is not configured")]
    private static partial void LogSmtpNotConfigured(ILogger logger);

    // No recipient address in the log: it is personal data.
    [LoggerMessage(Level = LogLevel.Information, Message = "Email sent")]
    private static partial void LogEmailSent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending email failed")]
    private static partial void LogEmailFailed(ILogger logger, Exception exception);
}

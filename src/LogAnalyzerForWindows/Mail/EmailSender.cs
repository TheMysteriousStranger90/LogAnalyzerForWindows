using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace LogAnalyzerForWindows.Mail;

internal sealed class EmailSender
{
    private const int ImplicitTlsPort = 465;
    private const int SmtpTimeoutMs = 30_000;

    private readonly string _smtpServer;
    private readonly int _smtpPort;
    private readonly string _fromEmail;
    private readonly string _fromName;
    private readonly string _password;
    private readonly bool _useTls;

    public EmailSender(string smtpServer, int smtpPort, string fromEmail, string fromName, string password, bool useTls)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(smtpServer);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        if (smtpPort <= 0 || smtpPort > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(smtpPort), "SMTP port must be between 1 and 65535.");
        }

        _smtpServer = smtpServer;
        _smtpPort = smtpPort;
        _fromEmail = fromEmail;
        _fromName = string.IsNullOrWhiteSpace(fromName) ? fromEmail : fromName;
        _password = password;
        _useTls = useTls;
    }

    /// <summary>
    /// Port 465 uses implicit TLS (SSL on connect). Other ports with "Use TLS" require STARTTLS;
    /// without it the connection is upgraded to TLS only if the server offers it.
    /// </summary>
    internal static SecureSocketOptions GetSecureSocketOptions(int port, bool useTls) =>
        (port, useTls) switch
        {
            (ImplicitTlsPort, _) => SecureSocketOptions.SslOnConnect,
            (_, true) => SecureSocketOptions.StartTls,
            _ => SecureSocketOptions.StartTlsWhenAvailable
        };

    public async Task SendEmailAsync(
        string recipientName,
        string recipientEmail,
        string subject,
        string body,
        string? attachmentPath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientEmail);

        using var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_fromName, _fromEmail));
        message.To.Add(new MailboxAddress(
            string.IsNullOrWhiteSpace(recipientName) ? recipientEmail : recipientName,
            recipientEmail));
        message.Subject = string.IsNullOrWhiteSpace(subject) ? "Log Report" : subject;

        var builder = new BodyBuilder
        {
            TextBody = body ?? string.Empty
        };

        if (!string.IsNullOrWhiteSpace(attachmentPath) && File.Exists(attachmentPath))
        {
            try
            {
                await builder.Attachments.AddAsync(attachmentPath, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                throw new IOException($"Failed to attach file: {attachmentPath}", ex);
            }
        }

        message.Body = builder.ToMessageBody();

        using var client = new SmtpClient();
        client.Timeout = SmtpTimeoutMs;

        var secureSocketOptions = GetSecureSocketOptions(_smtpPort, _useTls);

        try
        {
            await client.ConnectAsync(_smtpServer, _smtpPort, secureSocketOptions, cancellationToken)
                .ConfigureAwait(false);

            await client.AuthenticateAsync(_fromEmail, _password, cancellationToken)
                .ConfigureAwait(false);

            await client.SendAsync(message, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthenticationException ex)
        {
            throw new InvalidOperationException("SMTP authentication failed. Check the email address and password.", ex);
        }
        catch (SslHandshakeException ex)
        {
            throw new InvalidOperationException(
                $"Secure connection to {_smtpServer}:{_smtpPort} failed ({secureSocketOptions}). " +
                "Check the port and the 'Use TLS' setting: port 465 uses SSL, ports 587/25 use STARTTLS.",
                ex);
        }
        catch (SmtpCommandException ex)
        {
            throw new InvalidOperationException($"SMTP server rejected the request ({ex.StatusCode}): {ex.Message}", ex);
        }
        catch (SmtpProtocolException ex)
        {
            throw new IOException($"SMTP protocol error: {ex.Message}", ex);
        }
        catch (SocketException ex)
        {
            throw new IOException($"Cannot connect to SMTP server {_smtpServer}:{_smtpPort}: {ex.Message}", ex);
        }
        catch (ServiceNotConnectedException ex)
        {
            throw new IOException($"Connection to SMTP server {_smtpServer}:{_smtpPort} was lost.", ex);
        }
        catch (TimeoutException ex)
        {
            throw new IOException($"SMTP server {_smtpServer}:{_smtpPort} did not respond in time.", ex);
        }
        finally
        {
            if (client.IsConnected)
            {
                await client.DisconnectAsync(true, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}

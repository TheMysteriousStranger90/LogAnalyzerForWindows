using LogAnalyzerForWindows.Mail;
using MailKit.Security;

namespace LogAnalyzerForWindows.Tests.Mail;

public sealed class EmailSenderTests
{
    [Theory]
    [InlineData(465, true, SecureSocketOptions.SslOnConnect)]
    [InlineData(465, false, SecureSocketOptions.SslOnConnect)]
    [InlineData(587, true, SecureSocketOptions.StartTls)]
    [InlineData(25, true, SecureSocketOptions.StartTls)]
    [InlineData(587, false, SecureSocketOptions.StartTlsWhenAvailable)]
    public void GetSecureSocketOptions_PortAndTlsSetting_ChoosesConnectionSecurity(
        int port, bool useTls, SecureSocketOptions expected)
    {
        // Act
        var options = EmailSender.GetSecureSocketOptions(port, useTls);

        // Assert
        Assert.Equal(expected, options);
    }
}

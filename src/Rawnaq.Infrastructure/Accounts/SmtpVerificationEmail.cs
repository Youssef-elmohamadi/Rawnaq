using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Configuration;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class SmtpVerificationEmail(IConfiguration configuration) : IEmailService
{
    private readonly string? host = configuration["Smtp:Host"];
    private readonly string? username = configuration["Smtp:Username"];
    private readonly string? password = configuration["Smtp:Password"];
    private readonly int port = configuration.GetValue<int>("Smtp:Port", 587);
    private readonly MailAddress? sender = MailAddress.TryCreate(configuration["Smtp:From"], out var address) ? address : null;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(username) &&
        !string.IsNullOrEmpty(password) && sender is not null && port is > 0 and <= 65535 && port != 465;

    public async Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken)
    {
        if (!IsAvailable || !MailAddress.TryCreate(message.Address, out var recipient))
            return false;

        var (subject, body) = VerificationEmailContent.Create(message);
        using var email = new MailMessage(sender!, recipient)
        {
            Subject = subject,
            SubjectEncoding = Encoding.UTF8,
            Body = body + (message.ConfirmationLink is { } link ? "\n\n" + link.AbsoluteUri : ""),
            BodyEncoding = Encoding.UTF8
        };
        using var transport = new SmtpClient(host!, port)
        {
            EnableSsl = true,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(username, password)
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            await transport.SendMailAsync(email, deadline.Token);
            return true;
        }
        catch (SmtpException) { return false; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }
}

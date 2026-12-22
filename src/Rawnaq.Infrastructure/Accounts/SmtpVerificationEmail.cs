using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class SmtpVerificationEmail(IConfiguration configuration, ILogger<SmtpVerificationEmail> logger) : IEmailService
{
    private readonly string? host = configuration["Smtp:Host"];
    private readonly string? username = configuration["Smtp:Username"];
    private readonly string? password = configuration["Smtp:Password"];
    private readonly int port = configuration["Smtp:Port"] is { } value
        ? int.TryParse(value, out var parsed) ? parsed : 0
        : 587;
    private readonly MailAddress? sender = MailAddress.TryCreate(configuration["Smtp:From"], out var address) ? address : null;

    public bool IsAvailable => Uri.CheckHostName(host) != UriHostNameType.Unknown && !string.IsNullOrWhiteSpace(username) &&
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
        email.AlternateViews.Add(VerificationEmailContent.Html(message, subject, body));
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
        catch (SmtpException error)
        {
            logger.LogWarning("Rawnaq SMTP-DELIVERY: SMTP returned {StatusCode}. Check the STARTTLS endpoint, account credentials and sender authorization.",
                error.StatusCode);
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Rawnaq SMTP-TIMEOUT: SMTP delivery timed out. Check outbound connectivity to the STARTTLS endpoint.");
            return false;
        }
    }
}

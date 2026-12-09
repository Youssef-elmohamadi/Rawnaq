using Microsoft.Extensions.Hosting;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class LocalVerificationEmail(IHostEnvironment environment) : IEmailService
{
    public bool IsAvailable => environment.IsDevelopment() || environment.IsEnvironment("Testing");

    public async Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken)
    {
        if (!IsAvailable)
            return false;

        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rawnaq", "VerificationMail");
            Directory.CreateDirectory(directory);
            var (subject, body) = VerificationEmailContent.Create(message);
            var content = $"{message.Address}\n{subject}\n{body}\n{message.ConfirmationLink?.AbsoluteUri}";
            var pickupName = message.DeliveryKey is { Length: 64 } key && key.All(Uri.IsHexDigit)
                ? $"invitation-{key}.txt" : $"{Guid.NewGuid():N}.txt";
            var destination = Path.Combine(directory, pickupName);
            if (File.Exists(destination))
                return true;
            var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllTextAsync(temporary, content, cancellationToken);
                try { File.Move(temporary, destination); }
                catch (IOException) when (File.Exists(destination)) { }
            }
            finally { File.Delete(temporary); }
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}

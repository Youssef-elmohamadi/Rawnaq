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
            var arabic = message.Locale == "ar";
            var subject = arabic ? "تأكيد بريد رونق" : "Confirm your Rawnaq email";
            var body = arabic ? "افتح الرابط لتأكيد بريدك. صلاحيته 24 ساعة." :
                "Open the link to confirm your email. It expires in 24 hours.";
            if (message.Kind == AccountEmailKind.PasswordRecovery)
            {
                subject = arabic ? "استرداد كلمة مرور رونق" : "Reset your Rawnaq password";
                body = arabic ? "رابط الاسترداد صالح لمدة 30 دقيقة." : "The recovery link is valid for 30 minutes.";
            }
            else if (message.Kind == AccountEmailKind.PasswordChanged)
            {
                subject = arabic ? "تنبيه أمني من رونق" : "Rawnaq security notice";
                body = arabic ? "تم تغيير كلمة مرور حسابك." : "Your account password has changed.";
            }
            if (message.Kind == AccountEmailKind.PlatformBootstrap)
            {
                subject = "Confirm your Rawnaq platform account";
                body = $"Your five-minute confirmation code is {message.VerificationCode}.";
            }
            await File.WriteAllTextAsync(Path.Combine(directory, $"{Guid.NewGuid():N}.txt"),
                $"{message.Address}\n{subject}\n{body}\n{message.ConfirmationLink?.AbsoluteUri}", cancellationToken);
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

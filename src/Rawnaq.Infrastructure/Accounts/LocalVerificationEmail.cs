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
            if (message.Kind == AccountEmailKind.MerchantInvitation)
            {
                subject = arabic ? "دعوة للانضمام إلى فريق في رونق" : "Invitation to a Rawnaq team";
                body = arabic ? "افتح الرابط لقبول الدعوة خلال 48 ساعة." : "Open the link to accept the invitation within 48 hours.";
            }
            if (message.Kind == AccountEmailKind.EmailChange)
            {
                subject = arabic ? "تأكيد تغيير بريد رونق" : "Confirm your new Rawnaq email";
                body = arabic ? "افتح الرابط لتأكيد بريدك الجديد خلال 24 ساعة." : "Confirm your new address within 24 hours.";
            }
            if (message.Kind == AccountEmailKind.EmailChanged)
            {
                subject = arabic ? "تنبيه أمني من رونق" : "Rawnaq security notice";
                body = arabic ? "تغيّر بريد حسابك. تواصل مع الدعم إذا لم تطلب هذا التغيير." :
                    "Your account email has changed. Contact support if you did not request this change.";
            }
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

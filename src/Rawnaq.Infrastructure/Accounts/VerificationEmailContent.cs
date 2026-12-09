using Rawnaq.Application.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal static class VerificationEmailContent
{
    internal static (string Subject, string Body) Create(VerificationEmail message)
    {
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
        return (subject, body);
    }
}

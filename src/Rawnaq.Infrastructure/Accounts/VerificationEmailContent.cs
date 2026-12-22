using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using Rawnaq.Application.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

internal static class VerificationEmailContent
{
    internal static (string Subject, string Body) Create(VerificationEmail message)
    {
        var ar = message.Locale == "ar";
        return message.Kind switch
        {
            AccountEmailKind.Verification => ar
                ? ("أكّد بريدك الإلكتروني في رونق", "بقيت خطوة واحدة لفتح حسابك. أكّد عنوان بريدك خلال 24 ساعة، ثم سجّل الدخول.")
                : ("Confirm your email for Rawnaq", "Your account is almost ready. Confirm this email address within 24 hours, then sign in."),
            AccountEmailKind.PasswordRecovery => ar
                ? ("إعادة تعيين كلمة مرور رونق", "اختر كلمة مرور جديدة خلال 30 دقيقة. إذا لم تطلب ذلك، تجاهل الرسالة وستبقى كلمة مرورك كما هي.")
                : ("Reset your Rawnaq password", "Choose a new password within 30 minutes. If you didn’t request this, you can ignore this email. Your password will stay the same."),
            AccountEmailKind.MerchantInvitation => ar
                ? ("دعوة للانضمام إلى فريق على رونق", "راجع الدعوة خلال 48 ساعة. استخدم عنوان البريد الذي استلمت عليه هذه الرسالة لقبولها.")
                : ("You’re invited to a team on Rawnaq", "Review your invitation within 48 hours. Accept it using the email address that received this message."),
            AccountEmailKind.EmailChange => ar
                ? ("أكّد عنوان بريدك الجديد في رونق", "لتحديث عنوان تسجيل الدخول، أكّد بريدك الجديد خلال 24 ساعة. سيبقى بريدك الحالي معتمدًا حتى التأكيد.")
                : ("Confirm your new Rawnaq email address", "Confirm this address within 24 hours to update your sign-in email. Your current address stays active until you confirm."),
            AccountEmailKind.PasswordChanged => ar
                ? ("تغيّرت كلمة مرور حسابك في رونق", "تم تغيير كلمة مرورك. إذا لم تُجرِ هذا التغيير، افتح رونق واطلب إعادة تعيين كلمة المرور فورًا.")
                : ("Your Rawnaq password has changed", "Your password was changed. If this wasn’t you, open Rawnaq and request a password reset immediately."),
            AccountEmailKind.EmailChanged => ar
                ? ("تغيّر بريد تسجيل الدخول في رونق", "تم تأكيد عنوان بريد جديد لحسابك. إذا لم تطلب هذا التغيير، تواصل مع فريق الدعم فورًا.")
                : ("Your Rawnaq sign-in email has changed", "A new email address was confirmed for your account. If you didn’t request this change, contact support immediately."),
            AccountEmailKind.PlatformBootstrap => ar
                ? ("رمز تأكيد حساب إدارة رونق", $"أدخل الرمز {message.VerificationCode} خلال خمس دقائق لإكمال التحقق من بريدك. لا تشاركه مع أي شخص.")
                : ("Confirm your Rawnaq staff account", $"Enter the code {message.VerificationCode} within five minutes to verify your email. Keep this code private."),
            AccountEmailKind.ProcessingRetentionNotice => ar
                ? ("قرب انتهاء مدة الاحتفاظ بنتائج المشروع في رونق", message.RetentionDays == 7
                    ? "تبقّت سبعة أيام على حذف الصور المعالجة. سجّل الدخول لحفظ النتائج التي تحتاج إليها."
                    : "تبقّت 24 ساعة على حذف الصور المعالجة. سجّل الدخول لحفظ النتائج التي تحتاج إليها.")
                : ("Rawnaq project results will expire soon", message.RetentionDays == 7
                    ? "Your processed images are scheduled for removal in seven days. Sign in to save any results you need."
                    : "Your processed images are scheduled for removal in 24 hours. Sign in to save any results you need."),
            _ => throw new ArgumentOutOfRangeException(nameof(message))
        };
    }

    internal static AlternateView Html(VerificationEmail message, string subject, string body)
    {
        var ar = message.Locale == "ar";
        var brand = ar ? "رونق" : "Rawnaq";
        var action = message.Kind switch
        {
            AccountEmailKind.PasswordRecovery => ar ? "تعيين كلمة مرور جديدة" : "Choose a new password",
            AccountEmailKind.MerchantInvitation => ar ? "مراجعة الدعوة" : "Review invitation",
            AccountEmailKind.EmailChange => ar ? "تأكيد البريد الجديد" : "Confirm new address",
            _ => ar ? "تأكيد بريدي الإلكتروني" : "Confirm my email"
        };
        var linkBlock = "";
        if (message.ConfirmationLink is { } link)
        {
            var url = WebUtility.HtmlEncode(link.AbsoluteUri);
            var fallback = ar ? "يمكنك أيضًا نسخ الرابط وفتحه في متصفحك." : "You can also copy this link into your browser.";
            linkBlock = $"""
                <p style="margin:28px 0"><a href="{url}" style="display:inline-block;background:#1246a8;color:#fff;padding:12px 22px;border-radius:8px;text-decoration:none;font-weight:bold">{action}</a></p>
                <p style="font-size:13px">{fallback}</p>
                <p dir="ltr" style="font-size:12px;word-break:break-all"><a href="{url}">{url}</a></p>
                """;
        }
        var html = $"""
            <!doctype html><html lang="{(ar ? "ar" : "en")}" dir="{(ar ? "rtl" : "ltr")}">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>{WebUtility.HtmlEncode(subject)}</title></head>
            <body style="margin:0;background:#f1f4f9;color:#182642;font:16px/1.65 Arial,sans-serif">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center" style="padding:24px 12px">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background:white;border-top:4px solid #1246a8">
            <tr><td align="{(ar ? "right" : "left")}" style="padding:28px">
            <img src="cid:rawnaq-brand" alt="" width="40" height="40" style="vertical-align:middle"> <strong>{brand}</strong>
            <h1 style="font-size:23px;line-height:1.4;margin:24px 0 12px">{WebUtility.HtmlEncode(subject)}</h1>
            <p>{WebUtility.HtmlEncode(body)}</p>{linkBlock}
            </td></tr><tr><td style="border-top:1px solid #dce2ec;padding:16px 28px;color:#475569;font-size:13px">
            {brand} · {(ar ? "منتجاتك برونق جديد" : "Give your products a new shine")}
            </td></tr></table></td></tr></table></body></html>
            """;
        var view = AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, MediaTypeNames.Text.Html);
        var logo = typeof(VerificationEmailContent).Assembly.GetManifestResourceStream("Rawnaq.Mail.Brand")!;
        view.LinkedResources.Add(new LinkedResource(logo, "image/png") { ContentId = "rawnaq-brand" });
        return view;
    }
}

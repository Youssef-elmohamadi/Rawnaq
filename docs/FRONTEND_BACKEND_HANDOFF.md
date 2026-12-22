# Frontend–Backend Handoff (`docs/FRONTEND_BACKEND_HANDOFF.md`)

## 1. Responsive Email Templates (`src/Rawnaq.Web/EmailTemplates/`)
Four responsive, RTL/LTR and Light/Dark-mode compatible HTML email templates have been created for Codex to integrate into `VerificationEmailContent.cs` / `SmtpVerificationEmail.cs` (and future retention/deletion notifications):

- `src/Rawnaq.Web/EmailTemplates/email-confirmation.html`
- `src/Rawnaq.Web/EmailTemplates/password-recovery.html`
- `src/Rawnaq.Web/EmailTemplates/team-invitation.html`
- `src/Rawnaq.Web/EmailTemplates/deletion-notice.html`

### Shared Placeholders
- `{{lang}}` (`ar` | `en`)
- `{{direction}}` (`rtl` | `ltr`)
- `{{subject}}`, `{{badgeLabel}}`, `{{headline}}`, `{{bodyText}}`, `{{ctaLabel}}`, `{{actionUrl}}`, `{{footerText}}`
- Template-specific: `{{expiryLabel}}` + `{{fallbackLabel}}` (`email-confirmation.html`), `{{securityNotice}}` (`password-recovery.html`), `{{teamName}}` + `{{roleName}}` (`team-invitation.html`), `{{deletionDeadlineNotice}}` (`deletion-notice.html`).


## Customer journey integration
- SMTP now renders all seven implemented message types through one bilingual, inline-styled email layout with the original brand icon and a plain-text alternative. The HTML files above remain design sources. Deletion notices require an actual delivery event before integration.
- Account entry resolves the authenticated user’s permissions and workspace memberships on a fresh request after sign-in or MFA. Authorization remains on each destination. Workspace links retain the workspace in the route for independent tabs.
- Owner acceptance remains pending for published Staging navigation, RTL and LTR on mobile and desktop, theme continuity, keyboard and screen-reader use, expired links, account holds, and actual Gmail/Outlook rendering. No new hosting variables or schema changes are required for these changes.

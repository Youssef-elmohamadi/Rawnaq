# Rawnaq — Frontend design direction

Antigravity owns the frontend design. Preserve the Rawnaq / رونق name, the original approved logo and the slogan «منتجاتك برونق جديد». The existing frontend and [UI-R1.2 captures](design-references/ui-r1.2/README.md) are optional references. Earlier prescribed layouts, palettes, fonts, spacing, component treatments and motion patterns are superseded.

Antigravity may redesign shared components, layouts, navigation, visual hierarchy and design tokens. Review each page individually. Extract shared patterns from successful, reviewed pages when reuse proves worthwhile. Existing code remains available wherever current pages depend on it.

Preserve the approved frontend stack, functional contracts and server-side security. Support Arabic RTL and English LTR, saved Light/Dark/System preferences, responsive use, keyboard and screen-reader access, contrast, visible focus and reduced motion. Target WCAG 2.2 AA. Report actual progress and provide meaningful loading, empty, error, success, disabled and permission-denied states where applicable.

See [UI functionality](UI.md), [user journeys](UX.md), [motion behavior](ANIMATIONS.md), [responsive behavior](RESPONSIVE.md), [dashboard management UI](DASHBOARD_UI.md), and the [frontend audit report](FRONTEND_AUDIT_REPORT.md).

## Current implementation summary

- **Layout boundaries**: `_PublicLayout` (landing, error, access denied), `_AuthenticationLayout` (login, registration, recovery, MFA challenge, unauthenticated invitations), `_CustomerLayout` (all authenticated merchant pages including `Account/Billing/_ViewStart.cshtml`, `Stores/`, `Projects/`), and `_AdministrationLayout` (`Admin/_ViewStart.cshtml` for all staff pages except `/Admin/Login` and `/Admin/Challenge`).
- **Themes & direction**: Persisted `light`, `dark`, and `system` modes via `_ThemeControl.cshtml`; Arabic RTL (`dir="rtl"`) and English LTR (`dir="ltr"`) preserved across logo links, navigation, forms, and redirects.
- **Typography & icons**: Self-hosted Cairo (Arabic & Latin weights 400–800) and Lucide static SVG icons copied via `src/Rawnaq.Web/Frontend/copy-assets.mjs`.
- **Stylesheets**: Shared tokens in `Frontend/site.css` (semantic status background/text/solid tokens for Light/Dark/System), public landing in `Frontend/landing.css`, and dashboard modules in `wwwroot/css/dashboard.css`, `workspaces.css`, `records.css`, `stores.css`, `projects.css`, `billing.css`, and `journeys.css`.
- **CSP discipline**: Zero inline `style=` attributes or inline scripts in Razor views (`style-src 'self'`, `script-src 'self'`).

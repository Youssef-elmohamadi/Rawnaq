# Rawnaq — Frontend & UI/UX Ownership (`GEMINI.md`)

This document defines the Frontend & UI/UX ownership boundaries and collaboration protocol alongside `AGENTS.md` (which remains authoritative for the overall project).

## 1. Ownership Scope
- **Creative ownership**: Antigravity owns the frontend and may redesign typography, palettes, layouts, components, navigation, visual hierarchy, motion and tokens. Preserve the Rawnaq / رونق name, original approved logo and slogan «منتجاتك برونق جديد».
- **Page-led design**: Treat previous concepts and specifications as optional visual references. Review pages individually and extract shared patterns gradually from successful work. Keep existing styles and components available while pages depend on them.
- **Razor Views & Layouts**: `src/Rawnaq.Web/Pages/**/*.cshtml`, `Shared/`, `Shared/Components/`, and client-side scripts in `src/Rawnaq.Web/wwwroot/js/`.
- **Localization & UX**: Arabic RTL and English LTR, culture and Light/Dark/System persistence across navigation, form submissions and redirects, responsive behavior, reduced motion and WCAG 2.2 AA accessibility.
- **Owner review**: Deliver complete customer journeys directly on the current branch. The owner reviews Arabic/English, mobile/desktop, all themes and keyboard interactions in the real application. Follow the low-quota workflow in AGENTS.md and record any outstanding acceptance checks.

## 2. Boundaries (Backend Owned by Codex)
Do **not** modify without explicit coordination:
- `src/Rawnaq.Domain/**`
- `src/Rawnaq.Application/**`
- `src/Rawnaq.Infrastructure/**`
- Database schema, EF Core migrations, authentication/authorization policies, business logic, API contracts, hosting/secrets.
- Razor `PageModel` C# logic, service contracts, model binding, server validation, and CSRF protection must be preserved.

If a backend change is required to support a frontend/UX improvement, document it in `docs/FRONTEND_BACKEND_HANDOFF.md`.

## 3. Git & Branching
- Active frontend redesign branch: `feature/frontend-redesign`.
- Preserve any pre-existing uncommitted work outside the frontend scope.
- Do not merge or push to `master` without explicit owner approval.

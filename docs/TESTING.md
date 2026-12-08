# Rawnaq — Testing and Quality Assurance
Version 1.0 | MVP | Release acceptance specification

## 1. Scope and authority
Follow REQUIREMENTS-v0.3.md, DATABASE-v1.0.md, ARCHITECTURE.md, ADMIN_PANEL.md, UI.md, UX.md, DESIGN_SYSTEM.md, RESPONSIVE.md, ANIMATIONS.md and IMPLEMENTATION_PLAN.md. AGENTS.md governs coding approval. This is a test plan, not evidence of executed tests.

## 2. Test strategy
- Unit tests: domain invariants, application validation, pricing, quality scoring, state transitions and adapter mappings.
- Integration tests: disposable real MySQL, EF migrations, constraints, transactions, concurrency, Identity, authorization, Local Storage and authorized R2 integration, Hangfire jobs and outbox. Do not substitute an in-memory database for relational integrity tests.
- Architecture tests: inward dependencies, module boundaries, no direct persistence in Razor handlers.
- End-to-end tests: browser workflows, Arabic/English, desktop/tablet/mobile, light/dark/system, keyboard and reduced motion. Choose compatible test tooling with owner approval where new dependencies are needed.
- Use deterministic provider fakes by default; real provider calls only with approved credentials, quotas and commercial terms. Never use production customer data.

## 3. Mandatory validation and localized error contract
Every form, handler, API, upload and administrative action must validate server-side; client-side validation provides immediate feedback but is never authoritative. Maintain shared rules or parity tests. Validate required fields, whitespace, lengths, types, ranges, Unicode, Arabic/English input, numeric/date formats, cross-field rules, duplicates, ownership, state transitions and file limits. Reject forged requests even with JavaScript disabled.

Use stable error codes and localized resource keys, not hard-coded messages or raw exceptions. Every user-facing validation, business, authentication, upload, processing, export, payment and network error must have reviewed Arabic and English text. Test resource completeness, placeholders, pluralization, RTL/LTR, fallback behavior and language switching. No missing keys, mixed-language messages or untranslated framework defaults. Avoid account enumeration and disclose only safe actionable information.

Field errors appear beside/below the relevant field; use accessible error summary for multiple errors and inline/global feedback for non-field failures. Associate errors with controls using accessible descriptions, announce dynamic errors and focus the summary or first invalid field appropriately. Preserve safe input on failure, never echo passwords, tokens or secrets. Avoid relying on color alone. Prevent duplicate submissions; restore controls after failures. Explain what went wrong and how to recover when safe; show correlation reference for unexpected errors, not stack traces or SQL details.

For each form test valid input, empty input, boundary values, invalid formats, cross-field failures, server rejection despite client bypass, duplicate/concurrent submission, timeout, retry, localization and accessible focus. Verify no unintended database writes or credit changes on rejected requests. Maintain a field/rule/error-code/locale test matrix. Require all applicable validation cases to pass in both languages before marking any screen complete.

## 4. Functional acceptance matrix
- Accounts: registration, verification, recovery, rate limits, staff mandatory MFA, optional merchant MFA, session revocation, suspension, 14-day deletion cancellation and safe deletion reconciliation.
- Tenant isolation: cross-account IDs, direct endpoints, downloads, SignalR subscriptions, composite foreign keys; staff least privilege, no self-escalation, protect last super admin, case-linked asset access and audit.
- Platform access: role and individual denial matrix, missing or pending MFA, same-session five-minute reauthentication expiry, first-admin initialization, concurrent removal/suspension, session revocation and atomic rollback when audit persistence fails.
- Merchant teams (Phase 2.5.2): multi-account membership, two-tab isolation, forbidden changes to the Owner, independent purchase and consumption grants, invitations expiring after 48 hours, cancellation, resend invalidation, concurrent one-time acceptance, matching verified email, session revocation and no additional trial or wallet.
- Catalog: flexible Excel/CSV mapping, Arabic text, malformed files, image association ambiguity, original preservation, duplicate SKU handling, permitted URL crawling and SSRF defense.
- Processing: automatic/custom settings, verified measurements, fidelity to original product, bilingual descriptions without invented facts, explainable quality score, selective regeneration, pause/resume, actual progress, retry and restart recovery.
- Credits: eligible-account trial of three products, three original images per product and nine total, with boundary and concurrent tests, deduplication, verified eligibility, trial-entry rate limits and release after technical failures. Verify non-expiring balances, first successful regeneration per asset free, subsequent successful regenerations charged, settlement/release, idempotency, and ledger reconciliation. Change rates after confirmation and verify the accepted price for both execution and retry.
- Payments: manual evidence access, reference uniqueness per method/provider, authorized Finance approval triggering exactly one automatic grant under races, Super Admin-only independent adjustments, compensating entries, audit and versioned prices; coupon validity, limits, non-stacking and nonnegative payable amount.
- Providers: capabilities, approved routing, quotas, circuit breaker, ambiguous outcomes, usage/cost reporting, no unauthorized paid fallback; no secrets in logs.
- Review/export: merchant approval, immutable snapshots, partial eligible subset, free re-export, identifiers preserved, formula injection protection. Verify manual upload, independent image downloads, correct platform/template version tracking and results. Per Salla, Zid and Shopify, test official template required fields, languages, variants, image URL lifetime, creation and updates in authorized test stores before launch.
- Support: private attachments, authorized real-time messages, internal notes hidden from merchant views, exports and events, assignment/status history with actor and timestamp, reconnect and notifications.
- Retention: default 30 days after processing ends, configurable only by Super Admin and audited. Exercise Hangfire notices seven days and 24 hours before deletion, duplicate/retry handling, active-project protection including concurrent processing, tenant-authorized downloads and preservation of project/financial records subject to privacy and deletion policy.
- Content: bilingual articles, localized slugs, draft privacy, scheduled publication, sanitized rich text, SEO and sitemap.
- Notifications: outbox retry, duplicate prevention, batch email aggregation, preferences, quota deferral and in-app fallback.
- Admin: role-specific permissions, redacted audit, report reconciliation, distinguish receipts/credits/provider estimates and currencies.

## 5. Security, accessibility and resilience
Test CSRF, XSS, injection, malicious uploads, SSRF including redirects and DNS rebinding, unauthorized object access, secret leakage, session fixation/revocation and rate limiting. Use safe test environments. Check WCAG 2.2 AA target: keyboard navigation, focus, labels, contrast, error announcements, zoom and reduced motion; manual checks supplement automation. Verify responsive tables and no lost core functions. Test worker crash, lease expiry, concurrent claims, provider timeout, storage failure, database interruption and outbox recovery. Backups every 24 hours, seven-day retention, separate encrypted storage; demonstrate isolated restoration including assets and deletion replay. Benchmark representative workloads and set limits/recovery targets before launch; do not invent performance thresholds.

## 6. Execution and evidence
For each approved task run relevant build and tests (dotnet build / dotnet test once solution exists), record commands, environment, commit or revision, pass/fail/skip counts, failures and evidence. Use CI gates once configured; test migrations on disposable MySQL. Keep fixtures synthetic, repeatable and free of secrets. Regression tests accompany fixes. Maintain traceability from requirements to test IDs, locale, expected result and actual result. Never weaken tests or claim unexecuted tests passed.

## 7. Release gates
All mandatory acceptance cases and bilingual validation checks pass; no unresolved critical/high security or data-integrity defects; no known blocking accessibility or functional defects. Lower-severity exceptions require documented owner approval, impact and remediation plan. Real template compatibility for Salla, Zid and Shopify, provider commercial/privacy terms, pricing, refund/legal policies, hosting, limits and restore evidence must be resolved before launch. No paid calls, production migrations or deployment without explicit authorization. No claim of 100% defect-free software; the goal is complete coverage of specified acceptance cases and verified results.

## 8. Delegated decisions and limitations
Test matrix, severity gates, localized error-code contract and evidence format are delegated defaults. Exact test framework versions and performance targets remain implementation decisions subject to compatibility and approval. No tests have been executed by this document. AGENTS.md and IMPLEMENTATION_PLAN.md reference this specification as the verification baseline.

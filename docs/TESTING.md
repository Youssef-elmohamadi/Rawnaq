# Rawnaq — Testing and Quality Assurance
Version 1.0 | MVP | Release acceptance specification

## 1. Scope and authority
Follow REQUIREMENTS-v0.3.md, DATABASE-v1.0.md, ARCHITECTURE.md, ADMIN_PANEL.md, UI.md, UX.md, DESIGN_SYSTEM.md, RESPONSIVE.md, ANIMATIONS.md and IMPLEMENTATION_PLAN.md. AGENTS.md governs coding approval. This is a test plan, not evidence of executed tests.

## 2. Test strategy
- For interactive account, workspace and billing review use the [BUG-03 QA runbook](../QA-RUNBOOK.md). Public-page tests use a database-free host with a per-host recovery queue. The navigation HTTP suite verifies protected flows, redaction and zero EF connection opens through Kestrel shutdown.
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
- Two-factor authentication (Phase 2.6): use separate runtime and DDL credentials on disposable `rawnaq_identity_test`. Verify the explicit apply, rollback and reapply cycle, local QR and manual setup, wrapped legacy keys, protected seed storage, concurrency for TOTP and recovery codes, merchant disable, staff gating during enrollment and rebinding, session revocation and previous-code invalidation. Device scanning in Google Authenticator and Microsoft Authenticator is a separate manual release check.
- Account settings and deletion (Phase 2.7): use real MySQL, local email delivery and Playwright for persisted identity preferences, address confirmation, concurrent redemption, previous-address security notice, session and recovery invalidation, merchant route isolation, team departure, Owner and last Super Admin protection, independent deletion targets and their 14-day cancellation windows. Verify the hold after the deadline and preservation of identities, merchant scopes and memberships. Verify that pending tenant deletion blocks the current consumption permission and that cancellation restores it.
- The merchant team regression runs in the isolated MySQL collection. Its Playwright scenario exercises the local mailbox and account-routed team actions. The migration fixture requires an ambiguous legacy account to fail before schema changes, then checks backfill and a reversible apply/rollback/reapply cycle using clean legacy data.
- The cutover fixture verifies that a second membership and delegated consumption survive removal of the old user column. The delivery test forces a provider rejection, interrupts a subsequent send before acknowledgment, and restarts a host with the original Data Protection keys. It verifies that the expired lease is reclaimed, the local mailbox receives the same link, and the invitation and digest remain unique.
- Local mailbox files are published by an atomic rename after writing the complete message. This prevents readers of the development or test inbox from opening a partially written message.
- Catalog: flexible Excel/CSV mapping, Arabic text, malformed files, image association ambiguity, original preservation, duplicate SKU handling, permitted URL crawling and SSRF defense.
- Processing: automatic/custom settings, verified measurements, fidelity to original product, bilingual descriptions without invented facts, explainable quality score, selective regeneration, pause/resume, actual progress, retry and restart recovery.
- Credits: eligible-account trial of three products, three original images per product and nine total, with boundary and concurrent tests, deduplication, verified eligibility, trial-entry rate limits and release after technical failures. Verify non-expiring balances, first successful regeneration per asset free, subsequent successful regenerations charged, settlement/release, idempotency, and ledger reconciliation. Change rates after confirmation and verify the accepted price for both execution and retry.
- Payments: manual evidence access, reference uniqueness per method/provider, authorized Finance approval triggering exactly one automatic grant under races, Super Admin-only independent adjustments, compensating entries, audit and versioned prices; coupon validity, limits, non-stacking and nonnegative payable amount.
- Providers: capabilities, approved routing, quotas, circuit breaker, ambiguous outcomes, usage/cost reporting, no unauthorized paid fallback; no secrets in logs.
- Review/export: merchant approval, immutable snapshots, partial eligible subset, free re-export, identifiers preserved, formula injection protection. Verify manual upload, independent image downloads, correct platform/template version tracking and results. Per Salla, Zid and Shopify, test official template required fields, languages, variants, image URL lifetime, creation and updates in authorized test stores before launch.
- Catalog intake: run `ProjectCatalogTests` against disposable MySQL and MariaDB. Exercise bilingual headers, shared strings and formulas, ZIP paths, decoded image bounds, active-store ownership, reviewer/viewer restrictions, simultaneous tabs, upload retries, mapping rollback, ambiguous SKU matches, manual reassignment and repeat confirmation. Verify the prepared migration and snapshot on both providers. Owner browser acceptance covers the five steps in Arabic and English on desktop and mobile, replacement and cancellation, refresh after interruption, keyboard controls, and preserved inputs on validation errors.
- Product image preview acceptance covers bounded WebP thumbnails, original image preservation, thumbnail fallback for existing images, and denial before storage access for a foreign workspace or project. Verify in the browser that product review, product details and image management load the original on demand and return focus to the thumbnail when the preview closes.
- Project empty-state acceptance covers first-use and filtered lists, workspaces without active stores, empty uploads and worksheets, products awaiting mapping, and images awaiting assignment. Verify that clearing filters keeps the intended workspace, project and list view, and that each role sees only actions it can take.
- For project contextual actions, check that cards and table rows offer the same status-appropriate actions, that image assignment and primary selection stay scoped to the current project, and that cancelling removal leaves the record and returns keyboard focus to the action menu.
- Project confirmation acceptance covers archive and restore, file replacement and removal, catalog remapping, single and bulk removal, and final import. Verify the named record and consequences in both languages, Escape and focus restoration, retained file selection after cancellation, and rejection of replacement requests that omit confirmation.
- Resume acceptance covers saved preferences, uploads, the next unmapped catalog and product review. Open an earlier link after the project advances or is archived, and verify the current destination. Check that a foreign workspace and project combination returns no project information.
- For the simplified intake flow, verify that upload continuation appears after a file is saved, optional fields still submit from collapsed panels, duplicate spreadsheet choices are identified in place, and review offers the next action needed to confirm the import.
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
Test matrix, severity gates, localized error-code contract and evidence format are delegated defaults. Exact test framework versions and performance targets remain implementation decisions subject to compatibility and approval. AGENTS.md and IMPLEMENTATION_PLAN.md reference this specification as the verification baseline.

## 9. Phase 2.8 identity security review

The review covers the implemented Identity and Accounts features from phases 2.1 through 2.7. Its baseline is `2160cfe` with the Phase 2.8 changes. The references are [OWASP ASVS 5.0.0](https://asvs.owasp.org/downloads/) and [OWASP Top 10:2025](https://top10.owasp.org/). The results cover local controls with synthetic data. Production infrastructure has not been verified.

### Findings and residual risk

| ID | Severity | Baseline finding | Working-tree changes and evidence | Remaining verification or decision |
| --- | --- | --- | --- | --- |
| SEC-01 | High | Sensitive verification lacked common server-side limits and challenge state was local to a process. | The verification gate persists per-session failures and revokes the session that exceeds its limit. Identity counters and terminal challenge state are shared in MySQL. A challenge reaches terminal state after three rejected proofs and on successful use or explicit logout. Public password failures hold only the identity/source pair for 15 minutes after five failures. | Monitor short identity-wide throttles and shared-source effects in the production topology. |
| SEC-02 | High | Inactive memberships lacked an explicit lifecycle and personal access was coupled to team status. | The migration records `Active`, `Left` and `Removed`, preserving historical rows. Commercial routes require active membership in an active account. Personal settings and invitation acceptance remain available to eligible identities without an active scope. Browser and integration regressions cover separate accounts, departure, suspended scopes and personal settings. | Confirm the full access and permission matrix for every supported role and handler. |
| SEC-03 | High | Source-only limits and process-local state allowed cumulative attempts to depend on routing. | Application instances share independent source and identity counters in the authoritative MySQL database. Loopback Kestrel tests cover the trusted one-hop policy, direct requests without configured proxy trust and the aggregate HTTP quota across two instances. | Verify production ingress configuration, consistent clocks and MySQL availability under expected traffic. |
| SEC-04 | High | Production could start without validated key persistence and protection. Header coverage was incomplete. | Production requires persistent external key storage and a shared certificate. Startup rejects plaintext keys. Tests exercise shared certificate-protected keys across local instances, persistence across restart, CSP, security headers, antiforgery cookies and disabled preview routes. | Provision and verify the production share, access permissions, certificate rotation and previous-key recovery. Verify HTTPS enforcement at the approved edge, headers on error responses and coverage for all cookie types. |
| SEC-05 | High | The deletion hold did not prevent all sensitive tenant operations after the deadline. | Pending tenant deletion blocks consumption authorization, new and reissued invitations, acceptance and role changes. After the deadline the affected scope is status-only. The live browser suite verifies that the hold rejects new invitations, acceptance of an existing invitation and promotion. It also verifies isolation, cancellation and retained records. | Approved support contact, final data disposition, refunds, balances and retention remain release decisions. Future credit reservations need an atomic deletion check. |
| SEC-06 | Medium | Audit targets could be ambiguous across entity types and correlation conventions varied. | Audit writes use a typed target and a trace ID with request fallback. The migration backfills existing tenant actions as `Account` and identity/staff actions as `User`. The isolated migration regression checks legacy rows and rollback/reapply. | Verify log redaction across all providers, monitoring and retention. Operator-supplied audit reasons require review as free text. |
| SEC-07 | Medium | Email availability could affect the public result or response characteristics. | The occupied-address request returns the same initial response as an accepted request, with no change request or outbound message for the occupied address. Existing localization and recovery tests cover generic responses. | Repeat submissions and timing can still differ across branches. Measure responses under load and define timing and throttling acceptance with the approved mail provider. |
| SEC-08 | Medium | Team authorization could proceed without a validated session at the service boundary. Registration confirmation could race. | Merchant team authorization requires a live authenticated ticket and current user stamp. Confirmation locks the identity row. Existing tests exercise session revocation, tenant separation, concurrency in registration and one-time proof redemption. | Direct service revocation races and lock order across every account workflow remain partially sampled. |
| SEC-09 | Medium | Cookie behavior varied by flow and some text inputs lacked explicit control-character checks. | Identity and MFA cookies use host scope. Production antiforgery uses host scope, Secure, HttpOnly and SameSite. Existing confirmation and recovery cookies use Secure, HttpOnly and narrow paths. Account input paths reject control characters and Razor applies default encoding. | Full cookie and validation edge-case coverage is pending, including error responses. |
| SEC-10 | Low | Dependency, SQL privilege and production preview controls needed repeatable evidence. | NuGet and npm advisory scans reported zero findings. `SHOW GRANTS` confirmed separate DML-only runtime and schema-scoped migration accounts on disposable MySQL. The production browser checks verify the preview and development paths return 404. | Actual environment grants and TLS, recurring scans and deployment configuration still need verification. |

The review identified no Critical findings in the sampled code. The identified High findings have implementation fixes and targeted local evidence. Production ingress, TLS, certificate handling and other deployment controls still require verification in the actual environment.

### Route and data boundaries

| Area | Reviewed entry points and control |
| --- | --- |
| Public and conditional | `/`, `/AccessDenied`, `/Error`, `/Preferences`, `/health/live`, `/health/ready`; account registration, check email, resend, confirmation, login, MFA challenge, password recovery, email change confirmation and invitation acceptance; staff login and challenge. One-time proofs and antiforgery remain required for the relevant handlers. Password change requires an application session. |
| Personal and merchant | `/Account/Settings` and `/Account/Sessions` require the application session. The antiforgery-protected `/Account/Logout` handler revokes the current session when present. `/Account/TwoFactor`, including QR and setup posts, verifies a live session or scoped challenge in the service. `/Account/Scopes`, `/Account/Team/{tenantId}` and `/Account/TenantSettings/{tenantId}` require an active scope and enforce membership and permissions server-side. |
| Platform | `/Admin`, `/Admin/Staff` and `/Admin/Audit` require staff MFA and the applicable platform permission. Other staff pages default to deny, with the documented login and challenge exceptions. |
| Environment-gated | `/Development/Navigation`, `/DesignSystem` and `/Account/TestLegal` are disabled in Production. Registration requires approved documents and a public origin before it can be enabled in Production. |
| Query and browser sinks | Row locks use bound EF interpolation and the static platform guard query uses a constant command. Team queries constrain membership and scoped records by account and verify the live session. Razor uses output encoding and the application checks local redirect destinations. The error handler is the antiforgery exception and renders errors without a state-changing action. |

### OWASP coverage matrix

The matrix records evidence at the control-group level. A tested row identifies the exercised behavior. Pending items require additional evidence for the stated scope.

| ASVS 5.0.0 | Top 10:2025 | Tested or reviewed | Pending or outside this phase |
| --- | --- | --- | --- |
| V1.1–V1.3, V2.2 | A05 | Reviewed parameterized SQL, Razor encoding and account input validation. | Targeted dynamic encoding/injection verification and full validation coverage pending. V1.4 unmanaged code and V1.5 untrusted object deserialization are outside these Identity routes. |
| V2.3–V2.4, V15.4 | A06, A10 | Tested independent quotas, shared counters across instances, duplicate registration, single-use proofs, enrollment recovery and deletion holds. | Other concurrency combinations and deployment load tests pending. |
| V3.3–V3.5, V3.7 | A01, A02 | Tested production security headers, CSP, Antiforgery and selected cookie flags. | Complete redirect, per-flow cookie and response-header matrix pending. |
| V6.2–V6.7, V7.2–V7.5, V9.1–V9.2 | A04, A07, A08 | Tested sign-in, reset, email verification, staff MFA, TOTP, recovery codes, shared terminal challenge state after restart, and session revocation and timeouts. | Physical authenticator and remaining browser session checks pending. |
| V8.2–V8.3 | A01, A06 | Tested role and tenant boundaries, route-bound account selection, protected Owner and last Super Admin, and elapsed scope hold. A pending hold blocks new invitations, acceptance of an existing invitation and promotion. | Exhaustive combinations of all roles and handlers remain pending. |
| V11.2–V11.6, V12.1–V12.3, V13.2–V13.4, V14.2–V14.3 | A02, A04, A08 | Tested encrypted key persistence across host restart and isolated MySQL TLS with schema-scoped grants. Reviewed scoped token storage. | Production TLS/proxy trust, key/certificate recovery and rotation, secret provisioning, retention and deletion replay pending. |
| V15.2–V15.3 | A03, A08 | Tested dependency direction and scanned direct and transitive NuGet and npm packages. | Recurring supply-chain checks and artifact integrity controls pending. |
| V16.2–V16.5 | A09, A10 | Tested audit history preservation and localized error handling. Reviewed typed entity and correlation handling. | Complete audit redaction, alerting and failure-path coverage pending. |
| V5.4 | A01, A04 | Tested recovery-code downloads from the enrollment session. | Complete download and cache behavior across browsers is pending. |
| V4.3–V4.4, V5.2–V5.3, V6.8, V7.6, V10, V17 | — | Outside the current Identity routes for GraphQL, WebSockets, merchant file uploads and storage, federated identity, OAuth/OIDC and WebRTC. | Reassess as those components enter scope. |

### Verification record

The verification environment used .NET SDK 10.0.404, Edge through Playwright and a disposable MySQL 8.4.13 instance with synthetic data. `SHOW GRANTS` returned only schema-scoped DML for the runtime account and the required schema-scoped DML and DDL for the migration account. MySQL required TLS and used a separate loopback port and temporary data directory. `SecurityHardeningMigrationPreservesAndClassifiesLegacyRecords` checks the typed membership and audit backfill with an apply, rollback and reapply cycle. The separately approved Development rollout verified isolated backup restoration, preserved existing rows and returned HTTP 200 from readiness. Local smoke confirmed CSP, antiforgery, validation and the HTTP 429 threshold backed by MySQL.

| Command | Result |
| --- | --- |
| `dotnet restore Rawnaq.slnx` | Passed. |
| `dotnet build Rawnaq.slnx -c Release --no-restore -warnaserror -m:1` | Passed with zero warnings and errors. |
| `npm run build` in `src/Rawnaq.Web` | Passed. |
| `dotnet test Rawnaq.slnx -c Release --no-build --no-restore` | 38 passed on disposable MySQL with zero failures or skips and no filter. Architecture 4, unit 7, browser 5 and integration 22. |
| `dotnet ef migrations has-pending-model-changes --project src/Rawnaq.Infrastructure --startup-project src/Rawnaq.Web --configuration Debug --no-build` | No pending model changes. Reviewed forward and rollback SQL. Apply, rollback and reapply passed on disposable MySQL. |
| `dotnet list Rawnaq.slnx package --vulnerable --include-transitive --no-restore --format json` and `npm audit --json` | Zero reported advisories across eight .NET projects and 71 npm dependency entries. |
| `git diff --check` | Passed. A separate pass checked untracked phase files for whitespace and conflict markers. A credential-pattern scan of phase files returned zero matches. |

The initial run explicitly filtered out `ForwardedHeadersAndOpenRedirectsEnforceTrustBoundaries` and the browser scenario now named `SecurityHardeningControlsHoldUnderRealMySql`. The filter accounts for their previous absence. Both scenarios passed when run during follow-up. The added multi-instance regression verifies protected key sharing, exact concurrent quota counts, the HTTP source ceiling across two local listeners, and terminal challenge state and quota after a host restart.

### Changed components

- `Rawnaq.Application/Accounts` and `Rawnaq.Domain/Accounts` define the typed membership lifecycle, refreshed access claims and audit contract.
- `Rawnaq.Infrastructure/Accounts` enforces session, membership, rate-limit and deletion checks. `RawnaqDbContext` and `SecurityAuditHardening` apply the corresponding persistence model and preserve legacy records during backfill.
- `Rawnaq.Web/Program.cs`, `Accounts` and the account/admin Razor pages enforce key, proxy, header, cookie and page policies. Account settings display status-only controls when a deletion hold elapses.
- `Rawnaq.IntegrationTests` verifies migration history, protected keys, account boundaries, MFA and deletion safeguards. `Rawnaq.EndToEndTests` checks the accessible development UI and production preview policy.

## 10. UI-R2 verification

Sections 10–12 record historical results. Prior screenshots, colors, component placements and motion treatments are optional references. Verify the functional, accessibility and security requirements against the reviewed page design.

- The locked npm installation and asset build passed. Restore and Release build passed with zero warnings or errors. The unfiltered suite passed all 38 cases on disposable MySQL with no failures or skips. It covers 4 architecture, 7 unit, 5 browser, and 22 integration cases.
- Browser regressions exercise theme selection without an Apply button, a keyboard-operated sidebar, language switching with the current route intact, local Lucide decoding, validation, focus restoration and system appearance. A focused smoke after the final CSS-only motion adjustment passed CSP, dialog transitions, Escape, restored focus and disabled transitions with reduced motion.
- The local Development application returned HTTP 200 for the reviewed public routes, both shell previews, and `/health/ready`. The review archive contains 108 comparison pairs and 36 additional shell previews at original quality. Manual screen-reader verification remains open.

## 11. UI-R2.1 visual verification

- Captured and paired 90 application screenshots directly with the corresponding UI-R1.2 reference images. Browser checks verified direction, theme selection, image decoding, viewport width and the absence of the decorative authentication panel on phones.
- Ten additional checks across both languages confirmed no horizontal page overflow at 320px. A live browser smoke passed the inline password toggle, persisted appearance, RTL, system color changes, reduced motion and the existing CSP.
- Asset build, Restore and Release build passed with zero Release warnings or errors. The unfiltered run passed all 38 tests on disposable MySQL with zero failures or skips. The final mobile spacing changes were also checked by regenerating the mobile comparison pairs and running the 320px browser checks.

## 12. UI-R3 through UI-R6 verification

- Frontend asset build, Restore and the Release build completed with zero build warnings or errors. All 39 tests passed on disposable MySQL, with zero failures or skips. The new landing browser test verifies keyboard control of the photo comparison, example switching, scroll-driven path drawing, reduced motion and mobile width.
- The merchant and administration browser tests verify scope access, tab isolation and visibility of permission-controlled shortcuts. Captures show existing protected pages using synthetic test records.
- The Development server served the landing and authentication pages and reported HTTP 200 for readiness. The review archive contains 14 original screenshots and an 8-second Playwright video, verified in Edge.

## 13. Hosted Staging acceptance

For every applicable phase, verify the affected flows on the hosted Staging build with Production security policies, isolated services and representative test data. Record the build, date, flows, expected and actual outcomes, and outstanding failures. Cover real provider delivery and persistence, affected security controls, and changes to schema or deployment as applicable. Follow the [Staging runbook](STAGING.md) for the baseline smoke and operator steps. Local automated results are a separate verification gate.

On 2026-12-10, the local Visual Studio publishing workspace passed its frontend build and Release build with zero warnings and all 63 tests on disposable MariaDB 10.11.19. Hosted functional verification remains open because the public Staging probe returned IIS `500.30`.

- Restore and Release build succeeded with zero warnings or errors. The regression run and the targeted reruns verified all 44 cases without skips. The reruns corrected test-only issues in the browser scroll assertion and initial host configuration.
- The first-run database initializer applied all 11 migrations to an empty disposable MySQL 8.4 schema. The repeat run applied zero migrations and retained 5 roles, 23 permissions and 45 baseline grants, with no users provisioned. CLI smoke checks rejected Development, a mismatched database name and a connection lacking full TLS verification.
- Earlier local Staging HTTP verification covered HTTPS redirects, anti-indexing headers and robots policy, encrypted persisted Data Protection keys, and closure of preview routes. Test-only legal routes now have explicit opt-in coverage. The hosted engine, private storage, certificate and actual mail delivery remain operator checks.
- The public landing page has no validation demo or navigation to developer tools in either language. The localized validation example runs in the Development-only showcase. HTTP regression checks cover 404 responses for the showcase and developer navigation in Staging and Production.

## Form validation and feedback acceptance

For each implemented form, check server validation independently of client validation in Arabic and English. Cover empty, malformed, out-of-range and conflicting values, stale requests, permission denial, concurrent changes and provider failures where applicable. Verify that only the submitted form reports errors, focus reaches the first invalid control, non-sensitive input survives and secrets are never echoed. Correct the values and resubmit, including after Back navigation.

For identity journeys, compare public registration and recovery responses for unknown, unconfirmed, confirmed and staff addresses. Confirm that a new registration commits the merchant, consent and encrypted email job together, that a retry does not create another account, and that only the delivery worker marks an email sent after provider acceptance. Exercise incorrect or expired proof, session revocation, invitation conflicts and deletion requests. Receipt and final confirmation require independent evidence.

This audit was reviewed in source. Execution of the regression suite and bilingual browser, accessibility and hosted delivery checks is pending owner verification.

## Project Catalog Intake verification

- The Release build passed with zero warnings and errors. The 18 focused catalog, model-snapshot and Staging-initialization cases passed on both disposable MySQL 8.4.13 and MariaDB 10.11.19. The MySQL fixture used a loopback connection with TLS disabled after a Windows TLS handshake failure. Staging still requires `VerifyFull`.
- Coverage includes resumable stages, bilingual headers and values, inert spreadsheet formulas, empty and malformed files, unsafe ZIP paths, image pixel limits, thumbnails and original preservation, row validation and duplicate SKUs, grouped and conflicting matches, upload replacement and removal, concurrent confirmation, roles and cross-workspace ownership.
- Reviewed generated migration SQL for both providers and checked snapshot consistency. The MariaDB fallback was verified on an empty schema, on rerun, and on a Store Management schema with existing store data. Owner frontend review and hosted acceptance remain pending. Browser tests and the full test suite were outside this batch's verification scope.

## Wallet and pricing verification

- The Release build passed with zero warnings and errors. All four focused tests passed on each disposable database, MySQL 8.4.13 and MariaDB 10.11.19. The MySQL fixture used a loopback connection with TLS disabled. Hosted Staging requires `VerifyFull`.
- The financial lifecycle scenario exercised wallet backfill and new-workspace provisioning, missing and explicitly free pricing, quote expiry and revision checks, price and package snapshots, private receipts, permissions and recent MFA, purchase request deduplication and concurrent approval, injected ledger-write failure and rollback, concurrent reservations, partial settlement, hold release, refund idempotency, trial quotas across workspaces and ledger immutability.
- Reviewed SQL generated by both EF providers and verified snapshot consistency. MariaDB ran the full initializer twice and the incremental upgrade twice. Checks verified both ledger triggers, the Arabic service seed, preserved account data and a zero-credit wallet after upgrade. Browser automation, visual checks and the full test suite stayed outside this batch. Owner frontend and hosted Staging acceptance remain pending.

## AI processing verification

- The Release build passed with zero warnings and errors. Five focused tests passed on each of disposable MySQL 8.4.13 and MariaDB 10.11.19. They exercised structured output validation, provider routing and zero-cost restrictions, prompt versioning, workspace isolation, worker authentication and replay, concurrent starts, lease recovery, reservation and partial settlement, trial consumption, cancellation, quotas and retention gates. The CPU image test processed a synthetic original. In-process HTTP tests verified the admin and merchant entry points, HTTPS-only worker claims and authenticated asset downloads.
- EF model and migration snapshot checks passed for both providers. The MariaDB full initializer and wallet-to-AI upgrade each passed on a first run and rerun. The incremental fixture retained its prior account, credit balance and ledger triggers.
- Hosted worker HTTPS, transactional mail-provider acceptance, local Ollama model behavior, Gemini synthetic requests and bilingual UI acceptance require separate manual integration evidence. The focused automated checks used deterministic providers. [Staging rollout](STAGING.md#ai-processing-rollout) [Worker setup](AI_WORKER.md)

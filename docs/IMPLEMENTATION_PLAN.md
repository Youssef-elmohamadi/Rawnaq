# Rawnaq — Implementation Plan
Version 1.0 | MVP | Dependency-ordered delivery plan

## Baseline and execution rules
Read REQUIREMENTS-v0.3.md, DATABASE-v1.0.md, ARCHITECTURE.md, ADMIN_PANEL.md, AGENTS.md and all five UI/UX specifications. Use Clean Architecture plus Modular Monolith, Razor Pages, MySQL, EF Core, Tailwind, Alpine.js, Lucide, SignalR and Hangfire. MVP file export covers Salla, Zid and Shopify in that order, with manual upload. Each phase below is a planning unit, not permission to edit code: Codex must inspect the repository, propose a bounded task and obtain owner approval before implementation. Record actual build/test results, changes and blockers. No paid calls, production deployment, new dependencies or migrations without applicable approval.

## Phase 0.1 — Documentation reconciliation
- Synchronize scope, architecture, persistence, UI/UX and test gates using the approved product decisions. Obtain owner approval before starting Phase 1. This documentation task does not authorize scaffolding or migrations.

## Phase 1 — Project Foundation
- Set up Razor Pages, bilingual localization and validation, structured logging, exception handling, health checks and dependency-injection composition. Run the local web foundation without Docker; verify configured MySQL against a separately provisioned test instance.
- Inspect repository and existing work; verify compatible supported SDK, EF and MySQL provider versions; propose pinned dependencies and local environment.
- Establish Domain, Application, Infrastructure and Web projects plus unit, integration, architecture and E2E test projects. Organize by business module; enforce inward references.
- Set up disposable MySQL, configuration, secret handling, CI build/test and private storage abstraction with Local Storage for development and Cloudflare R2 for production. Verify compatible durable Hangfire storage and package versions before introducing dependencies. Review migrations before execution.
- Gate: clean build, architecture checks, reproducible local startup, no secrets committed.
- Foundation verification: restore and build succeeded on SDK 10.0.404; architecture, bilingual HTTP and browser checks passed.
- MySQL verification: the EF Core connection test passed against MySQL 8.4.13 LTS using the isolated rawnaq_test database and a localhost-only account with SELECT permission on that database. The full suite passed 12 tests with zero failures and zero skips. Future runs require the RAWNAQ_TEST_MYSQL environment setting for the connection test.

## Phase 2 — Identity and tenant security
- Account registration, verification, recovery, sessions, rate limiting, optional merchant MFA and mandatory staff MFA; server-derived tenant context.
- Staff roles and granular policies, last-super-admin protection, audit foundation; account suspension and deletion request/cancellation workflow.
- Gate: cross-tenant and unauthorized handler/download/hub access denied; session revocation and MFA tested.

### Phase 2.1 — Identity Foundation

- Verified Identity storage, merchant and staff separation, request-time tenant resolution, session controls, localized Identity errors and an account-attempt rate-limit policy on MySQL 8.4.13 LTS.
- Reviewed InitialIdentity SQL and applied, rolled back and reapplied the migration on rawnaq_identity_test with a dedicated migration account. The runtime test account was denied schema changes. The release check confirmed that rawnaq_dev has zero tables and remains unmigrated. The rawnaq_test database was left available for the Phase 1 connection probe.
- Restore and build succeeded. All 15 tests passed, including the real MySQL checks for constraints, tenant isolation, revocation, suspension, session expiration and the staff MFA gate. Registration, login and MFA enrollment flows remain future work.

### Phase 2.2 — Registration & Email Verification

- Registration creates the merchant account, user, versioned legal consent and verification dispatch record in a single transaction. Public registration creates only merchant users. Successful registration grants no trial credit and creates no session.
- Email verification links expire after 24 hours. Dispatches share a one-minute cooldown and a rolling five-per-hour limit per address, in addition to request limiting by source. Development uses a local mailbox. A protected, path-scoped Secure and HttpOnly session cookie holds the pending confirmation while the user changes language or appearance. The URL contains only an opaque flow identifier after staging. Production registration requires the approved terms and privacy policy, a trusted public origin and a production sender.
- Reviewed the forward and rollback SQL for `RegistrationAndEmailVerification`. Verified application, rollback and reapplication on `rawnaq_identity_test` only. MySQL tests exercised concurrent registration, transaction failure, resend limits, delivery failure and expired, altered and replayed links.
- The follow-up Release build and restore succeeded. The full suite passed 21 tests with zero failures and zero skips. The live Playwright flow used the real registration service, the isolated MySQL schema and the local mailbox. It verified account creation, confirmation after changing appearance and language, duplicate prevention, and no trial grant or automatic sign-in. The bilingual browser suite verified required-field messages, email format and password confirmation. The earlier Playwright review captured 48 registration and verification screenshots across both languages, two explicit themes and three viewport sizes.
- Before launch, approve and configure the production email provider, implement automatic dispatch and bounded retries, provision protected persistent Data Protection keys shared by all production instances, and publish the approved legal text. The owner's visual review and manual screen-reader verification remain deferred. Full login and MFA enrollment remain separate work.

### Phase 2.3 — Login, Logout & Session Management

- Merchant and staff sign-in use separate Razor Pages and ASP.NET Core Identity. Require confirmed email and an active user, plus an active tenant for merchants. Reject invalid credentials with a common response, enforce the five-attempt 15-minute lockout and limit sign-in and challenge requests by source.
- Merchant persistence ends at the eight-hour absolute limit. Staff sign-in requires a code from an enrolled authenticator before issuing the application session. Staff sessions expire after 30 minutes of inactivity or eight hours from issue. The admin area requires MFA performed in the current session.
- Account sessions persist a hash of a random ticket identifier, UTC timestamps and coarse device/browser labels. Enforce ownership on session listing and revocation. Logout and single/all-session revocation use antiforgery-protected POST requests. Revoked or suspended sessions are rejected on the next request.
- Reviewed the forward and rollback SQL for `ServerAccountSessions`. The migration adds only the session table and its foreign key and indexes. Rollback removes the session table and its migration history entry.
- Release verification passed frontend asset build, restore, build with zero warnings and errors, and all 22 tests with zero failures and skips. The MySQL session test applied, rolled back and reapplied the migration only on `rawnaq_identity_test`. The browser and security checks covered sign-in and logout, replay of a revoked cookie, cross-account revocation, suspension, persistence and idle limits, lockout, rate limiting, MFA and direct admin access, antiforgery, local redirects, and Arabic and English validation. Reviewed 27 Playwright captures across the two login screens, the MFA prompt and session management.
- Before launch, configure protected persistent Data Protection keys and confirm the retention period for expired and revoked session metadata and the trusted proxy and source-rate-limit configuration. MFA enrollment and recovery, password reset, and additional admin features remain separate work.

### Phase 2.4 — Password Recovery & Change

- Recovery requests use a uniform public response, source throttling, and a one-minute cooldown and rolling five-per-hour limit for eligible accounts. A replacement closes prior requests. The database stores only a token digest. Link opening stages a protected HttpOnly cookie; only a successful password-reset POST consumes the link.
- Reset changes the password, closes recovery requests and revokes sessions in one MySQL transaction. The caller receives no new authentication session. Changing a password requires the old password and rotates the current session, retaining the original absolute expiry and MFA claim. Mail is attempted after commit.
- The reviewed `PasswordRecovery` SQL adds the request table, its ownership foreign key, the unique digest and the time index. Rollback removes the table and migration entry. The authorized test target is `rawnaq_identity_test`.
- The final follow-up passed restore, the Release build and all 22 tests with zero failures and skips. MySQL application, rollback and reapplication ran on `rawnaq_identity_test` only. Playwright used the local mailbox and verified staff recovery, old-password rejection, and MFA before admin access using the new password. The recovery suite covered theme and language changes, expired, superseded, altered and reused links, concurrent consumption, session revocation and failure of a post-reset security notification. Reviewed 36 matrix screenshots across three pages, both languages, light and dark themes and three viewport sizes. System appearance and required-field validation on every recovery form were exercised in both languages. Exhaustive coverage of every error-message variant and delivery-worker crash recovery remains pending.
- The recovery POST atomically publishes an encrypted local queue file for every syntactically valid email. It performs no account lookup or mail delivery. A background worker serializes access to the queue across processes, validates eligibility and cooldown, and retries delivery of the same token until expiry. A crash after delivery can cause a repeat copy of the same link. The active token is represented by a digest in MySQL. Production requires an approved sender, protected persistent Data Protection keys, protected queue storage, a retention policy, and a shared or managed dispatcher design for multiple hosts.
- Development review: stale Debug output caused the account route 404s. The approved four migrations were applied to the verified empty `rawnaq_dev` schema with a dedicated schema account. A separate runtime account has only CRUD permissions. The current Development preview answered `/health/ready` with 200 and completed registration, confirmation, queued password recovery and subsequent sign-in using the local mailbox. `/Development/Navigation` and the test legal opt-in are Development-only, with account and administration authorization unchanged. Rebuild the Rawnaq.Web Visual Studio profile before using its ports.
- Release verification repeated restore, the Release build and all 22 tests with zero failures and skips. The recovery integration test interrupted delivery, restarted the worker over the same encrypted queue, verified that the original link was retried, and confirmed that only one active token existed. A separate Development smoke check forcibly stopped the preview with a persisted job, then observed exactly one delivery after restart. It also checked invalid email, incorrect current password, password reuse and invalid-link messages in both languages. Known and unknown address submissions returned the same public status and feedback, with a local median timing difference within the regression threshold. This threshold is a local regression check, and deployment network timing remains a release validation item.

### Phase 2.5.1 — Platform Staff Roles & Permissions

- Implement the platform catalog, Identity role policies, denial precedence, session-bound five-minute sensitive reauthentication, immediate staff session revocation, protected first and last Super Admin, and redacted audit.
- Review forward and rollback SQL for `RolesPermissionsAndAudit`. Use only `rawnaq_identity_test` for migration verification. Applying the migration to development or production requires separate authorization.
- Verification on disposable loopback MySQL 8.4.13 and Playwright completed with 23 passing tests, zero failures, and zero skips. The suite verified migration up/down/up, seeded grants, initial Super Admin provisioning with local mail and MFA, direct route and CSRF checks, individual denial, five-minute reauthentication, session revocation, audit rollback, and concurrent suspension attempts. The staff-management rate limit now uses a separate source partition from sign-in, and the concurrency scenario completed with exactly one successful suspension. The Release build reported zero warnings and errors. No migration was applied to the existing development instance.
- Production provisioning of a new initial staff identity requires an approved email provider. Preserve the audit history when planning any rollback after real staff access changes have been recorded.
- The verification rerun after session interruption repeated restore, Release build and the full suite on a fresh disposable MySQL 8.4.13 instance. All 23 tests passed again with zero failures or skips. The temporary server was shut down and Phase 2.5.1 test resources were removed.
- Development deployment applied `RolesPermissionsAndAudit` to the verified `rawnaq_dev` schema after a backup outside Git. The existing dedicated migration account was reused, and checksums for existing data tables and existing role rows and memberships were verified. No Super Admin was provisioned. The Development host returned HTTP 200 from `/health/ready` using the separate runtime account.

### Phase 2.5.2 — Merchant Team Management & Permissions

- Approved for MVP. Proceed only after separate authorization to start. One merchant identity may belong to multiple accounts. Role and account-scoped access derive from an active membership, with roles Owner, Manager, Editor, Reviewer and Viewer. Managers manage Editor, Reviewer and Viewer only. Only the Owner can request account deletion when the deletion flow is implemented. Protect the Owner from removal or demotion. Ownership transfer is deferred.
- The Owner controls independent purchase and consumption grants. Managers consume by default and can receive purchase authority. Editors can receive consumption authority. Reviewers and Viewers receive neither. Shared projects, products and balances remain account-scoped.
- Invitations expire after 48 hours, support cancellation, and invalidate the previous link on resend. Accept once after proving control of the matching email. Record the actor member, revoke sessions on membership access changes, and grant no extra wallet or free trial. Leave a future integration point for approved plan-based team size limits.
- Backfill memberships for existing accounts with an unambiguous Owner and require resolution of exceptions before retiring User.AccountId. Verify cross-account isolation, multiple simultaneous tabs, concurrent acceptance and the safety of any rollback. Billing and downstream catalog modules must enforce the scoped permissions when implemented.

## Phase 3 — Shared UI and public shell
- Phase 3.1 (Shared UI & Design Foundation) precedes Phase 2.2 registration interfaces. The shared tokens, component patterns and layout previews are the prerequisite for those interfaces. Registration, login and the full marketing site remain separate work.
- Phase 3.1 verification: the locked npm asset build and .NET build also passed in a fresh Git snapshot overlaid with the phase files. The full suite passed 17 tests with zero failures and zero skips, including the existing isolated MySQL checks. Playwright captured 12 showcase screenshots across both languages, both explicit themes and three viewport sizes.
- Phase 3.1 is owner-approved on the current test evidence. The owner's personal visual review and manual screen-reader verification are deferred and remain outstanding.
- Set up Node.js and Tailwind CSS for frontend asset builds.
- Implement central design tokens, shared components, responsive navigation, Arabic RTL/Cairo and English LTR/Inter, light/dark/system, accessible focus and reduced motion.
- Public home, pricing, FAQ, contact, legal placeholders; merchant dashboard shell and optional onboarding. Do not publish unapproved legal terms or prices.
- Gate: both languages/themes, keyboard, mobile/tablet/desktop, loading/error/empty states.

## Phase 4 — Stores, branding and catalog intake
- Stores and reusable brand profiles, manual settings and permitted public URL analysis with SSRF protection.
- Projects, CSV/Excel mapping, image uploads/URLs, ambiguity resolution, original preservation and product/image version models.
- Obtain official specifications and current templates for Salla, Zid and Shopify before implementing their adapters. Review required fields, images, languages, variants, identifiers, creation and updates. Defer image-only intake.
- Gate: fixture imports, mapping confirmation, unsafe file/URL rejection, tenant isolation and original data preservation.

## Phase 5 — Credits and manual commerce
- Wallet, immutable ledger, reservation/settlement/release, idempotency, versioned service rates, eligible-account trial of three products, three original images per product and nine total, with atomic reservation and deduplication. The first successful regeneration per asset is free. Technical failures do not consume successful entitlement. Snapshot merchant-accepted prices for execution and retries.
- Packages, automatic single credit grant on authorized Finance approval, audited Super Admin-only independent adjustments, scoped payment-reference uniqueness, coupons with atomic limits and no stacking, customer transaction history; no online gateway.
- Gate: concurrent reservations cannot overspend; repeated approval/retry cannot duplicate charges or grants; failures release credits. Actual prices, approved payment channels and provider remain owner decisions.

## Phase 6 — Processing and AI
- Hangfire workers and scheduling, persisted leased business state, bounded concurrency, retries, reconciliation and pause/resume; transactional outbox.
- Provider ports and fakes first; approved provider routing by capability, priority, quota and budget. No silent paid fallback.
- Image enhancement and bilingual descriptions, automatic/custom settings, per-product overrides, verified measurement overlays and explainable quality score. Preserve factual attributes and originals.
- Gate: restart recovery, real persisted progress, technical failures uncharged, quota exhaustion safe, provider outputs validated. Live provider tests require approved terms and budget.

## Phase 7 — Review and platform export
- Before/after review, edits, selective regeneration, immutable approval snapshots, selected partial exports and history; free re-export.
- Separate export adapters in priority order for Salla, Zid and Shopify, with versioned templates, required-field validation, formula-injection protection and authorized file and independent image downloads. Verify languages, variants, image URL lifetimes, creation and updates with the official templates in authorized test stores.
- Gate: merchant journey from import through reviewed export; verify successful manual upload and creation and update behavior for each platform, with no unintended duplicates or changes to unrelated fields. Record evidence per template version.

## Phase 8 — Operations and customer service
- Complete Admin area: analytics, customers/staff, jobs, credits/payments, packages/coupons, provider limits, support, content, notifications, settings, audit and backup monitoring.
- Support tickets with private attachments, internal notes, status history and authorized SignalR; schedule retention notices and cleanup with Hangfire. Default to 30 days after processing ends, configurable by Super Admin. Notify seven days and 24 hours before deletion, protect active projects and preserve project/financial records subject to privacy and account deletion. Use the in-app/email outbox with batch aggregation and quota controls.
- Bilingual blog with draft/scheduled/published states, SEO and sanitized content.
- Gate: role boundaries, report reconciliation, private downloads, draft privacy, notification deduplication and no secret leakage.

## Phase 9 — Hardening and release readiness
- Run TESTING.md suite; benchmark batch/file limits, queue throughput and resource usage; address security, accessibility and reliability defects.
- Verify encrypted separate backups every 24 hours, seven-day retention, isolated restoration and deletion record replay. Define recovery targets and operational runbooks.
- Confirm hosting, providers, commercial/privacy terms, prices, payment channels, refunds and legal retention with owner. Require verified template compatibility and release acceptance for Salla, Zid and Shopify.
- Gate: no unresolved critical security/data-integrity defects; documented test evidence, recovery exercise and explicit owner release approval. No production deployment implied.

## Tracking and change control
For each task record ID, phase, dependencies, approved scope, acceptance criteria, status (Not started/In progress/Blocked/Verified), changed files, verification evidence and outstanding decisions. Track each phase against repository and verification evidence. Update docs after verified work; do not mark a phase complete on documentation alone. Phase order is a delegated default; independent tasks may overlap after prerequisites and approval. No calendar estimates until repository inspection and capacity are known.

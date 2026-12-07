# StoreFlow — Implementation Plan
Version 1.0 | MVP | Dependency-ordered delivery plan

## Baseline and execution rules
Read REQUIREMENTS-v0.3.md, DATABASE-v1.0.md, ARCHITECTURE.md, ADMIN_PANEL.md, AGENTS-v1.0.md and all five UI/UX specifications. Use Clean Architecture plus Modular Monolith, Razor Pages, MySQL, EF Core, Tailwind, Alpine.js, Lucide and SignalR. Salla file workflow only. Each phase below is a planning unit, not permission to edit code: Codex must inspect the repository, propose a bounded task and obtain owner approval before implementation. Record actual build/test results, changes and blockers. No paid calls, production deployment, new dependencies or migrations without applicable approval.

## Phase 0 — Discovery and foundation
- Inspect repository and existing work; verify compatible supported SDK, EF and MySQL provider versions; propose pinned dependencies and local environment.
- Establish Domain, Application, Infrastructure and Web projects plus unit, integration, architecture and E2E test projects. Organize by business module; enforce inward references.
- Set up disposable MySQL, configuration, secret handling, CI build/test and private storage abstraction. Review migrations before execution.
- Gate: clean build, architecture checks, reproducible local startup, no secrets committed.

## Phase 1 — Identity and tenant security
- Account registration, verification, recovery, sessions, rate limiting, optional merchant MFA and mandatory staff MFA; server-derived tenant context.
- Staff roles and granular policies, last-super-admin protection, audit foundation; account suspension and deletion request/cancellation workflow.
- Gate: cross-tenant and unauthorized handler/download/hub access denied; session revocation and MFA tested.

## Phase 2 — Shared UI and public shell
- Implement central design tokens, shared components, responsive navigation, Arabic RTL/Cairo and English LTR/Inter, light/dark/system, accessible focus and reduced motion.
- Public home, pricing, FAQ, contact, legal placeholders; merchant dashboard shell and optional onboarding. Do not publish unapproved legal terms or prices.
- Gate: both languages/themes, keyboard, mobile/tablet/desktop, loading/error/empty states.

## Phase 3 — Stores, branding and catalog intake
- Stores and reusable brand profiles, manual settings and permitted public URL analysis with SSRF protection.
- Projects, CSV/Excel mapping, image uploads/URLs, ambiguity resolution, original preservation and product/image version models.
- Obtain real Salla sample templates early; validate identifier and field assumptions before finalizing adapter. Defer image-only intake.
- Gate: fixture imports, mapping confirmation, unsafe file/URL rejection, tenant isolation and original data preservation.

## Phase 4 — Credits and manual commerce
- Wallet, immutable ledger, reservation/settlement/release, idempotency, versioned service rates, three-product trial and first free regeneration per asset.
- Packages, manual payment verification, coupons with atomic limits and no stacking, customer transaction history; no online gateway.
- Gate: concurrent reservations cannot overspend; repeated approval/retry cannot duplicate charges or grants; failures release credits. Actual prices and trial image limits remain owner decisions.

## Phase 5 — Processing and AI
- Durable leased database queue, hosted worker, bounded concurrency, retries, reconciliation and pause/resume; transactional outbox.
- Provider ports and fakes first; approved provider routing by capability, priority, quota and budget. No silent paid fallback.
- Image enhancement and bilingual descriptions, automatic/custom settings, per-product overrides, verified measurement overlays and explainable quality score. Preserve factual attributes and originals.
- Gate: restart recovery, real persisted progress, technical failures uncharged, quota exhaustion safe, provider outputs validated. Live provider tests require approved terms and budget.

## Phase 6 — Review and Salla export
- Before/after review, edits, selective regeneration, immutable approval snapshots, selected partial exports and history; free re-export.
- Dedicated Salla adapter, required-field validation, formula-injection protection and authorized file access. Verify image URL lifetime, bilingual fields and update semantics in a real test store.
- Gate: merchant journey from import through reviewed export; no unintended duplicate products or changes to unrelated fields. No compatibility claim until real test succeeds.

## Phase 7 — Operations and customer service
- Complete Admin area: analytics, customers/staff, jobs, credits/payments, packages/coupons, provider limits, support, content, notifications, settings, audit and backup monitoring.
- Support tickets with private attachments, internal notes, status history and authorized SignalR; in-app/email outbox with batch aggregation and quota controls.
- Bilingual blog with draft/scheduled/published states, SEO and sanitized content.
- Gate: role boundaries, report reconciliation, private downloads, draft privacy, notification deduplication and no secret leakage.

## Phase 8 — Hardening and release readiness
- Run TESTING.md suite; benchmark batch/file limits, queue throughput and resource usage; address security, accessibility and reliability defects.
- Verify encrypted separate backups every 24 hours, seven-day retention, isolated restoration and deletion record replay. Define recovery targets and operational runbooks.
- Confirm hosting, providers, commercial/privacy terms, prices, trial limits, payment channels, refunds and legal retention with owner. Validate Salla test store and release acceptance.
- Gate: no unresolved critical security/data-integrity defects; documented test evidence, recovery exercise and explicit owner release approval. No production deployment implied.

## Tracking and change control
For each task record ID, phase, dependencies, approved scope, acceptance criteria, status (Not started/In progress/Blocked/Verified), changed files, verification evidence and outstanding decisions. All phases start Not started until repository evidence establishes otherwise. Update docs after verified work; do not mark a phase complete on documentation alone. Phase order is a delegated default; independent tasks may overlap after prerequisites and approval. No calendar estimates until repository inspection and capacity are known.

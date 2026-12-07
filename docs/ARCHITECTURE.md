# StoreFlow — Software Architecture
Version 1.0 | MVP design baseline
References: REQUIREMENTS-v0.3.md, DATABASE-v1.0.md, ADMIN_PANEL.md, UI.md, UX.md, DESIGN_SYSTEM.md, ANIMATIONS.md, RESPONSIVE.md.

## 1. Architectural decision
Use Clean Architecture together with a Modular Monolith. Deploy one application initially, with explicit internal business module boundaries. Do not introduce microservices, a message broker or distributed transactions for the MVP. A separately hosted worker may be considered later if measured workload requires it and the owner approves.

## 2. Solution structure and dependency rules
- `src/StoreFlow.Domain`: entities, value objects, invariants and domain events, organized by module. No EF Core, HTTP or provider dependencies.
- `src/StoreFlow.Application`: use cases, commands/queries, validation, authorization requirements and ports for persistence, storage, providers and notifications. References Domain only.
- `src/StoreFlow.Infrastructure`: EF Core/MySQL, Identity persistence, storage, provider adapters, durable queue, email and operational services. References Application and Domain.
- `src/StoreFlow.Web`: Razor Pages, customer and Admin areas, localization, SignalR hubs, middleware and composition root. References Application; Infrastructure is referenced for dependency registration only. Page handlers must not bypass application use cases.
- `tests/StoreFlow.UnitTests`, `IntegrationTests`, `ArchitectureTests`, `EndToEndTests`: test projects with appropriate references.

## 3. Business modules
Accounts & Access; Stores & Branding; Catalog & Imports; Processing & AI; Review & Export; Credits & Billing; Support; Content; Notifications; Administration & Operations. Each layer groups code by these modules. Modules communicate through explicit application contracts or durable events, not arbitrary access to another module's tables. Keep shared kernel minimal (identifiers, clock, result types). Administration orchestrates authorized use cases rather than duplicating business rules.

## 4. Technology baseline
ASP.NET Core Razor Pages, ASP.NET Core Identity, EF Core with a compatible MySQL provider, MySQL/InnoDB, SignalR, Tailwind CSS, Alpine.js, Lucide icons, locally hosted Cairo and Inter fonts. No React or Angular. Select supported .NET and dependency versions after inspecting the repository and verifying compatibility; pin versions. Use dependency injection, async I/O, cancellation and structured logging.

## 5. Persistence and files
Follow DATABASE-v1.0.md for entities, keys, constraints, indexes and lifecycle. One MySQL database initially, with explicit module ownership of tables and scoped transactions. Tenant-owned queries and writes require server-derived account identity; composite ownership constraints where specified. Never rely on UI filtering. Use EF migrations reviewed and tested on disposable MySQL before any deployment. Private object storage behind IFileStorage; database stores metadata and references, not large binary payloads. Use short-lived authorized downloads; validate Salla image hosting separately. Keep originals immutable and generated versions distinct.

## 6. Processing pipeline
Import spreadsheet and images -> validate type/size and mappings -> merchant confirmation -> estimate and reserve credits -> persist job and work items atomically -> background worker claims leased items -> provider adapter executes -> validate output -> persist version and settle or release reservation -> notify -> merchant review -> validated export. Use durable database queue with bounded concurrency, leases, heartbeat, retry backoff and dead-letter/manual review. Assume at-least-once execution; unique operation keys and transactional state transitions prevent duplicate results and charges. Never hold database transactions open during network calls. Ambiguous provider outcomes require reconciliation before retry. Pause stops new scheduling, not unsafe interruption of in-flight work. Actual progress derives from persisted item states.

## 7. Integration ports
Define application interfaces for image processing, description generation, brand analysis, catalog import/export adapters, file storage, email and clock. Infrastructure implements them. Salla is the only enabled export adapter at MVP; validate real templates, identifiers, bilingual fields and image URL lifetime before launch. Zid and Shopify are deferred. Provider router checks enabled status, capabilities, approved commercial/privacy terms, quota, priority and budget before dispatch. Free quota exhaustion pauses work or uses an explicitly approved eligible fallback; no automatic paid switch. Record usage and estimated/actual cost without secrets or unnecessary customer data.

## 8. Financial consistency
Credits are prepaid and non-expiring. Atomic reserve/settle/release with idempotency keys and immutable ledger; never charge technical failures. Three-product trial and first free regeneration per asset are enforced server-side. Version service prices and purchase snapshots. Manual payment verification and coupon redemption use transactional concurrency controls; no online gateway in MVP. Reports distinguish cash receipts, credit usage and provider costs.

## 9. Security and privacy
Verified email, password reset, rate limiting, mandatory staff MFA, optional merchant MFA, session revocation and least-privilege authorization. Separate admin area with policy checks on every endpoint, handler, download and hub subscription. No self-escalation or impersonation. Anti-forgery, secure cookies, HTTPS, output encoding, sanitized rich text, upload limits and malware checks. Protect remote fetching against SSRF including redirects and DNS rebinding; block private addresses and enforce time/size limits. Treat imported and crawled content as untrusted data, not AI instructions. Store secrets outside source and logs. Audit sensitive changes with redacted before/after values. Account deletion has 14-day cancellation period; legal retention and refund policy require approval.

## 10. UI and realtime
Razor Pages call application use cases; use shared components and design tokens. Arabic RTL and English LTR, light/dark/system, responsive layouts, reduced motion and WCAG 2.2 AA target. SignalR delivers authorized progress, ticket messages and notifications; reconnect reloads persisted state. Use transactional outbox for reliable notifications and email, unique event keys, batch aggregation and quota-aware delivery. In-app notification remains available if email is deferred.

## 11. Deployment and operations
Initially one web host with hosted background services, MySQL and private storage. Separate development, test and production configuration; no production secrets in local files. Health checks for database, queue and storage; monitor queue age, failure rates, provider quotas, credit reconciliation and backup freshness. Correlation IDs across requests/jobs, structured redacted logs. Back up every 24 hours, retain seven days in separate encrypted storage, include assets and recovery references; test restoration in isolation and reapply deletion records before serving traffic. Hosting, exact recovery targets, throughput and limits require benchmarking and owner approval before launch.

## 12. Verification and delivery gates
Architecture tests enforce inward dependencies and module boundaries. Unit tests cover invariants and pricing; integration tests use real disposable MySQL for constraints, transactions, concurrent claims and idempotency; provider tests use fakes by default; end-to-end tests cover registration through export, support and administration in both languages/themes. Test tenant isolation, MFA, quota exhaustion, restart recovery, backup restore and real Salla import/update. No paid calls, production migrations or deployment without explicit authorization. Build and test results must be reported honestly.

## 13. Decisions and limitations
Clean Architecture plus Modular Monolith is the owner-confirmed architecture. Four projects, module-by-feature folders, a database-backed leased queue, hosted workers and explicit ports are delegated implementation defaults. No code, migrations or infrastructure have been created by this document. Exact versions, hosting, vendors, performance limits and legal/commercial policies remain launch decisions. Synchronize AGENTS.md and implementation/test plans with this baseline; existing coding approval gates remain unchanged.

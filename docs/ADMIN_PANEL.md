# Rawnaq — Administration Panel
Version 1.0 | MVP | Design specification under delegated authority

## 1. Interface
Separate /Admin area using Razor Pages, Tailwind, Alpine.js and Lucide. Antigravity chooses layouts, dashboards and navigation. Keep Arabic/English, RTL/LTR, light/dark/system, accessibility and responsive behavior. Navigation and actions reflect server-enforced permissions. Provide search, pagination, filters, loading, empty, error and permission-denied states where applicable.

## 2. Authorization
Default deny; enforce policies server-side on every page, handler, API, download and SignalR subscription. Mandatory staff MFA, verified email, secure recovery, rate limits and session revocation. No self-escalation. Super Admin alone manages staff permissions; prevent removal of the last active super admin. Staff accounts are distinct from merchant privileges.

| Role | Default scope |
|---|---|
| Super Admin | All administrative modules, configuration and permission management |
| Finance | Payment verification, credit ledger, packages, coupons, financial reports |
| Support | Assigned tickets and minimum necessary customer/project metadata |
| Content Manager | Articles, translations, categories and SEO |
| Operations | Job monitoring, safe retries and provider health; no secret or billing changes |

Use granular read/write/approve/export permissions; sensitive grants require reauthentication and audit. No routine access to merchant assets; support access must be case-linked, limited and logged. No impersonation in MVP.

Platform staff roles remain independent from merchant team roles. A staff session requires MFA. Individual denial takes precedence. Platform staff access changes require password and MFA reauthentication in the same session within five minutes, revoke the affected employee's sessions, and are audited with the actor, target, reason and redacted changes. Staff management posts have a source rate limit separate from sign-in. Only Super Admin manages staff permissions. The first Super Admin is explicitly initialized with a verified staff identity and a proven authenticator.

## 3. Overview and reports
Date range, timezone, currency and status filters. Show active customers, registrations, stores, jobs, success/failure rates, queue age, exports, ticket backlog, verified receipts, refunds, credits granted/consumed/reserved and provider usage/cost. Separate actual cash receipts from credit consumption and estimated provider costs; never label their difference as audited profit. Show missing cost data explicitly. Authorized CSV exports with formula-injection protection and audit. No cross-currency totals without explicit conversion methodology.

## 4. Customers and staff
Search and filter accounts by status and date; view verification, balance and operational summaries. Suspend/reactivate with reason, revoke sessions, and prevent new jobs while suspended. Do not reveal passwords or MFA secrets. Invite staff, assign roles, revoke access immediately. Account deletion has 14-day cancellation window; warn about remaining credits, retain only legally required records and apply approved refund policy. No hard-delete shortcut.

## 5. Stores, projects and processing
Read operational metadata, queue state, item progress, failures and correlation IDs. Pause scheduling of new items; in-flight work settles safely. Resume or retry failed items idempotently; technical failures never charge extra. Preserve original assets and merchant review authority. No staff approval required for normal exports. MVP file exports cover Salla, Zid and Shopify in implementation priority order. Partial exports contain only reviewed completed items. Track platform, template version and result.

## 6. Finance and manual payments
Customer submits package purchase request; states Pending, Under Review, Approved, Rejected, Cancelled. Authorized finance staff verify external payment evidence and unique reference before approval. Approval by authorized Finance staff automatically grants credits exactly once using an idempotency key and ledger transaction. Independent manual adjustments require Super Admin exclusively. Enforce normalized payment reference uniqueness within the appropriate method/provider scope. Record actor, amount, currency, reason and timestamps. Corrections use compensating entries, not edits or deletions. Restrict evidence access. No online gateway in MVP. Credits do not expire; eligible-account trial of three products and up to three original images per product and nine overall; technical failures do not count as successful trial usage. First successful regeneration per asset is free, subsequent successful regeneration charged. Version prices and settle each confirmed operation at the price the merchant accepted, even if rates change during execution or retry. Actual prices, payment channels and refund terms remain launch decisions.

The current workflow exposes Pending, Approved, Rejected and Cancelled. Finance can inspect requests, download evidence with the evidence permission, approve or reject purchases, manage packages and read pricing. Super Admin controls independent top-ups, promotional grants, adjustments, payment channels, rate versions and service inclusion in the trial. Each sensitive action requires the existing password and MFA reauthentication in the active staff session within five minutes. Receipt downloads and financial mutations write audit events.

## 7. Packages and coupons
Manage package credits, price, currency, visibility and effective dates. Coupons: percentage, fixed monetary discount or free credits; validity, total/per-account redemption limits, eligibility and activation status. Validate atomically, prevent negative payable amounts and duplicate redemption. Default no stacking. Audit changes; preserve historical purchase snapshots.

## 8. AI providers and quotas
Provider abstraction, enabled status, priority, supported services, commercial-use verification, health, quota and cost estimates. Secrets stored outside database display and logs; show masked identifiers only. Configure per-provider usage caps, alerts and circuit breaker. On free quota exhaustion pause or use an explicitly approved eligible fallback; never activate paid usage without owner approval. Track model, operation, usage, estimated/actual cost and failure category. Test provider quality and privacy before activation.

The AI dashboard at `/Admin/AI/{panel?}` includes providers, models, routing, prompts, jobs, workers, usage, errors and Playground. Operations and Super Admin can read authorized processing metadata with `Platform.AI.Read`. Sensitive actions require `Platform.AI.Manage` and fresh MFA. Worker registration accepts a digest. The unified provider editor accepts write-only credentials for the current environment. Test a draft in Models before explicit routing activation. External Playground requests require explicit approval of public sample data. The routing matrix separates generation readiness, executor status and pricing. [Provider runbook](AI_PROVIDERS.md)

## 9. Support
Queue with assignment, status, search and filters. Open, Waiting for Support, Waiting for Customer, Resolved, Closed. Persist messages and attachments, SignalR live updates, in-app/email notifications. Validate attachments, authorize downloads and separate internal notes from customer messages. Record status changes; no deletion of conversation history through ordinary staff UI.

## 10. Blog and public content
Draft, Scheduled, Published, Archived. Arabic/English translations, slug per locale, author, cover, excerpt, categories, SEO title/description, canonical and hreflang where applicable. Sanitize rich text; preview drafts only for authorized staff. Publish scheduler uses UTC and displays local time. Public sitemap includes published content only. Audit publishing and edits.

## 11. Notifications and settings
Manage templates, optional notification preferences and operational alerts. Batch processing emails; enforce approved free email quotas and retain in-app notifications when delivery deferred. Settings include service rates, feature flags, limits and public contact details. Validate changes and record audit; secrets never shown in settings. Only Super Admin can change product file/image retention, default 30 days after processing ends. Hangfire schedules seven-day and 24-hour customer notices and cleanup. Protect active projects and retain project and financial records subject to privacy and account deletion.

## 12. Audit and backup
Append-only audit events with actor, UTC timestamp, action, entity, redacted before/after, reason and correlation ID. Restrict access and exports; no ordinary staff edit/delete. Backup every 24 hours, retain seven days in separate encrypted storage; include database and required assets/configuration recovery references. Monitor success and test restoration in isolated environment. Production restore requires explicit authorization and documented recovery plan. Legal retention and recovery targets remain to be finalized.

## 13. Acceptance checks
- Each role is denied unauthorized direct requests, exports and real-time channels; cross-tenant access fails.
- Staff MFA enforced; revoked staff sessions cannot continue privileged operations.
- Concurrent payment approval, coupon redemption and job retry cannot duplicate credits or overspend.
- Provider quota exhaustion cannot silently trigger paid usage.
- Reports reconcile with ledger and distinguish estimates from actual costs.
- Draft articles are private; scheduled publication and bilingual routing work.
- Support attachments are private and ticket status transitions are auditable.
- Backup restoration is demonstrated in isolation; secrets absent from logs.
- Test Arabic/English, both themes, keyboard and mobile layouts.

## 14. Delegated decisions and boundaries
Operations role, granular policies, no impersonation, non-stacking coupons, payment state machine and report definitions are delegated design defaults. This is documentation, not implemented software. No vendor purchase, production migration, legal policy approval or deployment is authorized by this file. Synchronize requirements, database and agent instructions before implementation.

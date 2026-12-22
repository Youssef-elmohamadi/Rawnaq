# Rawnaq — Product Requirements
Version: 0.3 | Status: Consolidated MVP baseline; delegated design defaults and launch gates identified

## 1. Product vision
Rawnaq (رونق), marketed as «منتجاتك برونق جديد», is a self-service SaaS that converts unstructured product catalogs into professional, platform-ready catalogs. Preserve the real product and authoritative merchant data while improving presentation and discoverability.

## 2. Scope and priorities
- MVP: file-based catalog intake and manual export for Salla, Zid and Shopify, in that implementation order, Arabic and English content, image enhancement, customer dashboard, super-admin dashboard, credit-based billing.
- Later: official API integrations for catalog synchronization; advanced image compositions.
- MVP includes before/after comparison and export validation as a release gate.
- Approved MVP additions: three-product free trial, explainable quality score and selective regeneration.
- Prefer free-tier or open-source AI services initially, subject to commercial-use terms, privacy, quotas and infrastructure costs. Paid providers must be replaceable without changing core workflows.

## 3. Actors
- Visitor: view landing page, workflow and pricing.
- Merchant: manage own brand profiles, projects, products, processing, credits and exports.
- Super admin: manage users, credits, pricing configuration, provider settings and operational monitoring. No routine manual approval of merchant outputs.

## 4. Functional requirements
### FR-01 — Public website and accounts
- Landing page explains workflow, supported platforms, benefits and pricing.
- Merchants can register, sign in, sign out and recover access.
- MVP includes merchant team management. One merchant identity may belong to multiple accounts through account-scoped memberships. One protected Owner controls each account. The other team roles are Manager, Editor, Reviewer and Viewer. Platform staff permissions and merchant team memberships are separate.
- Team invitations are addressed to a verified email, expire after 48 hours, can be cancelled, and invalidate the prior link on resend. Acceptance adds a membership without another account wallet or trial entitlement. Role changes and removals revoke the affected member's sessions. Record the member who performed a team or business action.
- Purchase and consumption permissions are independent. Only the Owner may request account deletion when that workflow ships. Ownership transfer is deferred. Support future plan-based team size limits once approved, without a commercial limit or price at this stage.

| Merchant team action | Owner | Manager | Editor | Reviewer | Viewer |
|---|---|---|---|---|---|
| View account projects, products and results | Yes | Yes | Yes | Yes | Yes |
| Create or edit projects, imports and products | Yes | Yes | Yes | No | No |
| Review and approve results | Yes | Yes | No | Yes | No |
| Prepare and download eligible exports | Yes | Yes | No | No | No |
| View team and invitations | Yes | Yes | No | No | No |
| Manage invitations and team roles | Non-Owner roles | Editor, Reviewer and Viewer only | No | No | No |
| View balance and usage | Yes | Yes | No | No | No |
| Confirm credit consumption | Yes | Yes | Explicit grant | No | No |
| Request a credit purchase | Yes | Explicit grant | No | No | No |
| Delegate credit permissions and read team audit | Yes | No | No | No | No |
- Arabic RTL and English LTR interface is required.

### FR-02 — Projects and brand profiles
- Merchant selects source store platform (if applicable) and target export platform.
- The merchant selects Salla, Zid or Shopify as the export platform. Advertise compatibility only after validating that platform. Direct platform API integration is deferred.
- Merchant can provide a public store URL or configure brand identity manually.
- Analyze permitted public pages for colors, backgrounds, writing tone, categories and product presentation.
- Show extracted settings for merchant correction; save reusable brand profiles.
- Crawling is not a substitute for complete catalog synchronization. Respect site access rules and protect against SSRF.

### FR-03 — Catalog intake
- Accept Excel and CSV with flexible column ordering and naming.
- Accept separately uploaded images and image URLs in spreadsheets.
- Infer column mappings and image-to-product associations; show ambiguities and require confirmation before processing.
- Preserve original files during retention and preserve source values subject to privacy and account deletion.
- Optional image-only intake: suggest names and descriptions, flag uncertain facts, and require merchant confirmation before export.
- Never invent prices, stock, SKUs, measurements, materials or other factual attributes.

### FR-04 — Processing
- Provide automatic mode by default and a custom mode.
- Custom settings: background removal/replacement, lighting, color fidelity, crop, image dimensions, logo, measurement overlays and number of outputs.
- Allow batch settings and per-product overrides.
- Use real product images as source; do not fabricate product features or materially alter shape, color or branding.
- Measurement overlays require verified measurements.
- Generate Arabic and English product descriptions consistent with brand tone and SEO best practices; do not promise search ranking.
- Preserve merchant-authoritative fields unless explicitly edited by the merchant.
- Run large batches asynchronously; expose progress, partial failures and retry options.

### FR-05 — Review and export
- Merchant reviews and edits results before export; no super-admin approval required.
- Compare original and enhanced images/text. Allow regeneration of individual images or descriptions. Show an explainable before/after quality score from 0 to 100 based on image quality, data completeness, description quality and SEO checks. Use consistent criteria; the score is advisory, not a ranking guarantee.
- Generate files using a separate export adapter per platform and a platform-neutral internal product model.
- Preserve identifiers for updates and prevent unintended duplicate products.
- Validate required fields, formats and image references before export.
- The merchant downloads the file and uploads it manually to the selected platform. Enhanced images can also be downloaded separately through authorized access.
- Review each platform's official documentation and latest import templates before implementing its adapter. Before release, test required fields, image access and lifetime, languages, variants, creation and updates in authorized test stores. Record verified behavior for each template version.

### FR-06 — Credits
- Use prepaid credits rather than mandatory monthly subscriptions.
- Display balance, estimated cost before processing, and transaction history.
- Reserve credits before jobs, settle successful work, release unused reservations and prevent duplicate charging on retries.
- Each eligible account receives a free trial covering three products, up to three original images per product and nine original images in total, including image enhancement, descriptions and supported export, without card details. Enforce limits server-side with atomic reservations and stable product/image identities. Require verified email, deduplicate reservations and retries by stable identifiers, rate-limit trial entry points, and audit suspicious repeated attempts. Keep eligibility and abuse checks server-side and tenant-scoped. Technical failures do not count as successful trial consumption.
- Charge credits by selected service, including per-image processing and description generation. Show total estimated charges before confirmation. Admin can configure service rates without code changes.
- First successful regeneration of each image or description is free; subsequent successful regenerations consume credits. Technical failures are not charged.
- Defer online payment integration. An authorized Finance employee verifies and approves a manual payment, automatically granting credits exactly once. Independent manual adjustments are restricted to Super Admin. Audit approvals and adjustments, and preserve the approved operation price through execution and retries even if configured rates change.
- Credits do not expire (approved). Credit prices, refunds, payment channels and payment provider remain undecided.

### FR-07 — Merchant dashboard
- Projects, brand profiles, uploads, product review, processing status, exports, credit balance and account settings.
- Show actionable validation errors and allow correction.

### FR-08 — Super-admin dashboard
- Manage customer accounts, credit balances and per-service pricing configuration. Support authorized manual credit grants with a recorded reason and transaction history.
- Monitor jobs, failures, provider quotas, usage and estimated costs.
- Configure approved AI providers without exposing secrets to merchants.
- Audit administrative actions and restrict access to customer assets to authorized support needs.

## 5. Non-functional requirements

- Hosted [Staging](STAGING.md) exercises all implemented workflows with Production security controls and isolated data and real service accounts. Use payment sandboxes when approved financial integrations are introduced. Keep developer tools, mocks and search indexing disabled. Require hosted functional verification for applicable phase acceptance. Production legal and commercial approvals remain separate launch gates.
- Tenant isolation, role-based authorization and secure secret storage.
- Validate uploaded file types and sizes; protect against malicious files, spreadsheet formula injection and unsafe remote URLs.
- Do not send unnecessary customer data to AI providers; verify retention and commercial terms.
- Keep original assets and processed versions distinct and private. Use Local Storage in development and Cloudflare R2 in production through a storage abstraction. Product files and images expire 30 days after processing ends by default, with a Super Admin-configurable duration. Notify the merchant seven days and 24 hours before deletion. Protect files for projects still processing. Keep project and financial records subject to privacy and account-deletion rules.
- Track processing failures and costs; support safe retries and avoid duplicate jobs or charges.
- Responsive, accessible interface; clear Arabic and English content handling.
- Technical baseline: ASP.NET Core Razor Pages, MySQL, modular monolith, Hangfire for background and scheduled jobs, provider abstraction and platform adapters. Detailed design belongs in ARCHITECTURE.md.

## 6. MVP acceptance criteria
1. A merchant can create a project and configure a brand manually or from an eligible public store URL.
2. A merchant can upload a flexible spreadsheet and images, resolve ambiguous mappings and confirm product data.
3. A batch can produce enhanced real-product images and bilingual descriptions with automatic or custom settings.
4. The merchant can review and edit output without admin intervention.
5. A validated export imports successfully into an authorized test store for each of Salla, Zid and Shopify. Creation and update tests verify variants, identifiers, and preservation of unrelated fields.
6. Credit balances and processing charges are accurate: trial limits of three products and three original images per product (nine total), accepted per-service rates, one successful free regeneration per asset, no charges for technical failures, and no duplicate charges or grants. Verify Finance payment approval and Super Admin-only independent adjustments.
7. One merchant cannot access another merchant's data; admin operations require authorized roles.
8. Provider failures and quota exhaustion are visible and do not silently corrupt data or charge twice.

## 7. Launch gates and unresolved external facts
- Validate current official templates for all three platforms in authorized test stores, including required fields, images and URL lifetime, language fields, variants, creation and update semantics.
- Set actual credit prices, payment channels and refund terms before commercial launch. Legal review is required for privacy, terms, refunds and statutory retention.
- Select AI/email providers only after testing quality, commercial terms, privacy, quotas and costs. No paid activation without owner approval.
- Benchmark batch/file limits, hosting and recovery targets before launch. Image-only intake is deferred by default under delegated scope control.

## 8. Implementation guardrails
Use this baseline and the specialized specifications below. Routine design decisions are delegated; material scope changes, paid commitments, legal policies, production deployment and destructive operations still require authorization. Do not claim unverified compatibility or completed implementation.

## MVP notifications - approved
- Provide in-app and email notifications for batch completion, processing failures, low credits and support replies.
- Customers can configure optional notifications. Aggregate processing emails per batch, not per product.
- Use free-tier email delivery within verified quotas; no paid service without owner approval. Keep email provider replaceable through IEmailService.

## Administrative audit log (approved)
The MVP must record sensitive administrative changes, including credit adjustments, service pricing, staff permissions and account suspension, with actor, timestamp and relevant before/after values. Exclude passwords, API keys and other secrets. Restrict access to authorized administrators and prevent ordinary staff from altering audit history.


## 9. Consolidated MVP requirements
- Accounts: verified email, password reset, rate limiting, mandatory staff MFA and optional merchant MFA. Account deletion has a 14-day cancellation window; warn about unused credits and retain legally required records only. Refund handling requires approved policy.
- Stores and projects: multiple stores per account and multiple projects per store; retain original imports, settings and results. Grid default, table alternative, search by name/SKU, actual progress, pause new scheduling and safe retry. Partial exports include only completed merchant-reviewed items; re-export without new processing is free.
- Public website: home, pricing, contact, FAQ, bilingual blog and article pages, legal pages. Blog supports drafts, scheduling, categories, covers and SEO.
- UX: optional skippable onboarding; clear next steps, validation and recovery. Support tickets with private attachments, persisted conversation, SignalR and statuses Open, Waiting for Support, Waiting for Customer, Resolved, Closed.
- Frontend: Razor Pages, Tailwind CSS, Alpine.js and Lucide with locally hosted assets. No React or Angular. Preserve the Rawnaq / رونق name, original logo and slogan «منتجاتك برونق جديد». Antigravity owns visual design. Keep Arabic RTL and English LTR, saved Light/Dark/System preferences, responsive behavior, keyboard and screen-reader access, visible focus, reduced motion and actual progress. Target WCAG 2.2 AA.
- Admin: separate area, least-privilege roles Super Admin, Finance, Support, Content Manager and Operations; granular server-side permissions, no self-escalation, case-linked audited asset access. Reports distinguish cash receipts, credit consumption and estimated provider costs. Manual payment verification and atomic credit grants; no online gateway. Coupons support percent, fixed discount or free credits with eligibility and redemption limits; no stacking by default.
- Providers: admin-configured priority, usage limits, alerts and health; pause on exhausted free quota or use explicitly approved eligible fallback. No silent paid switch. Secrets excluded from UI/logs.
- Backups: every 24 hours, seven-day retention in separate encrypted storage, monitored and tested restoration in isolation.

## 10. Additional acceptance criteria
- Verify email, MFA, session revocation, tenant isolation and direct endpoint authorization; test staff role boundaries.
- Verify partial exports, concurrent credit reservation, payment approval, coupon redemption, free regeneration and failure retries without duplicate charges.
- Verify provider quota exhaustion, real-time ticket access, private attachments, scheduled bilingual articles and audit redaction.
- Verify account deletion cancellation window and backup restoration; test both languages, themes, mobile/tablet/desktop, keyboard and reduced motion.

## 11. Specification map and decision provenance
DESIGN_SYSTEM.md, UI.md, UX.md, ANIMATIONS.md, RESPONSIVE.md and ADMIN_PANEL.md define detailed interface and operational behavior. ADMIN_PANEL.md documents delegated defaults including Operations role, no impersonation, coupon non-stacking and manual payment states. DATABASE-v1.0.md, ARCHITECTURE.md, AGENTS.md, IMPLEMENTATION_PLAN.md and TESTING.md define the corresponding persistence, architecture, workflow, sequencing and verification specifications.

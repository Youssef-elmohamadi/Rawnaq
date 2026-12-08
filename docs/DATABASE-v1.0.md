# Rawnaq — Database specification v1.0
Status: delegated logical design; implementation and migrations not yet verified.
References: REQUIREMENTS-v0.3.md, ADMIN_PANEL.md, UI.md, UX.md.

## Conventions
MySQL/InnoDB, utf8mb4, EF Core migrations. Use BIGINT surrogate primary keys, UTC DATETIME(6), explicit foreign keys and bounded VARCHAR codes. Money DECIMAL(19,4) with ISO currency; credits BIGINT in smallest configured unit. Never use floating point for balances. All tenant-owned rows carry AccountId; composite unique keys (AccountId, Id) and composite foreign keys enforce same-tenant relationships. Derive tenant from authenticated identity, not request input. Use optimistic concurrency version counters for editable records. Required fields NOT NULL unless explicitly optional; timestamps CreatedAt and UpdatedAt where mutable. Secrets in protected secret storage, not business tables.

## Logical schema
Each line identifies a table and its main fields beyond Id; FK names refer to the corresponding entity. UQ means unique constraint. Identity tables follow ASP.NET Core Identity mappings.

### Identity and lifecycle
- Account: Status, CreatedAt, DeletionRequestedAt?, DeleteAfter?, DeletedAt?.
- User: Kind (merchant or staff), Identity fields, DisplayName, Status, Locale, Theme, OnboardingCompletedAt?. Unique normalized email; verified email required. Merchant accounts are reached through MerchantMembership. Staff MFA mandatory, merchant optional.
- AccountSession: UserId (FK), unique hash of a random ticket identifier, CreatedAtUtc, LastActiveAtUtc, ExpiresAtUtc, RevokedAtUtc?, and coarse Device and Browser labels. The ticket secret and full user agent are excluded. Each session belongs to one Identity user and is removed on user deletion.
- PasswordRecoveryRequest: UserId (FK), unique token digest, security stamp at issue, RequestedAtUtc, ExpiresAtUtc and ClosedAtUtc?. Index by user and request time. Closing and revocation accompany the password update in one transaction. No raw recovery token is stored.
- Role, Permission, UserRole, RolePermission, UserPermission: unique association pairs; explicit permission overrides audited, default deny; no self-escalation. Separate staff from merchant authorization.
- Phase 2.5.1 maps platform memberships to AspNetRoles and AspNetUserRoles. Store platform permission codes, role associations, audited individual allow/deny decisions and the singleton initialization/concurrency guard separately. Store the latest sensitive verification in a one-to-one record referencing the server session.
- Phase 2.6 wraps the Identity authenticator-key token with Data Protection bound to the user ID. Store accepted authenticator proof hashes with a timestamp, single-use recovery code hashes, and one pending staff enrollment-code hash per user with expiry. Serialize proof consumption and credential changes on the identity row. Record enrollment, recovery, rebinding, regeneration and disable events as security audit records without secrets. The schema migration is explicit and key sealing is an interactive maintenance step. Downgrading drops the phase-specific audit, proof and code tables and does not undo key sealing.
- MerchantMembership (AccountId, UserId, Role, Status, permission version, lifecycle dates) is unique per account and user, with one protected active Owner per account. MerchantInvitation stores AccountId, normalized email, target role, token digest, expiry, status and actor references. Credit purchase and consumption grants are account-scoped. Preserve membership history needed for audit, subject to privacy requirements.
- The additive `MerchantTeamMemberships` migration checks legacy owner uniqueness before creating the team tables. It keeps `AspNetUsers.AccountId` intact. Its rollback stops if it finds team invitations, audit history, or membership state that cannot be represented by the legacy mapping. The independent purchase and consumption flags are scoped to a membership.
- `MerchantInvitationOutbox` stores one protected payload per pending invitation and records its digest, attempt count, next availability and expiring lease. It commits with the invitation. `MerchantTenantMembershipCutover` preflights the owner and legacy membership mappings and removes the old account foreign key and column in a single ALTER. Rollback requires an unambiguous single membership per merchant identity. Preserve a pre-cutover backup before deploying.
- AccountDeletionRequest: unique typed target (personal identity or merchant account), RequestedBy, RequestedAtUtc and ExecuteAfterUtc. The 14-day window applies to both targets. Cancellation releases the active record; the audit log keeps the action. An elapsed deadline leaves the request held for approved policy. Final execution and its receipt are deferred.
- Phase 2.7 adds merchant display name, email-change requests keyed per user with unique proof digests, and a leased account email outbox whose destination and link are protected by Data Protection. Confirmation updates the address and queues the previous-address security notice transactionally. Preferences are uniquely keyed by user, optional event and channel. Mandatory security events are outside preference controls.

### Catalog and assets
- Store: AccountId, Name, Platform, PublicUrl?, Status.
- BrandProfile: AccountId, StoreId, Version, SettingsJson, Source, ConfirmedAt?; UQ(StoreId, Version).
- Project: AccountId, StoreId, Name, Status, BrandProfileId, ProcessingSettingsSnapshot, PauseRequestedAt?, ProcessingEndedAt?.
- Asset: AccountId, ObjectKey, MimeType, SizeBytes, Sha256, ScanStatus, Purpose, RetentionExpiresAt?, DeletedAt?; UQ(ObjectKey). Private Local Storage in development and Cloudflare R2 in production behind IFileStorage; short-lived authorized download links; no binary blobs in MySQL by default.
- ProjectImport: AccountId, ProjectId, AssetId, MappingJson, Status, ValidationSummaryJson.
- Product: AccountId, ProjectId, ImportId, SourceRowKey, ExternalProductId?, SKU?, OriginalDataJson, Status; UQ(ImportId, SourceRowKey). Preserve original values; SKU not globally unique.
- ProductImage: AccountId, ProductId, OriginalAssetId, Position.
- ProductVersion: AccountId, ProductId, Version, ArabicDescription, EnglishDescription, DataJson, QualityScore?, QualityDetailsJson, CreatedBy?; UQ(ProductId, Version).
- ProductImageVersion: AccountId, ProductImageId, AssetId, Version, SettingsJson; UQ(ProductImageId, Version).
- ProductReview: AccountId, ProductId, ProductVersionId, ReviewerId, ReviewedAt, Status; ProductReviewImage links exact selected image versions. Validate all belong to reviewed product. New edits require review of the new selection.

### Processing and providers
- ProcessingBatch: AccountId, ProjectId, Status, SettingsSnapshot, StartedAt?, FinishedAt?.
- ProcessingOperation: AccountId, BatchId, ProductId, ProductImageId?, ServiceCode, Status, IdempotencyKey, RateSnapshot (immutable accepted price and rate version), ReservationId?, ResultVersionId?, ErrorCode?; UQ(AccountId, IdempotencyKey). One logical operation per billable output.
- ProcessingAttempt: AccountId, OperationId, AttemptNo, ProviderId, Status, StartedAt, FinishedAt?, SanitizedError?, ProviderRequestRef?; UQ(OperationId, AttemptNo).
- ProcessingWorkItem: OperationId, State, AvailableAt, LeaseUntil?, LeaseToken?, AttemptCount; unique operation; Hangfire dispatches jobs while the application owns work state, lease recovery and fencing against stale completion. Pause stops new scheduling, not already running calls.
- Provider: Name, ServiceCode, Enabled, Priority, SecretReference, CommercialTermsVerifiedAt?, PaidAllowed, HealthStatus.
- ProviderQuota: ProviderId, WindowStart, WindowEnd, LimitUnits, ReservedUnits, UsedUnits; UQ(ProviderId, WindowStart, ServiceCode) with ServiceCode included in row.
- ProviderUsage: AttemptId, ProviderId, Units, EstimatedCost?, Currency?, RecordedAt; UQ(AttemptId). Unknown cost stays null. Reserve quota atomically before calls; pause or approved eligible fallback only, no automatic paid activation.

### Credits and payments
- CreditWallet: AccountId UQ, Balance, ReservedBalance, Version; enforce Balance >= ReservedBalance >= 0.
- CreditReservation: AccountId, WalletId, OperationId, Amount, State, ExpiresAt?; UQ(OperationId). Release only after terminal outcome or safe lease reconciliation.
- CreditTransaction: AccountId, WalletId, Type, SignedAmount, OperationRef, IdempotencyKey, Reason, ActorId?, CreatedAt; UQ(WalletId, IdempotencyKey). Immutable ledger; corrections via compensating entries.
- ServiceRate: ServiceCode, Version, CreditUnits, EffectiveAt, Enabled; UQ(ServiceCode, Version). Snapshot rate at confirmation.
- TrialEntitlement: AccountId UQ, ProductLimit (3), ReservedProducts, UsedProducts; TrialProduct: AccountId, ProductId, State, UQ(AccountId, ProductId). Enforce quota atomically; enforce three products, three original images per product and nine total per eligible account. TrialImage tracks a stable original image identity and reserved/used state, unique within its trial product. Atomically enforce all caps, deduplicate retries and release unused reservations after technical failure.
- RegenerationEntitlement: AccountId, ProductId, ProductImageId?, ServiceCode, AssetScopeKey, FreeUsed, ReservedOperationId?; UQ(AccountId, AssetScopeKey, ServiceCode). First successful regeneration free; failures do not consume entitlement.
- Package: Name, CreditUnits, Price, Currency, Version, Enabled.
- ManualPaymentRequest: AccountId, PackageId, PackageSnapshot, AmountDue, Currency, Status, EvidenceAssetId?, PaymentMethodId?, PaymentReference?, NormalizedPaymentReference?, VerifiedBy?, VerifiedAt?, CreditTransactionId?. PaymentMethod identifies an approved channel and any applicable provider/settlement scope. Require method and normalized reference before approval. Enforce uniqueness of the verified reference within its method/provider scope and uniqueness of the grant transaction. No online gateway.
- Coupon: NormalizedCode UQ, Type, Value, Currency?, StartsAt, EndsAt?, GlobalLimit?, PerAccountLimit?, Enabled, EligibilityJson.
- CouponRedemption: CouponId, AccountId, PaymentRequestId?, State, BenefitSnapshot, IdempotencyKey UQ; enforce limits transactionally; no stacking by default. Free-credit redemption uses ledger.

### Exports
- ExportPlatform: Code UQ, DisplayName, Priority (Salla, Zid, Shopify).
- ExportTemplateVersion: PlatformId, Version, OfficialSourceReference, ValidationStatus, ValidationEvidenceRef?; UQ(PlatformId, Version). Record verified required fields, languages, variants, image handling and create/update behavior.
- Export: AccountId, ProjectId, PlatformId, TemplateVersionId, Status, AdapterVersion, AssetId?, CreatedAt, CompletedAt?, ErrorCode?. Enforce template/platform consistency and retain result metadata after file expiry subject to privacy and account deletion.
- ExportItem: AccountId, ExportId, ProductId, ProductVersionId, ReviewId, SnapshotJson; UQ(ExportId, ProductId).
- ExportItemImage: ExportItemId, ProductImageVersionId, Position; same tenant and product constraints. Only completed reviewed products eligible; partial exports and free re-export supported. Validate the actual template for each platform before release. Enhanced images remain independently downloadable through tenant-authorized access during retention.

### Support, content and notifications
- Ticket: AccountId, CreatedBy, AssignedStaffId?, ProjectId?, ExportId?, Subject, Status, LastMessageAt. States Open, WaitingForSupport, WaitingForCustomer, Resolved, Closed.
- TicketMessage: AccountId, TicketId, SenderId, Body, CreatedAt; TicketAttachment: AccountId, MessageId, AssetId. Private authorized access; support access case-linked and audited.
- TicketInternalNote: AccountId, TicketId, StaffAuthorId, Body, CreatedAt. Staff-only reads and writes. Exclude from merchant queries, exports and SignalR payloads.
- TicketStatusHistory: AccountId, TicketId, FromStatus, ToStatus, ActorId, ChangedAt. Record atomically with the ticket transition and enforce same-tenant ticket references for history and notes.
- Notification: UserId, Type, PayloadJson, CreatedAt, ReadAt?; NotificationPreference: UserId, EventType, Channel, Enabled, UQ(UserId, EventType, Channel).
- EmailOutbox: UserId, EventKey UQ, Template, PayloadJson, Status, AvailableAt, LeaseUntil?, AttemptCount, SentAt?. Batch-level processing emails; SignalR only after commit, durable records remain source of truth.
- Article: AuthorId, Status, PublishAt?, CoverAssetId?, PublishedAt?; ArticleTranslation: ArticleId, Locale, Slug, Title, Excerpt, Body, SeoTitle, SeoDescription; UQ(ArticleId, Locale), UQ(Locale, Slug). Category, CategoryTranslation, ArticleCategory with unique association pairs. Public assets separated from tenant assets.

### Administration and recovery
- AuditLog: ActorUserId?, Action, EntityType, EntityId, AccountId?, BeforeJson, AfterJson, Reason?, CorrelationId, CreatedAtUtc. Append-only application access; redact secrets and unnecessary personal data.
- SystemSetting: Key UQ, ValueJson, Version, UpdatedBy. No secrets.
- BackupRun: StartedAt, FinishedAt?, Status, EncryptedLocationRef, Checksum?, ExpiresAt; RestoreTest: BackupRunId, TestedAt, Status, Summary. Actual backups every 24h, seven-day retention in separate encrypted storage; test isolated restore including object assets and consistency manifest.

## Transaction boundaries
Reserve credits by locking wallet row, checking available balance and inserting unique reservation in one transaction. Successful operation commits result reference, settlement ledger entry and wallet update atomically; technical failure releases reservation without charge. Retries reuse logical operation key; reconciliation handles ambiguous provider responses without blind duplicate paid calls. Authorized Finance approval locks the request and wallet, verifies state and reference, grants automatically exactly once and records audit in the same transaction. Independent adjustments require Super Admin and audited ledger entries. Settle processing at the accepted price even when rates change. Coupon counters and trial/free regeneration entitlements use row locks or atomic conditional updates. Outbox writes commit with domain changes; consumers deduplicate event keys.

## Indexes and integrity
Index all foreign keys; composite indexes on (AccountId, Status, CreatedAt) for projects, exports, payments and tickets; (AccountId, ProjectId, SKU) for product lookup; (State, AvailableAt) for work items/outbox; (ProviderId, RecordedAt) for usage; (ActorUserId, CreatedAtUtc) and (AccountId, CreatedAtUtc) for audit. Add pagination tie-breaker Id. Use RESTRICT for ledger, audit and immutable history; cascade only pure association rows after review. Validate JSON schemas in application. No unbounded list queries. Reports separate cash receipts, credits granted/consumed and estimated provider costs; do not sum currencies without explicit conversion.

## Privacy and lifecycle
Deletion request revocable for 14 days; warn about remaining credits. On execution revoke sessions, stop new work, reconcile active reservations, remove or anonymize tenant data and objects except legally required records. Refund handling and retention durations require legal approval. Backups expire normally; restored systems must reapply deletion records before serving traffic. Restrict production access and log sensitive admin actions. Keep customer assets private by default and validate image access per platform. Persist project processing completion and the effective expiry for product files and images, defaulting to 30 days after processing ends. Super Admin can modify the retention duration with audit. Track notice and cleanup outcomes with unique operation keys. Record the expiry associated with each notice, and retain metadata for idempotent retries and access checks. Hangfire schedules seven-day and 24-hour notices and retries cleanup. Recheck active project state before removing any object. Expire file availability while preserving project and financial records subject to privacy and account-deletion policy.

## Verification gates
Test tenant cross-access including composite FK violations, concurrent reservations, duplicate callbacks and retries, payment approval races, coupon limits, trial and regeneration limits, quota exhaustion, partial export version integrity, private attachments, scheduled articles, audit redaction, deletion cancellation and isolated restore. Run migrations against a disposable MySQL database, verify constraints/indexes and rollback or forward recovery. Exact EF and Hangfire storage provider/version, hosting, privacy-related retention and pricing remain open; no production migration authorized by this document.

## Decision provenance
This is the canonical logical persistence specification. Delegated defaults: BIGINT keys, private object storage, Hangfire dispatch with durable leased business work, explicit immutable review snapshots and ledger transaction boundaries. No schema has been deployed or tested.

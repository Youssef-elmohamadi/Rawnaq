# StoreFlow — Database specification v1.0
Status: delegated logical design; implementation and migrations not yet verified.
References: REQUIREMENTS-v0.3.md, ADMIN_PANEL.md, UI.md, UX.md.

## Conventions
MySQL/InnoDB, utf8mb4, EF Core migrations. Use BIGINT surrogate primary keys, UTC DATETIME(6), explicit foreign keys and bounded VARCHAR codes. Money DECIMAL(19,4) with ISO currency; credits BIGINT in smallest configured unit. Never use floating point for balances. All tenant-owned rows carry AccountId; composite unique keys (AccountId, Id) and composite foreign keys enforce same-tenant relationships. Derive tenant from authenticated identity, not request input. Use optimistic concurrency version counters for editable records. Required fields NOT NULL unless explicitly optional; timestamps CreatedAt and UpdatedAt where mutable. Secrets in protected secret storage, not business tables.

## Logical schema
Each line identifies a table and its main fields beyond Id; FK names refer to the corresponding entity. UQ means unique constraint. Identity tables follow ASP.NET Core Identity mappings.

### Identity and lifecycle
- Account: Status, CreatedAt, DeletionRequestedAt?, DeleteAfter?, DeletedAt?.
- User: AccountId? (null for staff), Identity fields, DisplayName, Status, Locale, Theme, OnboardingCompletedAt?. Unique normalized email; verified email required. Staff MFA mandatory, merchant optional.
- Role, Permission, UserRole, RolePermission, UserPermission: unique association pairs; explicit permission overrides audited, default deny; no self-escalation. Separate staff from merchant authorization.
- AccountDeletionRequest: AccountId, RequestedBy, RequestedAt, ExecuteAfter, Status, CancelledAt?, CompletedAt?. One active request per account, 14-day cancellation window.

### Catalog and assets
- Store: AccountId, Name, Platform, PublicUrl?, Status.
- BrandProfile: AccountId, StoreId, Version, SettingsJson, Source, ConfirmedAt?; UQ(StoreId, Version).
- Project: AccountId, StoreId, Name, Status, BrandProfileId, ProcessingSettingsSnapshot, PauseRequestedAt?.
- Asset: AccountId, ObjectKey, MimeType, SizeBytes, Sha256, ScanStatus, Purpose, DeletedAt?; UQ(ObjectKey). Private storage, short-lived authorized download links; no binary blobs in MySQL by default.
- ProjectImport: AccountId, ProjectId, AssetId, MappingJson, Status, ValidationSummaryJson.
- Product: AccountId, ProjectId, ImportId, SourceRowKey, ExternalProductId?, SKU?, OriginalDataJson, Status; UQ(ImportId, SourceRowKey). Preserve original values; SKU not globally unique.
- ProductImage: AccountId, ProductId, OriginalAssetId, Position.
- ProductVersion: AccountId, ProductId, Version, ArabicDescription, EnglishDescription, DataJson, QualityScore?, QualityDetailsJson, CreatedBy?; UQ(ProductId, Version).
- ProductImageVersion: AccountId, ProductImageId, AssetId, Version, SettingsJson; UQ(ProductImageId, Version).
- ProductReview: AccountId, ProductId, ProductVersionId, ReviewerId, ReviewedAt, Status; ProductReviewImage links exact selected image versions. Validate all belong to reviewed product. New edits require review of the new selection.

### Processing and providers
- ProcessingBatch: AccountId, ProjectId, Status, SettingsSnapshot, StartedAt?, FinishedAt?.
- ProcessingOperation: AccountId, BatchId, ProductId, ProductImageId?, ServiceCode, Status, IdempotencyKey, RateSnapshot, ReservationId?, ResultVersionId?, ErrorCode?; UQ(AccountId, IdempotencyKey). One logical operation per billable output.
- ProcessingAttempt: AccountId, OperationId, AttemptNo, ProviderId, Status, StartedAt, FinishedAt?, SanitizedError?, ProviderRequestRef?; UQ(OperationId, AttemptNo).
- JobQueue: OperationId, State, AvailableAt, LeaseUntil?, LeaseToken?, AttemptCount; unique operation; lease recovery and fencing prevent stale completion. Pause stops new scheduling, not already running calls.
- Provider: Name, ServiceCode, Enabled, Priority, SecretReference, CommercialTermsVerifiedAt?, PaidAllowed, HealthStatus.
- ProviderQuota: ProviderId, WindowStart, WindowEnd, LimitUnits, ReservedUnits, UsedUnits; UQ(ProviderId, WindowStart, ServiceCode) with ServiceCode included in row.
- ProviderUsage: AttemptId, ProviderId, Units, EstimatedCost?, Currency?, RecordedAt; UQ(AttemptId). Unknown cost stays null. Reserve quota atomically before calls; pause or approved eligible fallback only, no automatic paid activation.

### Credits and payments
- CreditWallet: AccountId UQ, Balance, ReservedBalance, Version; enforce Balance >= ReservedBalance >= 0.
- CreditReservation: AccountId, WalletId, OperationId, Amount, State, ExpiresAt?; UQ(OperationId). Release only after terminal outcome or safe lease reconciliation.
- CreditTransaction: AccountId, WalletId, Type, SignedAmount, OperationRef, IdempotencyKey, Reason, ActorId?, CreatedAt; UQ(WalletId, IdempotencyKey). Immutable ledger; corrections via compensating entries.
- ServiceRate: ServiceCode, Version, CreditUnits, EffectiveAt, Enabled; UQ(ServiceCode, Version). Snapshot rate at confirmation.
- TrialEntitlement: AccountId UQ, ProductLimit (3), ReservedProducts, UsedProducts; TrialProduct: AccountId, ProductId, State, UQ(AccountId, ProductId). Enforce quota atomically; exact trial image limit pending.
- RegenerationEntitlement: AccountId, ProductId, ProductImageId?, ServiceCode, AssetScopeKey, FreeUsed, ReservedOperationId?; UQ(AccountId, AssetScopeKey, ServiceCode). First successful regeneration free; failures do not consume entitlement.
- Package: Name, CreditUnits, Price, Currency, Version, Enabled.
- ManualPaymentRequest: AccountId, PackageId, PackageSnapshot, AmountDue, Currency, Status, EvidenceAssetId?, PaymentReference?, VerifiedBy?, VerifiedAt?, CreditTransactionId?; unique verified payment reference within payment method, unique grant transaction. No online gateway.
- Coupon: NormalizedCode UQ, Type, Value, Currency?, StartsAt, EndsAt?, GlobalLimit?, PerAccountLimit?, Enabled, EligibilityJson.
- CouponRedemption: CouponId, AccountId, PaymentRequestId?, State, BenefitSnapshot, IdempotencyKey UQ; enforce limits transactionally; no stacking by default. Free-credit redemption uses ledger.

### Exports
- Export: AccountId, ProjectId, TargetPlatform, Status, AdapterVersion, AssetId?, CreatedAt, CompletedAt?, ErrorCode?.
- ExportItem: AccountId, ExportId, ProductId, ProductVersionId, ReviewId, SnapshotJson; UQ(ExportId, ProductId).
- ExportItemImage: ExportItemId, ProductImageVersionId, Position; same tenant and product constraints. Only completed reviewed products eligible; partial exports and free re-export supported. Validate real Salla template before release.

### Support, content and notifications
- Ticket: AccountId, CreatedBy, AssignedStaffId?, ProjectId?, ExportId?, Subject, Status, LastMessageAt. States Open, WaitingForSupport, WaitingForCustomer, Resolved, Closed.
- TicketMessage: AccountId, TicketId, SenderId, Body, CreatedAt; TicketAttachment: AccountId, MessageId, AssetId. Private authorized access; support access case-linked and audited.
- Notification: UserId, Type, PayloadJson, CreatedAt, ReadAt?; NotificationPreference: UserId, EventType, Channel, Enabled, UQ(UserId, EventType, Channel).
- EmailOutbox: UserId, EventKey UQ, Template, PayloadJson, Status, AvailableAt, LeaseUntil?, AttemptCount, SentAt?. Batch-level processing emails; SignalR only after commit, durable records remain source of truth.
- Article: AuthorId, Status, PublishAt?, CoverAssetId?, PublishedAt?; ArticleTranslation: ArticleId, Locale, Slug, Title, Excerpt, Body, SeoTitle, SeoDescription; UQ(ArticleId, Locale), UQ(Locale, Slug). Category, CategoryTranslation, ArticleCategory with unique association pairs. Public assets separated from tenant assets.

### Administration and recovery
- AuditLog: ActorUserId?, Action, EntityType, EntityId, AccountId?, BeforeJson, AfterJson, Reason?, CorrelationId, CreatedAtUtc. Append-only application access; redact secrets and unnecessary personal data.
- SystemSetting: Key UQ, ValueJson, Version, UpdatedBy. No secrets.
- BackupRun: StartedAt, FinishedAt?, Status, EncryptedLocationRef, Checksum?, ExpiresAt; RestoreTest: BackupRunId, TestedAt, Status, Summary. Actual backups every 24h, seven-day retention in separate encrypted storage; test isolated restore including object assets and consistency manifest.

## Transaction boundaries
Reserve credits by locking wallet row, checking available balance and inserting unique reservation in one transaction. Successful operation commits result reference, settlement ledger entry and wallet update atomically; technical failure releases reservation without charge. Retries reuse logical operation key; reconciliation handles ambiguous provider responses without blind duplicate paid calls. Payment approval locks request and wallet, verifies state and reference, grants exactly once, records audit in same transaction. Coupon counters and trial/free regeneration entitlements use row locks or atomic conditional updates. Outbox writes commit with domain changes; consumers deduplicate event keys.

## Indexes and integrity
Index all foreign keys; composite indexes on (AccountId, Status, CreatedAt) for projects, exports, payments and tickets; (AccountId, ProjectId, SKU) for product lookup; (State, AvailableAt) for queues/outbox; (ProviderId, RecordedAt) for usage; (ActorUserId, CreatedAtUtc) and (AccountId, CreatedAtUtc) for audit. Add pagination tie-breaker Id. Use RESTRICT for ledger, audit and immutable history; cascade only pure association rows after review. Validate JSON schemas in application. No unbounded list queries. Reports separate cash receipts, credits granted/consumed and estimated provider costs; do not sum currencies without explicit conversion.

## Privacy and lifecycle
Deletion request revocable for 14 days; warn about remaining credits. On execution revoke sessions, stop new work, reconcile active reservations, remove or anonymize tenant data and objects except legally required records. Refund handling and retention durations require legal approval. Backups expire normally; restored systems must reapply deletion records before serving traffic. Restrict production access and log sensitive admin actions. No customer assets exposed through public URLs by default; export image access requirements must be validated with Salla.

## Verification gates
Test tenant cross-access including composite FK violations, concurrent reservations, duplicate callbacks and retries, payment approval races, coupon limits, trial and regeneration limits, quota exhaustion, partial export version integrity, private attachments, scheduled articles, audit redaction, deletion cancellation and isolated restore. Run migrations against a disposable MySQL database, verify constraints/indexes and rollback or forward recovery. Exact EF provider/version, hosting, storage, retention and pricing remain open; no production migration authorized by this document.

## Decision provenance
This replaces the earlier partial DATABASE.md design for planning purposes. Delegated defaults: BIGINT keys, private object storage, durable leased queue, explicit immutable review snapshots and ledger transaction boundaries. No schema has been deployed or tested. Original draft retained separately.

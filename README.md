# رونق | Rawnaq

منتجاتك برونق جديد

Rawnaq is a bilingual catalog-processing platform. Phase 1 provides the Razor Pages and testing foundation. See the [project specifications](docs/README.md) and [implementation plan](docs/IMPLEMENTATION_PLAN.md).

## Run locally

Use the .NET 10 SDK specified in [global.json](global.json). Build the shared frontend assets before launching the web app. The running web app serves the built assets locally and starts without MySQL, Docker or a Node.js process.

If the verified SDK was extracted into .local-tools/dotnet in this workspace, use its dotnet executable or put that directory first on PATH for the current shell.

~~~powershell
Push-Location src/Rawnaq.Web
npm ci
npm run build
Pop-Location
dotnet restore Rawnaq.slnx
dotnet run --project src/Rawnaq.Web --no-launch-profile -- --urls http://127.0.0.1:5080
~~~

Open http://127.0.0.1:5080 and use the language buttons to switch between Arabic and English. The form checks localized input validation without saving data. The liveness endpoint is /health/live. Readiness at /health/ready returns HTTP 503 until MySQL is configured and reachable.

Set ConnectionStrings:Rawnaq in ASP.NET Core User Secrets for Development or provide ConnectionStrings__Rawnaq through the environment. Select Development through ASPNETCORE_ENVIRONMENT when using User Secrets with the launch command above. Store real connection values outside this repository. Use an isolated MySQL 8.4 LTS database for verification. The application does not create or migrate a database in this phase.

## Verify

~~~powershell
dotnet restore Rawnaq.slnx
dotnet build Rawnaq.slnx --no-restore -warnaserror
dotnet test Rawnaq.slnx --no-build --no-restore
~~~

Install Playwright Chromium with the generated script after the first build and before running the browser suite.

~~~powershell
./tests/Rawnaq.EndToEndTests/bin/Debug/net10.0/playwright.ps1 install chromium
~~~

An installed Microsoft Edge or Google Chrome can also run the browser suite. Set RAWNAQ_TEST_BROWSER to msedge or chrome in the test environment.

Supply RAWNAQ_TEST_MYSQL through the test environment to run the connection integration check against disposable MySQL. The suite reports unavailable external prerequisites as skipped tests.

## Shared UI

The asset build uses Node.js 24.23.0 and npm 11.21.3. Run `npm run watch` from `src/Rawnaq.Web` during CSS work. The build emits assets in `wwwroot/generated`. Include them when publishing and rebuild them from the lockfile in a fresh checkout. Original brand files stay in Brand; the web project contains byte-for-byte copies of the approved logos and favicons it uses.

In Development, open `/DesignSystem` for the component showcase, validation examples and layout previews. Staging and Production return 404 for both `/DesignSystem` and `/Development/Navigation`. Set RAWNAQ_UI_SCREENSHOTS to an output directory to capture the Playwright viewport/language/theme matrix.

- Set `Layout` to `_PublicLayout`, `_AuthenticationLayout`, `_CustomerLayout` or `_AdministrationLayout`. The root layout renders locale, direction, brand and theme preferences. Shell navigation can be passed as a list of BreadcrumbSpec in `ViewData["ShellLinks"]`.
- Import user-facing strings through the shared Razor `Text` localizer and add keys in both SharedResources files. For example, render a secondary button with `<partial name="Components/_Button" model='new ButtonSpec(Text["Ui.Apply"], ButtonVariant.Secondary)' />`.
- Choose component models in `src/Rawnaq.Web/Presentation/UiModels.cs` for fields, choices, tables, feedback, dialogs and progress. Use semantic HTML and the shared classes for cards, badges and any Razor-bound fields. Pair `_ValidationSummary` with `asp-validation-for` and a matching `aria-describedby`. A form marked `data-single-submit` blocks duplicate client submissions while retaining server-side validation and anti-forgery protection.
- Supply a real progress value when it is known and omit it for an indeterminate state. Shared colors, type, spacing and motion live in `Frontend/site.css`. Add icons to the build allowlist and use the shared icon partial to preserve contrast and RTL behavior.

## Identity foundation

Use a separate rawnaq_dev database for development and rawnaq_identity_test for the identity integration suite. Keep rawnaq_test available for the Phase 1 connection probe. Give the runtime account data privileges scoped to its database and use a distinct account for migration DDL.

Restore the pinned local tooling with `dotnet tool restore`. The web host never applies migrations automatically. To review InitialIdentity without connecting, generate its SQL with `dotnet ef migrations script 0 InitialIdentity --project src/Rawnaq.Infrastructure --startup-project src/Rawnaq.Web`.

Set RAWNAQ_IDENTITY_MIGRATION_MYSQL and RAWNAQ_IDENTITY_TEST_MYSQL only in the verification process for an isolated rawnaq_identity_test database on 127.0.0.1:3307. The database integration test applies, rolls back and reapplies InitialIdentity. Use a disposable database because the rollback removes its Identity tables. Keep all three connection settings outside the repository. Registration, sign-in and MFA enrollment screens are outside this foundation.

For a second disposable MySQL instance, explicitly set `RAWNAQ_IDENTITY_TEST_PORT` to its private-range port (49152–65535). The integration test guard still requires loopback, the exact `rawnaq_identity_test` database, and dedicated credentials.

## Registration and email verification

The registration routes are /Account/Register, /Account/CheckEmail, /Account/Resend and /Account/Confirm. Testing can use demonstrative legal documents at /Account/TestLegal. Outside Testing, configure approved HTTPS document links and their version identifiers in Registration:TermsUrl, Registration:TermsVersion, Registration:PrivacyUrl and Registration:PrivacyVersion, plus the trusted HTTPS Registration:PublicOrigin. Production registration stays unavailable until an approved email implementation is configured.

In Development and Testing the default mail implementation writes private test messages outside the web root, in the current user's LocalApplicationData directory under Rawnaq/VerificationMail. Use synthetic recipients for local pickup. The confirmation URL carries a 24-hour token in a fragment. A CSRF-protected POST stages it in an encrypted Secure, HttpOnly session cookie scoped to the confirmation route. The visible URL carries an opaque flow identifier so language and appearance changes preserve pending confirmation. The app does not log the token, and the outbox stores delivery metadata only. Failed pickup remains recorded and another eligible resend can create a delivery attempt. Production background delivery, automatic retries and persistent protected Data Protection keys are release prerequisites.

The registration integration suite uses the same isolated rawnaq_identity_test target and separate DDL/runtime credentials. It applies, rolls back and reapplies RegistrationAndEmailVerification. The live Playwright test uses the same isolated database and the real local mailbox with a synthetic recipient. It cleans up its account and mail file when done. Set RAWNAQ_REGISTRATION_SCREENSHOTS to a local output directory to capture the separate Playwright page matrix, which uses a fake registration port.

## Login and session management

Merchant sign-in is at `/Account/Login`, staff sign-in at `/Admin/Login`, and session management at `/Account/Sessions`. Staff require MFA and can enroll through `/Account/TwoFactor` using a one-time enrollment code issued by a recently reverified Super Admin. Merchants manage optional MFA on the same page. Logout and session revocation are POST actions in the session screen. Merchant “Remember me” keeps the cookie across browser restarts within the same eight-hour limit.

The live session integration test executes the `ServerAccountSessions` migration cycle on `rawnaq_identity_test` using the separately scoped credentials documented above. Set `RAWNAQ_SESSION_SCREENSHOTS` to a local output directory for Playwright screenshots. Migrations run explicitly. Provision protected persistent Data Protection keys before production release.

Password recovery starts at `/Account/Password/forgot`. The emailed link opens `/Account/Password/reset`, and authenticated users can change their password at `/Account/Password/change`. The development sender uses the same local mailbox as email verification. Set `RAWNAQ_RECOVERY_SCREENSHOTS` to capture recovery screenshots in the Playwright integration run.

## Platform staff access

Staff with the required policies can use `/Admin/Staff` and `/Admin/Audit`. A staff access change requires password and authenticator verification on the current session within five minutes. It revokes the affected employee's sessions and appends an audit event.

After the approved database has the `RolesPermissionsAndAudit` migration, initialize the first Super Admin from a private interactive terminal with `dotnet run --project src/Rawnaq.Web --no-launch-profile -- --platform-bootstrap`. Configure its restricted connection outside Git and confirm the database name at the prompt. Use a verified, MFA-enrolled staff identity or the interactive new-identity option with a configured mail provider and an authenticator. The default local mail sender is available only in Development and Testing. Production preparation requires an approved email provider or an already verified and MFA-enrolled staff identity. Never pass credentials as command arguments or redirect the bootstrap console.

For local provisioning with the development mailbox, set `ASPNETCORE_ENVIRONMENT` to `Development` in the terminal before running the command and confirm `rawnaq_dev` at the prompt. For a new identity, retrieve the email proof from the private local mailbox, enroll the authenticator with the key shown in the interactive terminal, and enter its current code. Starting the web host by itself does not run the command.

The current bootstrap requires `TwoFactorAuthentication` in addition to the platform permissions migration. For an existing installation, after applying the approved MFA migration, use the same protected, persistent Data Protection key ring and application identity as the web host. Pause web traffic and run `dotnet run --project src/Rawnaq.Web --no-launch-profile -- --seal-authenticators` in a private terminal with the protected settings for the intended database. Confirm the exact database at the prompt. The command wraps legacy authenticator keys without displaying them. The web app rejects unprotected legacy keys. Keep a protected, tested backup of the database and key ring before the transition.

Save the ten recovery codes generated by enrollment or by the management page. Staff who set up an authenticator through the bootstrap command should generate their recovery codes at `/Account/TwoFactor` after signing in. Password and a valid recovery code grant access only to authenticator replacement. If both the device and recovery codes are lost, contact support for an identity case. An exceptional identity review process requires separate approval before it can change access.

After an approved application of `AccountSettingsAndDeletion` (applied on `rawnaq_dev` with pre-migration isolated backup verification), personal settings are available at `/Account/Settings` and merchant settings at `/Account/TenantSettings/{tenantId}`. The Development and Testing mail provider delivers email-change confirmation and the previous-address security notice to the private local mailbox. Both account-deletion request types have a 14-day cancellation window. Elapsed requests are held pending the approved legal and financial policies, and a tenant request blocks permission to start credit-consuming work while it remains open. Production release still requires approved legal documents and retention/refund execution policies, an approved email provider with operational alerting for exhausted outbox deliveries, a persistent shared Data Protection key ring, trusted proxy settings for rate limiting, and completion of the Phase 2.8 security audit.

## Merchant teams

After applying the approved merchant team migrations on the intended environment, a merchant can open `/Account/Scopes` from the sessions page. The selected account stays in the URL, so simultaneous tabs can work in separate accounts. Owners and authorized managers can invite people to the team. A recipient opens the private email link, then accepts using the matching existing merchant identity or creates an independent identity without a new merchant account. Invited users do not receive an additional wallet or trial.

Invitation delivery uses a transactional MySQL outbox and Data Protection. The worker retries the same link after a delivery failure or an expired worker lease. The development mailbox uses the per-link delivery key for deduplication while the message file is present. Production instances need a persistent shared key ring and an approved mail provider. A resend by the Owner or an authorized Manager replaces the link and its pending delivery. Acceptance, cancellation and expiry stop future attempts.

The development database has `MerchantTeamMemberships`, `MerchantInvitationOutbox` and `MerchantTenantMembershipCutover` applied. Account writes use merchant memberships. The pre-cutover backup was verified by an isolated restore and is retained outside Git.

For Visual Studio, stop the running debug instance, select Rawnaq.Web as startup project, and rebuild before launching the Rawnaq.Web profile. Check the active port from the launch output and verify `/health/ready`. For local account testing, configure the development connection using User Secrets and provide the approved registration document URLs, versions, and trusted HTTPS public origin. Register at `/Account/Register`, open the confirmation from the local mailbox, then use `/Account/Login` or `/Account/Password/forgot`. Recovery submissions are encrypted and queued outside the web root at `LocalApplicationData/Rawnaq/RecoveryQueue`. Keep the development runtime account separate from the account used for schema updates.

On a loopback Development instance, the User Secrets flag `Registration:UseDevelopmentLegal` opts into clearly marked demo legal documents. The Development-only route `/Development/Navigation` links to implemented pages and leaves their authorization in force. The local inbox is `LocalApplicationData/Rawnaq/VerificationMail`.

## Phase 2.8 security configuration

Phase 2.8 requires the `SecurityAuditHardening` migration. The migration backfills membership lifecycle and typed audit records and adds per-session verification failure counts. The shared MySQL security table holds expiring, hashed attempt keys and terminal challenge state. All instances serving the same deployment must use the same authoritative MySQL writer and consistent UTC clocks. See the [security review and release gates](docs/TESTING.md#9-phase-28-identity-security-review).

Outside Development and Testing, set `DataProtection:KeysDirectory` to the same persistent, access-restricted storage on all hosts, outside the application content and web roots. Configure the same certificate on each host with `DataProtection:CertificatePath` and a secret `DataProtection:CertificatePassword`, or with `DataProtection:CertificateThumbprint` and an accessible private key. Provision the certificate and storage through the deployment environment. Existing plaintext key files cause startup to fail. Plan compatibility and recovery for existing encrypted payloads before cutover. Development and Testing keep their existing application discriminator.

At the HTTPS edge, configure `ReverseProxy:KnownProxies` or `ReverseProxy:KnownNetworks` with the specific trusted hop that sets `X-Forwarded-For` and `X-Forwarded-Proto`. The application accepts one hop, and defaults to direct connection values with neither list configured. Public password failures apply a 15-minute hold to that identity and source after five failures. Independent one-minute identity and source quotas also apply. Review routing, TLS and legitimate shared-source traffic against the approved production topology before release.

## Staging

Staging runs implemented features with Production security controls, isolated data and real services. Hosted functional verification is required for applicable phase acceptance. The [MonsterASP.NET Staging runbook](docs/STAGING.md) covers environment settings, Visual Studio Web Deploy, operator-run migrations and seeding, secure Super Admin bootstrap, and the hosted acceptance checklist.

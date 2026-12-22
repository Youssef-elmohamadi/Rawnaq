# Rawnaq Staging on MonsterASP.NET

Staging runs all implemented features with Production authentication, authorization, input validation and security policies. Keep the environment named `Staging`. Use dedicated Staging credentials, data, encryption keys, real transactional email and persistent private storage. Keep development tools and mock data disabled. Use synthetic merchant and staff data and record hosted functional evidence before accepting each applicable phase.

Staging currently persists encrypted Data Protection keys and password recovery jobs on the host's private disk. Configure persistent private merchant storage with Storage__PrivateDirectory outside the site root. Online gateways remain pending. Before switching to Cloudflare R2, verify the adapter with a dedicated private Staging bucket and independently scoped credentials. Use only the approved provider's sandbox endpoints, accounts and webhook secrets for payment or financial integrations. Keep live credentials and real payments out of Staging.

## Verify the database before rollout

Rawnaq defaults to MySQL 8.4 LTS with Oracle's EF Core provider. The MonsterASP.NET database `db86330` reported MariaDB 10.11.19. Select MariaDB and Microting explicitly for that deployment. An authorized operator can verify the engine with `SELECT VERSION(), @@version_comment;` in WebMySQL. The initializer and Staging readiness reject a server version outside the configured series. Microting 10.0.14 is a Pomelo fork published for .NET 10 with EF Core Relational 10.0.14 or later in the same major version. Rawnaq uses EF Core 10.0.16. [Microting package](https://www.nuget.org/packages/Microting.EntityFrameworkCore.MySql/10.0.14) · [MonsterASP.NET database documentation](https://help.monsterasp.net/databases/mysql/create-database)

The supplied database is `db86330`, with panel user `db86330`, port `3306` and internal address `db86330.databaseasp.net`. Check the exact TLS hostname in the panel. Connections from an operator workstation use the public hostname shown under Remote access. The host name in each connection string must match the server certificate. Use an account with schema migration permissions for initial setup only, and configure the web application with a separate least-privilege data account when the host supports it. [MonsterASP.NET MySQL connection guide](https://help.monsterasp.net/databases/mysql/connect)

## Environment configuration

Set these values through **Website → Scripting → Environment variables**. With IIS, select ASP.NET Core in-process hosting and a compatible .NET 10 runtime. Keep credentials in the hosting panel and in protected configuration for one-off commands. [MonsterASP.NET environment variables](https://help.monsterasp.net/websites/configuration/environment-variables) · [IIS hosting models](https://help.monsterasp.net/websites/configuration/hosting-model)

Before preparing a publish package from a fresh checkout, run `npm ci` and `npm run build` in `src/Rawnaq.Web` to generate the local styles, fonts and icons.

### Visual Studio Web Deploy

Use the existing `site115889-WebDeploy` profile in Visual Studio and publish the Release build to the dedicated Staging site. Keep the panel's runtime settings and private folders across publishes. Import the profile from the Staging site's Deploy panel if it is missing on the operator workstation. Keep publish credentials in Visual Studio or the panel. Confirm the profile targets the intended site and that its generated `web.config` does not contain conflicting environment settings. The owner runs Web Deploy. [MonsterASP.NET Visual Studio Web Deploy](https://help.monsterasp.net/websites/deploy/visual-studio)

### Website settings

| Variable | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Staging`. Leave `DOTNET_ENVIRONMENT` unset or set it to `Staging`. |
| `AllowedHosts` | The public origin hostname and any approved aliases. Separate hosts with semicolons. Use exact hostnames without schemes, ports or wildcards. |
| `ConnectionStrings__Rawnaq` | `Server=<verified TLS hostname>;Port=3306;Database=db86330;Uid=<runtime user>;Pwd=<set privately>;SslMode=VerifyFull` |
| `Database__Engine` | `MariaDb` |
| `Database__Provider` | `Microting` |
| `Database__StagingName` | `db86330` for the current Staging database. Must match the database selected by the connection string. |
| `DataProtection__KeysDirectory` | Defaults to `../private/keys` relative to the site content directory. Use a dedicated persistent key ring. |
| `DataProtection__CertificatePath` | Defaults to `../private/certs/rawnaq-staging.pfx`. Provide a dedicated PFX with a private key. |
| `DataProtection__CertificatePassword` | PFX passphrase, set privately in the panel. |
| `RecoveryQueue__Directory` | Defaults to `../private/recovery-queue`. The app identity needs write access to this folder and to the key ring. |
| `Registration__PublicOrigin` | Exact public HTTPS origin, such as `https://<site-host>/`. |
| `Registration__UseStagingTestLegal` | Set `true` for test-only consent. Leave unset or set `false` when using approved external terms and privacy documents. |
| `Registration__TermsUrl`, `Registration__PrivacyUrl`, `Registration__TermsVersion`, `Registration__PrivacyVersion` | Required when test-only consent is off. Configure the approved HTTPS documents and their version identifiers. |
| `Smtp__Host`, `Smtp__Username`, `Smtp__Password`, `Smtp__From` | A dedicated authenticated Staging mailbox. Set the password privately. Use a From address authorized by the provider. |
| `Smtp__Port` | Defaults to `587` with required STARTTLS. Port 465 uses implicit TLS and is outside this adapter. |

Enable TLS for the site's hostname and HTTPS redirect in the hosting panel. Rawnaq also redirects Staging traffic to HTTPS and retains secure cookies, HSTS and trusted-proxy restrictions. Keep forwarded headers disabled unless the actual proxy address or network is known and explicitly configured. Staging sends `X-Robots-Tag: noindex, nofollow, noarchive` and disallows crawling in `robots.txt`. These directives are separate from access control. Development routes remain closed. Test legal documents are closed by default. [MonsterASP.NET HTTPS](https://help.monsterasp.net/domains-https) · [SMTP settings](https://help.monsterasp.net/emails/email-clients/protocol-settings) · [Private folders and certificates](https://help.monsterasp.net/websites/configuration/data-protection-keys)

### Enable merchant registration for Staging tests

For the test site, set `Registration__PublicOrigin=https://rawnaq-test.runasp.net/`, include `rawnaq-test.runasp.net` in `AllowedHosts` and enable `Registration__UseStagingTestLegal=true` until approved documents are configured. The Arabic and English consent pages at `/Account/TestLegal?document=terms` and `/Account/TestLegal?document=privacy` are labeled test-only and store separate test version identifiers. Production registration requires approved terms and privacy URLs and versions. If continuing with the existing approved Staging Gmail mailbox, use `Smtp__Host=smtp.gmail.com` and `Smtp__Port=587` with its dedicated credentials. [MonsterASP.NET Gmail SMTP guide](https://help.monsterasp.net/emails/sending-from-applications/gmail)

Restart the application after changing environment variables. The web host fails startup when the Staging origin, host allowlist, consent mode or SMTP settings are invalid, so a partially configured site cannot silently disable registration, recovery or invitations. Startup validates configuration and private queue access. Complete a real mail flow to verify delivery. [MonsterASP.NET environment variables](https://help.monsterasp.net/websites/configuration/environment-variables)

For startup or readiness trouble, check restricted host logs. Compare the reported build with the deployed revision. `Rawnaq registration startup` reports configuration presence and validity without printing setting values. If startup output is unavailable, temporarily capture ASP.NET Core startup logs in the hosting panel, then turn that capture off.

| Diagnostic | Check |
|---|---|
| `STG-ENVIRONMENT`, `STG-ORIGIN`, `STG-HOSTS` | Check environment names, the public HTTPS origin and the explicit host allowlist. |
| `STG-LEGAL`, `STG-SMTP` | Select the consent mode and check the authenticated STARTTLS sender settings, including the port. |
| `SMTP-DELIVERY`, `SMTP-TIMEOUT` | Check the SMTP status, outbound connection, sender authorization and mailbox credentials. The application excludes message contents and SMTP exception text from this diagnostic. |
| `STG-DB-TARGET`, `STG-DB-TLS` | Check the pinned schema, matching TLS hostname, runtime credential and `VerifyFull`. |
| `STG-DB-ENGINE`, `STG-DB-HISTORY`, `STG-DB-CONNECTION` | Check the engine/provider pair, approved migration history, database availability, TLS and grants. |
| `STG-QUEUE` | Check the private persistent queue path and grant the app identity read, write and delete permissions. |

Panel and IIS `web.config` environment variables both reach ASP.NET Core as process environment variables. The application can identify the winning configuration provider but cannot distinguish those two origins. Check the deployed `web.config` for duplicate `DOTNET_ENVIRONMENT`, `ASPNETCORE_ENVIRONMENT`, or `Registration__*` settings and use consistent values. Disable debug logging after collecting the startup record. [MonsterASP.NET startup logs](https://help.monsterasp.net/troubleshooting/logs/aspnet-core-debug-logging)

### Prepare the Staging PFX locally

For a fresh Staging key ring, run the generator from the repository root in Windows PowerShell 5.1. Enter and confirm the passphrase at the masked prompts. The script exports a dedicated RSA-3072 certificate with an AES-256-protected PFX to a restricted folder under the current user's `%LOCALAPPDATA%`, prints the location and removes the temporary certificate and private key from the local certificate store.

```powershell
powershell.exe -NoProfile -File .\scripts\New-RawnaqStagingDataProtectionCertificate.ps1
```

Upload `rawnaq-staging.pfx` by SFTP or the hosting panel File Manager to `/private/certs/rawnaq-staging.pfx`, alongside the site's `/wwwroot`. This is an application-encryption certificate. Keep the existing HTTPS certificate for the public hostname.

| Environment variable | Value for site115889 |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Staging` |
| `DataProtection__CertificatePath` | `D:\Sites\site115889\private\certs\rawnaq-staging.pfx` |
| `DataProtection__CertificatePassword` | The passphrase entered in the local generator, saved in the hosting panel |
| `DataProtection__KeysDirectory` | `D:\Sites\site115889\private\keys` |

The IIS application-pool identity needs directory traversal and read access to the PFX. It needs Modify access to `private\keys` so it can read and create key-ring files and persist rotation. Give the upload account only the access needed to manage those private files, and keep both directories inaccessible to other websites and HTTP clients. Use the provider's private-folder permissions or ask support to verify the application identity's access when ACLs are unavailable in the panel.

Rawnaq imports the Staging certificate with `MachineKeySet | EphemeralKeySet`, the combination documented by MonsterASP.NET for shared IIS. The certificate's private key stays in memory. Data Protection persists its own keys encrypted in the designated folder. Loading a user profile or importing a certificate into the IIS certificate store is unnecessary. Restart after setting the environment variables. Check that startup succeeds and newly created key XML uses `encryptedSecret`. Keep the file and key ring across deployments. If a ring already exists, recover the matching PFX first and retain the original certificate and key ring. A new PFX cannot decrypt keys protected by the old certificate.

### Diagnose PFX startup failures

The startup message includes the application build and `EphemeralKeySet` after the certificate loads and the key-ring encryption probe succeeds. If a failed startup shows `DP-PFX-IMPORT`, its message includes the flags and native error code. In that case the application already read the PFX bytes. An operating-system error about a missing file at that stage can refer to Windows cryptography rather than the upload path.

| Diagnostic | Check |
|---|---|
| `DP-PFX-PATH`, `DP-PFX-READ-DENIED`, `DP-PFX-READ` | Check the absolute PFX path, application identity read and directory traversal access, and file availability. |
| `DP-PFX-PASSWORD-MISSING`, `DP-PFX-PASSWORD-OR-DAMAGED` | Verify the secret configured for the website and validate the original upload locally. Password errors can also indicate invalid PFX contents. |
| `DP-PFX-IMPORT`, `DP-PFX-PRIVATE-KEY-MISSING`, `DP-PFX-KEY-TYPE`, `DP-PFX-KEY-ACCESS` | Check the actual upload and confirm it contains a usable RSA private key. If the same file works locally but native import still fails on IIS, provide the diagnostic code, native error code and build identifier to the host. |
| `DP-KEYRING-ACCESS`, `DP-KEYRING-CRYPTO` | Check write permissions to the private key-ring directory and that the certificate matches the one protecting the existing keys. |

To validate the exact PFX locally from Windows PowerShell, use the local file or a secure download of the uploaded copy. Compare SHA-256 checksums with `Get-FileHash -Algorithm SHA256` if both copies are available.

```powershell
$file = 'C:\private\rawnaq-staging.pfx'
$password = Read-Host 'PFX password' -AsSecureString
$flags = [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::MachineKeySet -bor
    [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet
$cert = $null
try {
    $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new(
        $file, $password, $flags)
    $key = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
    if ($null -eq $key) { throw 'The PFX has no usable RSA private key.' }
    try { "RSA private key loaded in memory ($($key.KeySize) bits)." } finally { $key.Dispose() }
} finally {
    if ($cert) { $cert.Dispose() }
    $password.Dispose()
}
```

Keep the in-memory import mode on shared IIS. The certificate generator's AES-256 protected PFX has been exercised with that mode in the .NET 10 test environment. A move to persisted Windows key storage requires an explicitly configured and supported service account and permissions. Retain the matching certificate for the key ring if a provider asks for a new export of the PFX. [Microsoft key-storage flags](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.x509certificates.x509keystorageflags?view=net-10.0) · [MonsterASP.NET certificate guidance](https://help.monsterasp.net/websites/configuration/data-protection-keys)

The public landing page contains only the product experience. The component showcase and validation examples are at `/DesignSystem` in Development. Both it and `/Development/Navigation` return 404 in Staging and Production.

## Operator-run database migrations and baseline seed

Use the dedicated empty database on its first initialization. Keep the site offline, confirm the selected engine and schema, and back up before touching any prior approved Rawnaq installation. Verify that the default storage engine is InnoDB with `SELECT @@default_storage_engine;`. Run the explicit CLI from the trusted operator workstation against the verified public TLS endpoint, using a separately scoped migration account. The command exits before starting HTTP or background workers. [MonsterASP.NET supported technologies](https://help.monsterasp.net/getting-started/first-steps/supported-technologies)

Check that the migration account can create and alter tables, indexes, foreign keys and temporary tables and perform the required data changes within the target schema. The merchant-membership migrations require `CREATE TEMPORARY TABLES`. The wallet migration requires `TRIGGER` and permission to create both ledger triggers under the host's binary logging policy. Keep the migration credential out of the website's environment.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Staging'
$env:Database__Engine = 'MariaDb'
$env:Database__Provider = 'Microting'
$env:Database__StagingName = 'db86330'
dotnet run --project src/Rawnaq.Web --configuration Release --no-launch-profile -- --initialize-staging-db db86330
```

Set `ConnectionStrings__Rawnaq` in the process environment using a secure local prompt or secret manager. Use the database's public TLS hostname, `Port=3306`, `Database=db86330`, the migration credential and `SslMode=VerifyFull`. The command confirms the target and server, checks the EF model and migration history, then applies the migrations through `ProviderAttemptMetering` and runs the idempotent `DatabaseSeeder`. A fresh initialization creates 16 migration records, five staff roles, 28 permissions, 52 default role grants and an uninitialized bootstrap guard. It seeds 16 inactive, unpriced service definitions and nine active prompt templates. Initialization creates zero users and zero test records. Repeating a successful run applies zero migrations. If DDL stops unexpectedly, inspect the history and restore a verified backup if the schema is partial. Normal startup never applies migrations.

### WebMySQL fallback

Use [initialize-staging-mariadb.sql](../scripts/initialize-staging-mariadb.sql) when the operator CLI cannot connect. In WebMySQL, select `db86330`, confirm `SELECT DATABASE(), VERSION();`, then submit the complete script as one batch using Run SQL with `DELIMITER` support or import the `.sql` file. Keep the same connection across the compound statements and trigger definitions. The script checks the target and InnoDB, takes the same initialization lock as the CLI, and applies the first 15 migrations including the baseline seed. Apply the [metering upgrade](../scripts/upgrade-staging-provider-metering-mariadb.sql) separately afterwards. Never run the baseline file over a migration 16 installation. It accepts an empty schema or the exact eleven- through fifteen-migration histories described here. A complete rerun leaves the seeded rows in place. If the panel reports an SQL error, inspect the schema before attempting another run. Once a fresh initialization succeeds, configure the runtime connection, verify `/health/ready`, and provision the first Super Admin through the interactive workflow below. [MonsterASP.NET WebMySQL](https://help.monsterasp.net/databases/tools/web-interfaces)

Historical baseline verification used isolated MySQL 8.4.13 and MariaDB 10.11.19, with 53 passing tests per engine for the eleven-migration baseline. That run exercised `VerifyFull`, idempotent initialization and wrong-schema rejection. The hosted TLS endpoint, account grants and WebMySQL import still require verification during the rollout.

## Store Management rollout

- Confirm the host has the .NET 10.0.16 or later servicing runtime before deploying this release. With framework-dependent Web Deploy, updating NuGet references does not update the host runtime.
- Configure `Storage__PrivateDirectory` as an absolute, persistent directory outside the app root, for example `D:\Sites\site115889\private\storage`. Grant the site's IIS identity permission to read, create, rename and delete within that directory only. Back up the directory with the database and keep it separate from Production.
- The Store Management rollout added the twelfth migration, `20261212214517_StoreManagement`. The current initializer can advance that schema through catalog intake.
- Isolated verification applied Store Management using both EF providers. On MariaDB 10.11.19 the SQL fallback initialized an empty fixture and a second run preserved the same twelve migration records.
- Verify list and filter, create, logo upload and replacement, edit, archive, restore and workspace separation on the hosted site with authorized Staging identities. Repeat the role checks for Owner, Manager, Editor, Reviewer and Viewer. Record results before Staging acceptance.

## Project Catalog Intake rollout

1. Obtain rollout approval, stop the site, and back up the Staging database and private storage. Confirm the target engine, TLS hostname, InnoDB and the existing migration history. A Store Management installation ends at `20261212214517_StoreManagement` with 12 records.
2. The catalog phase adds migration `20261216120000_ProjectCatalogIntake` and its five tables. When deploying the current release from Store Management, the explicit initializer also applies the wallet and AI migrations described below. For MySQL 8.4 set `Database__Engine=MySql` and `Database__Provider=Oracle`. For MariaDB 10.11 use `MariaDb` and `Microting`, or use the WebMySQL fallback. If any catalog DDL is partial, restore the verified backup before retrying.
3. Configure private storage for the site's runtime identity. After authorized Web Deploy, verify `/health/ready`, then check both languages, a resumable spreadsheet and ZIP import, a duplicate SKU correction, an ambiguous image assignment, repeat confirmation, and isolation across roles and two workspace tabs. Record owner and hosted acceptance separately. Use the backup to recover if needed. A downgrade drops the catalog tables.

Use the environment-specific `Storage__PrivateDirectory` for project files. The application limits files to 32 MiB per catalog, 12 MiB per image and 96 MiB per ZIP by default. Ensure the approved IIS request limit accommodates the chosen file limits and multipart overhead. Configure `CatalogIntake__CatalogMiB`, `CatalogIntake__ImageMiB` and `CatalogIntake__ArchiveMiB` for file sizes. `ExpandedMiB`, `Entries`, `Products`, `Images`, `Uploads`, `ImageSide` and `ImageMegapixels` in the same section bound extraction, project counts and decoding.

The source stores WebP thumbnails for new product images under `project-thumbnails` in the same private directory. Thumbnail access follows the original image's workspace and project permissions. Abandoned-upload cleanup includes the thumbnails. Existing images without a thumbnail use bounded on-demand generation, so the rollout needs no thumbnail migration or backfill.

After the migration is approved and verified, run the application with `--cleanup-project-uploads` under the intended environment’s runtime identity and storage settings to reclaim up to 100 expired, unpublished uploads per invocation. The upload workflow also checks for expired files in the current project. The maintenance command is independent of database initialization. Published originals remain in private storage.

## Wallet and pricing rollout

1. Obtain rollout approval, stop Staging and take verified backups of the database and private storage. Confirm the target schema and existing history. The immediately preceding baseline ends with `20261216120000_ProjectCatalogIntake` at 13 migration records.
2. Run the explicit initializer with the current Release build and the scoped migration account. On MariaDB 10.11, the operator can instead run the entire [incremental wallet SQL](../scripts/upgrade-staging-wallet-mariadb.sql) in one connection. It accepts the exact catalog baseline or completed wallet schema. It adds `20261218172547_WalletAndPricing`, assigns existing workspaces zero-credit wallets, seeds inactive services and installs two append-only ledger triggers. Verify 14 migration records, both triggers, the existing accounts and data, and the new permissions. Restore the verified backup if DDL stopped partway.
3. Keep the receipt directory under Staging's private storage root and separate from Production. Configure only approved Staging payment instructions, packages and draft or approved Staging pricing. After authorized deployment, verify `/health/ready` and exercise approvals, duplicate references, workspace tab isolation and evidence access using Staging fixtures. Confirm the owner-reviewed Arabic and English flows before acceptance.

The maintenance command `--release-unstarted-credit-reservations` releases up to 100 expired reservations that never started, using the intended runtime database identity. Started operations require a known outcome through the processing settlement contract. An automatic release could free credits for work that already ran.

## AI processing rollout

1. After rollout approval, take verified backups of the Staging database and private storage and stop the site. A Wallet and Pricing installation has 14 migration records ending at `20261218172547_WalletAndPricing`.
2. Choose one path. The explicit initializer above with the current Release build and scoped migration credential upgrades directly to 16. For a manual MariaDB upgrade from 14, the [incremental AI SQL](../scripts/upgrade-staging-ai-mariadb.sql) accepts the exact wallet baseline or the completed AI schema. Run the entire file on one connection. At this intermediate SQL step verify migration `20261218182237_AiProcessing`, 15 history rows, the eight AI tables, the queue gate, nine initial prompt versions and existing wallet data. Restore the verified backup if DDL stopped partway.
3. Before Web Deploy, stop the site and workers, verify backups and apply migration 16. If using the current explicit initializer this step is included. For a verified 15-row MariaDB installation, import only [upgrade-staging-provider-metering-mariadb.sql](../scripts/upgrade-staging-provider-metering-mariadb.sql) in one connection with DELIMITER support. Require RAWNAQ_VERIFIED, 16 records ending in `20261222133345_ProviderAttemptMetering`, and unchanged attempt count. Stop on any mismatch. The desktop aa3279a script ends at 15.
4. Preserve private storage, encrypted Data Protection keys and the Web Deploy profile. Optional `AI__ApprovedEndpoints__0` through successive indices allow exact custom HTTPS API roots. Fixed providers need no additional variables. Permit outbound TLS only to approved hosts. Disable HTTP header and body capture in proxies, IIS and APM. Keep credentials out of profiles.
5. After owner publishing, verify `/health/ready`, then check read-only and reverified management access, discovery, approved synthetic generation, private image access, queue and settlement per the [provider runbook](AI_PROVIDERS.md). Resume the [local worker](AI_WORKER.md) for authorized routes. No paid requests without approval.
6. Run `dotnet run --project src/Rawnaq.Web --configuration Release --no-launch-profile -- --cleanup-processing-assets` with the Staging application configuration and runtime identity on the approved maintenance schedule. It queues retention notices for the existing account email dispatcher and removes eligible private image derivatives. Confirm account email availability and the notification/cleanup path during hosted acceptance.

## Provision the first Super Admin

Use the existing interactive command with Staging settings, the same persistent encrypted key ring and certificate the site will use, and an approved SMTP mailbox. The command requires email verification and an authenticator during provisioning. It refuses repeat initialization after the first administrator. If there is no interactive host shell, run it from the trusted workstation against the verified remote database **before the site first starts**. Keep the PFX and encrypted key ring in a dedicated local private folder configured through absolute paths, then transfer that exact encrypted ring and PFX to the site's private folder through SFTP. Preserve the ring across deployments and keep its backup and credentials protected. Use the scoped runtime account for this command. Confirm the hosted key ring is in place before starting the website.

```powershell
dotnet run --project src/Rawnaq.Web --configuration Release --no-launch-profile -- --platform-bootstrap
```

After database confirmation, the command checks connectivity and, in Staging, the migration history before requesting staff details. Type the 16-character email code in the private console. The prompt accepts up to five entries, including resend requests, within five minutes. Enter `R` to request one replacement after 30 seconds. The replacement invalidates the previous code. After verifying email, link the displayed key as a time-based authenticator entry. A separate five-minute window allows up to five authenticator attempts with the same key. If the account already exists, sign in through the existing staff portal.

## Hosted acceptance after publishing

Record the deployed build and results for the applicable flows. Use controlled test inboxes and accounts.

The public probe on 2026-12-10 returned IIS `500.30` on `/health/live`. Hosted acceptance is open. Recover startup using the first `STG-` or `DP-` diagnostic in restricted host logs, then record the deployed build and run the checks below.

1. Confirm the Staging site can reach only the dedicated database using verified TLS and scoped grants. Check `/health/live` and `/health/ready`. Verify HTTP redirects, HTTPS cookies and HSTS, `X-Robots-Tag`, `robots.txt`, and 404s for `/DesignSystem` and `/Development/Navigation`.
2. Register a merchant and open the consent links. Verify that the confirmation email arrives, its link uses the Staging origin, redemption succeeds, and an unverified account cannot sign in.
3. Request password recovery, confirm actual mail delivery and complete a reset. Verify expired or used links are rejected and that account existence stays private. Test that a queued request survives an app recycle using the private persistent queue and key ring.
4. Invite a merchant team member and complete acceptance through email. Verify the recipient's role, tenant isolation, and that unrelated accounts cannot accept the same link.
5. Enroll and sign in with a merchant authenticator, exercise a recovery code, and verify mandatory MFA for staff. Test an unauthorized staff action and confirm the audit trail.
6. Verify provider or persistence changes through their real Staging services when the phase implements them. Record sandbox payment and private object storage evidence for the phases that introduce those integrations. Keep failed or unverified checks open.

Confirm the host keeps background workers running as required for recovery, invitations and account mail. Verify delivery during an idle-window test and after a recycle. Use the host's available always-running setting only if already approved for the site. [MonsterASP.NET application lifetime settings](https://help.monsterasp.net/websites/configuration/always-running)

Production launch separately requires owner-approved legal text, privacy and retention rules, refunds, prices, payment channels and provider selection, and approved Production hosting, mail, storage and operational configuration. Staging consent and test evidence do not authorize a commercial launch.

### Hosted verification of identity feedback

With authorized Staging test identities in both languages, check registration through confirmation, resend and recovery, team invitations, and email changes. Registration queues verification through the encrypted account email outbox. A public acknowledgment does not confirm mailbox delivery. Check that delivery retries recover from a transient transport failure and that expired or already confirmed requests do not generate new verification mail. Verify invalid submissions and recovery options without exposing account existence or credentials. Record hosted results separately from source review.

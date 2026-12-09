# Rawnaq Staging on MonsterASP.NET

## Verify the database before rollout

Rawnaq defaults to MySQL 8.4 LTS with Oracle's EF Core provider. The MonsterASP.NET database `db86330` reported MariaDB 10.11.19. Select MariaDB and Microting explicitly for that deployment. An authorized operator can verify the engine with `SELECT VERSION(), @@version_comment;` in WebMySQL. The initializer and Staging readiness reject a server version outside the configured series. Microting 10.0.14 is a Pomelo fork published for .NET 10 with EF Core Relational 10.0.14 or later in the same major version. Rawnaq uses EF Core 10.0.15. [Microting package](https://www.nuget.org/packages/Microting.EntityFrameworkCore.MySql/10.0.14) · [MonsterASP.NET database documentation](https://help.monsterasp.net/databases/mysql/create-database)

The supplied database is `db86330`, with panel user `db86330`, port `3306` and internal address `db86330.databaseasp.net`. Check the exact TLS hostname in the panel. Connections from an operator workstation use the public hostname shown under Remote access. The host name in each connection string must match the server certificate. Use an account with schema migration permissions for initial setup only, and configure the web application with a separate least-privilege data account when the host supports it. [MonsterASP.NET MySQL connection guide](https://help.monsterasp.net/databases/mysql/connect)

## Environment configuration

Set these values through **Website → Scripting → Environment variables**. With IIS, select ASP.NET Core in-process hosting and a compatible .NET 10 runtime. Keep credentials in the hosting panel and in protected configuration for one-off commands. [MonsterASP.NET environment variables](https://help.monsterasp.net/websites/configuration/environment-variables) · [IIS hosting models](https://help.monsterasp.net/websites/configuration/hosting-model)

Before preparing a publish package from a fresh checkout, run `npm ci` and `npm run build` in `src/Rawnaq.Web` to generate the local styles, fonts and icons.

| Variable | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Staging`. If configured, `DOTNET_ENVIRONMENT` should also be `Staging`. |
| `AllowedHosts` | The assigned site hostname and any approved aliases, separated by semicolons, without schemes. |
| `ConnectionStrings__Rawnaq` | `Server=<verified TLS hostname>;Port=3306;Database=db86330;Uid=<runtime user>;Pwd=<set privately>;SslMode=VerifyFull` |
| `Database__Engine` | `MariaDb` |
| `Database__Provider` | `Microting` |
| `DataProtection__KeysDirectory` | Defaults to `../private/keys` relative to the site content directory. Use a dedicated persistent key ring. |
| `DataProtection__CertificatePath` | Defaults to `../private/certs/rawnaq-staging.pfx`. Provide a dedicated PFX with a private key. |
| `DataProtection__CertificatePassword` | PFX passphrase, set privately in the panel. |
| `RecoveryQueue__Directory` | Defaults to `../private/recovery-queue`. The app identity needs write access to this folder and to the key ring. |
| `Registration__PublicOrigin` | Exact public HTTPS origin, such as `https://<site-host>/`. |
| `Registration__TermsUrl`, `Registration__PrivacyUrl`, `Registration__TermsVersion`, `Registration__PrivacyVersion` | Approved HTTPS documents and their version identifiers. Registration stays closed until they and the mail sender are configured. |
| `Smtp__Host`, `Smtp__Username`, `Smtp__Password`, `Smtp__From` | An approved authenticated SMTP mailbox. Set the password privately. The From address must be authorized by the mailbox provider. |
| `Smtp__Port` | Defaults to `587` with required STARTTLS. Port 465 uses implicit TLS and is outside this adapter. |

Enable TLS for the site's hostname and HTTPS redirect in the hosting panel. Rawnaq also redirects Staging traffic to HTTPS and retains secure cookies, HSTS and trusted-proxy restrictions. Keep forwarded headers disabled unless the actual proxy address or network is known and explicitly configured. Staging sends `X-Robots-Tag: noindex, nofollow, noarchive` and disallows crawling in `robots.txt`. These directives are separate from access control. Development routes remain closed. Test legal documents are closed by default. [MonsterASP.NET HTTPS](https://help.monsterasp.net/domains-https) · [SMTP settings](https://help.monsterasp.net/emails/email-clients/protocol-settings) · [Private folders and certificates](https://help.monsterasp.net/websites/configuration/data-protection-keys)

### Enable merchant registration for Staging tests

For the test site, set `ASPNETCORE_ENVIRONMENT=Staging`, `Registration__PublicOrigin=https://rawnaq-test.runasp.net/` and `Registration__UseStagingTestLegal=true`. The built-in test consent pages are available in Arabic and English at `/Account/TestLegal?document=terms` and `/Account/TestLegal?document=privacy`. These pages are for test data only. The Staging flag has no effect in Production, where approved legal links and version identifiers are required. Keep the existing Gmail SMTP credentials in the hosting panel with `Smtp__Host=smtp.gmail.com` and `Smtp__Port=587`. Registration and its links require the mail sender to be configured. Mail delivery is verified by completing email confirmation.

Publish the version with the Staging test flag once, then restart the application after changing environment variables. To use approved documents with the existing deployment, configure the HTTPS origin, the two approved HTTPS document links and their version identifiers, then restart. [MonsterASP.NET environment variables](https://help.monsterasp.net/websites/configuration/environment-variables)

If registration still returns 404, temporarily enable **Logs → ASP.NET Core debug** and restart. Compare the `Build` field in `Rawnaq registration startup` (or the earlier Data Protection startup message) with the deployed Git commit. For test registration, check `EffectiveEnvironment=Staging`, `StagingTestLegalSetting=Enabled`, `PublicOriginValid=True`, `TestDocumentsAvailable=True`, and `MailSenderAvailable=True`. The mail status checks configuration only and does not send a message. The startup record contains no setting values or credentials.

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

## One-time database initialization

Use the dedicated empty database on its first initialization. Keep the site offline, confirm the selected engine and schema, and back up before touching any prior approved Rawnaq installation. Verify that the default storage engine is InnoDB with `SELECT @@default_storage_engine;`. Run the explicit CLI from the trusted operator workstation against the verified public TLS endpoint, using a separately scoped migration account. The command exits before starting HTTP or background workers. [MonsterASP.NET supported technologies](https://help.monsterasp.net/getting-started/first-steps/supported-technologies)

Check that the migration account can create and alter tables, indexes, foreign keys and temporary tables and perform the required data changes within the target schema. In particular, the merchant-membership migrations require `CREATE TEMPORARY TABLES`. Keep the migration credential out of the website's environment.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Staging'
$env:Database__Engine = 'MariaDb'
$env:Database__Provider = 'Microting'
dotnet run --project src/Rawnaq.Web --configuration Release --no-launch-profile -- --initialize-staging-db db86330
```

Set `ConnectionStrings__Rawnaq` in the process environment using a secure local prompt or secret manager. Use the database's public TLS hostname, `Port=3306`, `Database=db86330`, the migration credential and `SslMode=VerifyFull`. The command confirms the target and server, checks the EF model and migration history, then applies the 11 migrations through `SecurityAuditHardening` and runs the idempotent `DatabaseSeeder`. Expected results are 11 migration records, five staff roles, 23 permissions, 45 default role grants and an uninitialized bootstrap guard. Initialization creates zero users and zero test records. Repeating a successful run applies zero migrations. If DDL stops unexpectedly, inspect the history and restore a verified backup if the schema is partial. Normal startup never applies migrations.

### WebMySQL fallback

Use [initialize-staging-mariadb.sql](../scripts/initialize-staging-mariadb.sql) when the operator CLI cannot connect. In WebMySQL, select `db86330`, confirm `SELECT DATABASE(), VERSION();`, then submit the complete script as one batch using Run SQL with `DELIMITER` support or import the `.sql` file. The script checks the target and InnoDB, takes the same initialization lock as the CLI, applies the same eleven migrations including the baseline seed, and rejects unexpected migration history. A complete rerun leaves the seeded rows in place. If the panel reports an SQL error, inspect the schema before attempting another run. Once initialization succeeds, configure the runtime connection, verify `/health/ready`, and provision the first Super Admin through the interactive workflow below. [MonsterASP.NET WebMySQL](https://help.monsterasp.net/databases/tools/web-interfaces)

Compatibility verification used isolated MySQL 8.4.13 and MariaDB 10.11.19, with 53 passing tests per engine. Both EF models match the migration snapshot. On MariaDB, the CLI used `VerifyFull` and reported 11 migrations on the initial run and zero on repeat. The SQL fallback was run twice with the same seed counts and rejected a different schema. The hosted TLS endpoint, account grants and WebMySQL import still require verification during the rollout.

## Provision the first Super Admin

Use the existing interactive command with Staging settings, the same persistent encrypted key ring and certificate the site will use, and an approved SMTP mailbox. The command requires email verification and an authenticator during provisioning. It refuses repeat initialization after the first administrator. If there is no interactive host shell, run it from the trusted workstation against the verified remote database **before the site first starts**. Keep the PFX and encrypted key ring in a dedicated local private folder configured through absolute paths, then transfer that exact encrypted ring and PFX to the site's private folder through SFTP. Preserve the ring across deployments and keep its backup and credentials protected. Use the scoped runtime account for this command. Confirm the hosted key ring is in place before starting the website.

```powershell
dotnet run --project src/Rawnaq.Web --configuration Release --no-launch-profile -- --platform-bootstrap
```

After the operator publishes, verify HTTPS, `/health/ready` and the no-index header. Confirm mail delivery and complete a Super Admin sign-in with MFA. Development uses its existing local configuration and mailbox.

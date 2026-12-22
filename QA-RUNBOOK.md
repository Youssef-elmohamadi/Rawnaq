# Rawnaq interactive QA · BUG-03

Run from the checkout root in **Windows PowerShell 5.1** as the Windows user who will operate the session. Use .NET 10 SDK, the Windows Desktop runtime and MySQL Server 8.4 binaries. The launcher uses the installed binaries only. It creates its own server, schema, grants, data directory and random loopback ports. No existing MySQL service is required. For a non-default install, set `$env:RAWNAQ_QA_MYSQL_BIN` to the directory containing `mysql.exe` and `mysqld.exe`.

## Launch

On a clean checkout or after an asset change, use Node 24 and npm 11 to prepare local assets.

```powershell
Set-Location W:\Rawnaq
npm.cmd --prefix src/Rawnaq.Web ci
npm.cmd --prefix src/Rawnaq.Web run build
```

Start a fresh session. Initialization includes two real TOTP time windows. Allow up to four minutes after the build.

```powershell
Set-Location W:\Rawnaq
$qa = '.\tools\RawnaqQA\QA.ps1'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Start
```

Save the printed RunId. The background owner runs until Stop or Windows session termination. Closing the launching console does not request a stop. Use the following in the same or a new console, including when joining a session from a handoff.

```powershell
Set-Location W:\Rawnaq
$qa = '.\tools\RawnaqQA\QA.ps1'
$run = Read-Host 'QA RunId'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Status -RunId $run
```

Use the HTTPS origin from READY, replacing `/health/ready` with the route below. Status pins the temporary certificate. Compare its SHA-256 fingerprint with the launch output for the exact loopback origin before accepting the local certificate in a dedicated QA browser profile. The certificate lasts 30 days. Use separate profiles for staff and merchants, and separate profiles for simultaneous runs because cookies share a host across ports.

## Accounts and private pickup

Append `@example.invalid` to each alias. Use the regular sign-in forms.

| Alias | Route | Access |
| --- | --- | --- |
| atlas | /Account/Login | Atlas owner |
| manager, editor, reviewer, viewer | /Account/Login | Corresponding Atlas role only |
| lotus | /Account/Login | Lotus owner and Atlas viewer |
| staff | /Admin/Login | Super Admin with MFA |
| finance | /Admin/Login | Finance with MFA |

Each workspace has a store, a project, two imported products and two ledger entries. Atlas starts with 110 QA credits and Lotus with 60. Use `lotus` at `/Account/Scopes` in two tabs to compare editing rights and isolation.

Run one command at a time. Change the recipient as needed. Password, Mfa and Mail put one value on the private operator's clipboard for up to 25 seconds. Paste it directly into the intended field. Keep clipboard synchronization and screen recording off. Use a fresh authenticator time window after sign-in for sensitive actions.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Password -RunId $run -Recipient atlas@example.invalid
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Password -RunId $run -Recipient staff@example.invalid
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Mfa -RunId $run -Recipient staff@example.invalid
```

The in-process mail catcher accepts local messages only. Use synthetic recipients. After requesting a registration, invitation, email change or recovery, wait for Delivery to show the expected kind and new UTC timestamp. Mail copies the **latest link** for that recipient, which can be older than a linkless notification. Open it in the intended QA profile. Seed links have already been consumed. Changing a password or re-enrolling MFA replaces the live credentials, while pickup retains the original fixture credentials.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Delivery -RunId $run -Recipient new@example.invalid
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Mail -RunId $run -Recipient new@example.invalid
```

## Stop and cleanup

Stop ends the selected host and disposable database and removes the session directory, including all QA data. Cleanup is idempotent and refuses active sessions. Never point it at a different session to recover this one.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Stop -RunId $run
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Cleanup -RunId $run
```

After a reboot use Cleanup for the old ID, then Start for fresh data. If cleanup cannot confirm shutdown, check the owner, database and fixture process records in `%TEMP%\Rawnaq-QA-<RunId>` before retrying. Never stop a system database service. For startup diagnostics run `powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Verify` in the foreground. It creates a separate short-lived session.

## Audit and pricing handoff

After a code change, start a new RunId and use a separate browser profile. If a tester is using the existing Release binaries, run the following from the checkout root to give the new launcher its own output. Keep this copy and use the same `$qa` for the new session's commands until cleanup.

```powershell
$fresh = New-Item -ItemType Directory -Path (Join-Path '.local-tools' ('qa-' + [Guid]::NewGuid().ToString('N')))
Get-ChildItem -LiteralPath '.\tools\RawnaqQA' -File | Where-Object Extension -In '.cs','.ps1','.csproj' | Copy-Item -Destination $fresh.FullName
$qa = Join-Path $fresh.FullName 'QA.ps1'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Start
```

Sign in as the QA supervisor using the private pickup steps above. Visit both routes with `?culture=ar` and `?culture=en`.

- On `/Admin/Audit`, compare store creation, project creation and wallet adjustments. Open details and check the actor and affected record independently. Check the action filter and date sort. The reference is the audit row number. Historical IDs identify the recorded target even if it has since been deleted. Older AI entries may only identify the processing module. A numeric ID of zero means the ID was unavailable.
- On `/Admin/Billing/pricing`, check all 16 initial services and open a service's history without saving. The initial inactive, unpriced version shows no effective date. An explicit zero-credit price is free once active and effective. Scheduled prices retain their UTC dates.

`-Mode Verify` also saves an inactive local prompt draft in its own disposable database, checks the persisted targets and requests both pages in both languages using the authenticated QA session. It does not contact an AI provider. Interactive Start sessions do not create the extra draft.

## Opt-in Pass 5

From the checkout root use the same launcher and private pickup instructions. Run verification before starting an interactive host. Each invocation gets fresh synthetic data. Keep the RunId printed by Start only.

```powershell
$qa = '.\tools\RawnaqQA\QA.ps1'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Tests -Pass5
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Verify -Pass5
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Start -Pass5
$run = Read-Host 'New interactive RunId'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode Status -RunId $run
Get-Content -Encoding UTF8 -LiteralPath "$env:TEMP\Rawnaq-QA-$run\fixtures\manifest.md"
```

Tests selects the isolated catalog and wallet cases. Verify exercises the files as Editor, makes synthetic requests, retries approval concurrently, rejects another request, changes the rate and checks trial holds, failure, settlement and replay. Start leaves purchases empty, ProductTitle at 10 credits per product and trial usage at zero. The package costs a synthetic EGP 10 for 100 credits with no bonus. Never transfer money. Use Atlas owner for purchases, Finance for decisions, Atlas Manager for non-trial estimates and the supervisor to change ProductTitle to 15 credits after accepting R11. Recheck R11 against R12. Stay on the quote pages.

Lotus owns Lotus and Lotus Annex, with one shared trial. Background removal costs 2 credits per image. Try the 3×3 and 4×4 projects and the Annex project before settlement. Start prepares one accepted zero-credit quote without scheduling work. Only after capturing the initial state, simulate its successful completion using the following command once. The local owner process accepts no project, amount or quote input.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $qa -Mode SettleTrial -RunId $run
```

Refresh both wallets and request a new Annex estimate. Expect 3 products, 9 images used and 18 credits for the new estimate. This exercises the credit service only. No images are processed. Stop and clean up the same RunId as above. Omitting `-Pass5` retains the unconfigured baseline.

## Boundaries

The Testing host uses the real account, permission, outbox and wallet services. Setup checks its data directory and identity before explicit migration and seeding. The web host uses a separate DML-only connection with required TLS. Captured links, passwords and MFA keys are protected with current-user DPAPI. The key ring, mail, recovery jobs, files and database live under the owner-only temporary directory. This session runs the web app without an external AI worker, SMTP relay or hosted database. Hosted acceptance remains separate.

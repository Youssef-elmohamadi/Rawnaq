# رونق | Rawnaq

منتجاتك برونق جديد

Rawnaq is a bilingual catalog-processing platform. Phase 1 provides the Razor Pages and testing foundation. See the [project specifications](docs/README.md) and [implementation plan](docs/IMPLEMENTATION_PLAN.md).

## Run locally

Use the .NET 10 SDK specified in [global.json](global.json). The web foundation starts without MySQL, Docker, Node.js or Tailwind CSS.

If the verified SDK was extracted into .local-tools/dotnet in this workspace, use its dotnet executable or put that directory first on PATH for the current shell.

~~~powershell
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

## Identity foundation

Use a separate rawnaq_dev database for development and rawnaq_identity_test for the identity integration suite. Keep rawnaq_test available for the Phase 1 connection probe. Give the runtime account data privileges scoped to its database and use a distinct account for migration DDL.

Restore the pinned local tooling with `dotnet tool restore`. The web host never applies migrations automatically. To review InitialIdentity without connecting, generate its SQL with `dotnet ef migrations script 0 InitialIdentity --project src/Rawnaq.Infrastructure --startup-project src/Rawnaq.Web`.

Set RAWNAQ_IDENTITY_MIGRATION_MYSQL and RAWNAQ_IDENTITY_TEST_MYSQL only in the verification process for an isolated rawnaq_identity_test database on 127.0.0.1:3307. The database integration test applies, rolls back and reapplies InitialIdentity. Use a disposable database because the rollback removes its Identity tables. Keep all three connection settings outside the repository. Registration, sign-in and MFA enrollment screens are outside this foundation.

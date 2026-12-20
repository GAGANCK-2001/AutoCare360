# Local developer demo on Windows

This local synthetic demo runs the built Angular application and API together over loopback HTTPS. Authentication is disabled by default outside the explicitly enabled test host. External employee access remains disabled pending the [release gates](RELEASE_READINESS.md).

## Prerequisites

Install the .NET 10 SDK selected by [global.json](../global.json), Node.js 24.15 or later on the supported 24.x line, npm, and SQL Server Express with a local `.\SQLEXPRESS` instance. Your Windows account needs permission to connect, create a database, apply migrations and inspect the API process's SQL session. SQL Server Management Studio can be useful for inspection but is not required. Run the following in PowerShell from the repository root.

```powershell
dotnet --list-sdks
dotnet --version
node --version
npm --version
dotnet tool restore
dotnet build src/AutoCare360.sln -c Release
Push-Location src/AutoCare360.Web
npm ci
npx playwright install chromium
npm run build
Pop-Location
```

The repository pins SDK 10.0.405 with latest-feature roll-forward. The selected version appears in `dotnet --version`. The Angular build updates the API's local `wwwroot` output.

## Create and open a fresh demo

```powershell
dotnet run --project tests/Integration/AngularAuth/AngularAuth.Validation.csproj -c Release -- --demo-fresh
```

Enter a new synthetic password of 15–128 characters when prompted. Input is hidden. Use a password dedicated to this local demo. The launcher creates a unique catalog named `AutoCare360_AC004F_Followup_<generated-guid>` and prints its exact name. It verifies local SQL Express and the live catalog, refuses an existing target, applies the existing migrations to the new catalog, creates synthetic accounts and verifies the API's live SQL session. The listener binds to loopback HTTPS. A temporary certificate is trusted only by the launched browser. Close the browser to stop the host. The catalog remains for inspection.

The browser opens already signed in as the synthetic North workshop manager. To switch roles, log out and use tenant `NORTH`, the password you chose, and one of these synthetic logins.

| Login | Role |
|---|---|
| manager | Workshop Manager |
| technician | Technician |
| inventory | Inventory Manager |
| accountant | Accountant |
| advisor | Service Advisor |
| admin | Administrator |

The harness seeds these synthetic accounts with the framework password hasher and activation method used by its existing test fixtures. It does not exercise the operator provisioning and activation-delivery workflow. The same chosen password is used for these synthetic accounts in this local demo only. Do not use real employee or customer data. Passwords are passed to the browser child process and are not printed. The launcher supplies an example USD pricing policy with an 8% tax input for the synthetic tenant. These are demonstration values and do not establish a jurisdiction's tax rules.

Use Customers and Vehicles to create a synthetic customer and vehicle, then follow the [vehicle service workflow](VEHICLE_SERVICE_WORKFLOW.md). The API and UI enforce role permissions. A technician works only on assigned work, an independent manager inspects it, and an accountant records payment. The [AC-014 evidence](VEHICLE_SERVICE_WORKFLOW.md#ac-014-continuous-browser-run) identifies the tested sequence and limitations.

## Start again and retain data

To start with empty demo data, close the browser and run `--demo-fresh` again. A new unique catalog is created. This is the supported reset procedure and does not remove an earlier catalog. Do not point migration commands at an existing development or retained integration database. Database deletion is not automated by this guide.

## Validation

From the repository root, `dotnet test src/AutoCare360.sln -c Release` runs the .NET tests. In `src/AutoCare360.Web`, run `npm run test:ci`, `npm run test:e2e`, `npm audit`, and `npm audit --omit=dev`. The Playwright suite uses intercepted synthetic responses.

For the real SQL and HTTPS workflow, use `dotnet run --project tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release -- --create-fresh`. It creates and retains a separate fresh catalog. The launcher and SQL harness verify their SQL target and loopback host before API writes. Review the source before running a guarded integration test.

The automated security follow-up was verified on the local SQL Express instance in a fresh retained catalog `AutoCare360_AC004F_Followup_df0c0c74632f42b9a2d42f046b66382a`, with 13 migrations. The interactive `--demo-fresh` launcher was verified through password entry, catalog creation, migrations, loopback listeners and a persisted manager session in retained catalog `AutoCare360_AC004F_Followup_5aa3f3b20509470ca6693fb9dbc43dae`. A subsequent run retained `AutoCare360_AC004F_Followup_63a59c5a78ed4ae398065f45739a97ac` and the desktop window inventory showed Customers | AutoCare360 in Chrome for Testing. The automation could not bind that window, so normal window-close shutdown remains unverified. The test processes were stopped explicitly. Close the Chromium window for normal shutdown. Interrupting the launcher may leave child processes running. The supported path uses the built Angular application served by the API. Running a separate Angular development server with authenticated operations is not validated by this guide.

## Production decisions

This demo does not establish production readiness. Review [release readiness](RELEASE_READINESS.md), including MFA, verified account provisioning and recovery, privacy and consent procedures, ownership transfer, audit retention, legal erasure, tax and jurisdiction-specific requirements before external access.

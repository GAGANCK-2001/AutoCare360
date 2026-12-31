# Local developer demo on Windows

The employee sign-in page links to the separate `/platform` entry page. It can
start guarded local provider sign-in when configured, but platform operations
are not yet available: signing in does not itself grant access. Garage selection,
platform operation screens and a normal-app platform grant remain unfinished.

## Persistent local development (under validation)

The separate persistent local path targets **only** `MSI\SQLEXPRESS / AutoCare360` using Windows authentication. It is restricted to Development and loopback HTTPS at `https://localhost:55643`; the integration-test guard is unchanged. The Angular shell, administrator sign-in, authenticated customer view, Inventory permission denial and retained session after host restart were verified on this address. Existing records with unknown tenant ownership must not be assigned without the owner's explicit mapping.

It requires a nonempty local password blocklist file. For this Development-only setup a public common-password list can be used as a limited local safeguard; it is not a production-approved or comprehensive breached-password list. The following downloads a pinned [SecLists mirror](https://github.com/danielmiessler/SecLists/blob/3b393777c83b410f997f1d8033b66a96716566e9/Passwords/Common-Credentials/100k-most-used-passwords-NCSC.txt) into an ignored local directory and checks its expected SHA-256. Production list provenance, approval and maintenance remain release gates.

```powershell
New-Item -ItemType Directory -Force .local-development | Out-Null
Invoke-WebRequest -Uri 'https://raw.githubusercontent.com/danielmiessler/SecLists/3b393777c83b410f997f1d8033b66a96716566e9/Passwords/Common-Credentials/100k-most-used-passwords-NCSC.txt' -OutFile '.local-development/password-blocklist.txt'
if ((Get-FileHash '.local-development/password-blocklist.txt' -Algorithm SHA256).Hash -ne 'C2E5696882C603B76BB67A47EE970897E5A76FC4C3F5547ABE3D0CA340C576E0') { throw 'Password list verification failed.' }
```

Once the database upgrade has been verified, supply the absolute path to the same list for provisioning and startup:

```powershell
.\tools\Start-LocalDevelopment.ps1 -PasswordBlocklist "$PWD\.local-development\password-blocklist.txt" -Provision
.\tools\Start-LocalDevelopment.ps1 -PasswordBlocklist "$PWD\.local-development\password-blocklist.txt"
```

If Windows PowerShell blocks local scripts under its current execution policy, start either command in a separate PowerShell process with a process-only exception, for example:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File ".\tools\Start-LocalDevelopment.ps1" -PasswordBlocklist "$PWD\.local-development\password-blocklist.txt" -Provision
```

Omit `-Provision` to start the host. This option does not change the machine-wide execution policy; an enforced organizational policy may still prevent the command.

The first command prompts for tenant, workshop, administrator and hidden password; it does not reset an existing tenant or account. A failed activation can leave a pending account and needs the independently approved recovery procedure; rerunning does not silently replace it. This local bootstrap creates an administrator, whose permissions do not include every operational role; it does not create other employees or bypass separation of duties. Data Protection keys are kept in `%LOCALAPPDATA%\AutoCare360\DevelopmentKeys` and protected by Windows DPAPI. Keep them across restarts. The framework development HTTPS certificate must be installed and trusted locally (`dotnet dev-certs https --trust`). The second command serves the Angular production assets and API together; build the Angular assets first using the commands below. Use a separate approved isolated catalog for tests.

Before any database upgrade, verify the exact SQL session, current migrations and backup, and review the generated SQL. The previous copy-only backup is `C:\Program Files\Microsoft SQL Server\MSSQL17.SQLEXPRESS\MSSQL\Backup\AutoCare360_prelocal_CF978FB8-2964-4387-8483-BBD3C062D40B.bak`; its checksum verification passed. All 13 migrations have now been applied to the exact target. The first `sqlcmd` attempt rolled back because its `QUOTED_IDENTIFIER` setting was incompatible with a filtered index; a second attempt applied the account and session migrations but stopped when a batch referenced newly added tenant columns. The remaining unchanged SQL statements succeeded after adding a batch separator following the column additions. Guarded before-and-after checks confirmed both original customers and the `tblUser` row remained unchanged, and both customers have null tenant ownership. One tenant and active administrator were provisioned and sign-in was verified. Rerunning provisioning for that tenant returned without changing the account. Legacy `tblUser` is not a current employee account. Existing unassigned customers are excluded from tenant-scoped operations. Do not restore, drop, reset or migrate other catalogs as part of this setup.

To map legacy ownership later, an operator should identify each unassigned customer by its existing ID and obtain an explicit owner-approved customer-to-tenant mapping. Review any related vehicle ownership and uniqueness conflicts, verify a fresh backup, and prepare a targeted, transactional mapping with before-and-after checks for owner review. Do not perform the mapping until the owner approves the exact IDs and target tenant.

The separate synthetic demo below runs the built Angular application and API together over loopback HTTPS. Authentication is disabled by default unless the explicitly enabled local Development or test host is used. External employee access remains disabled pending the [release gates](RELEASE_READINESS.md).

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

For the current uncommitted actor-foundation tree, build the API and the demo
launcher first, then run the already-built launcher from the repository root:

```powershell
dotnet build src/AutoCare360.Api/AutoCare360.Api.csproj -c Release -m:1
dotnet build tests/Integration/AngularAuth/AngularAuth.Validation.csproj -c Release -m:1
dotnet tests/Integration/AngularAuth/bin/Release/net10.0/AngularAuth.Validation.dll --demo-fresh
```

This is an **employee** demonstration. It creates and retains a new synthetic
database, prompts privately for a demo-only password, and opens the browser as
the synthetic North workshop manager. It does not grant platform access. The
browser uses the harness's temporary test certificate and is configured to
accept it; this does not validate normal browser certificate trust. Do not use
real customer or employee data. Close the browser to stop the host; verify the
listener has stopped if the launcher is interrupted.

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

# Local AutoCare360 demonstration

Use the checked-in Angular bundle and the synthetic loopback-only HTTPS host. Run on a local Windows development machine with .NET SDK 10, Node.js 24, npm, Playwright Chromium and Windows integrated access to local SQL Express. The demo requires a fresh catalog named `AutoCare360_AC004F_Integration`. If the validation catalog is already retained, use a separate disposable environment where that name is absent. Preserve the retained database.

From the repository root, install the browser and build Release:

```powershell
Push-Location src/AutoCare360.Web
npm ci
npx playwright install chromium
Pop-Location
dotnet build src/AutoCare360.sln --configuration Release
dotnet run --project tests/Integration/AngularAuth/AngularAuth.Validation.csproj --configuration Release -- --security-demo
```

The launcher verifies the exact live SQL instance and database, refuses existing catalogs, applies existing migrations and generates per-run synthetic passwords. It opens Chromium and signs into the North tenant with a synthetic administrator. It passes generated credentials only to its browser child process. The test listener is local HTTPS and its certificate is used only by this demo browser.

1. Use the main navigation to open Dashboard, Customers, Vehicles and Account.
2. Register a synthetic customer and vehicle. Open Account to inspect the password-change form. Use the automated validation command below to demonstrate password change without revealing the generated password.
3. Close the Chromium window to stop the host. The catalog is retained for inspection.

To exercise the role, tenant, password-change and logout scenarios without handling credentials, run the same launcher with `--security-validation` instead of `--security-demo` in a fresh isolated environment. It verifies North and South tenants, Administrator, Advisor and Technician behavior, refresh, account updates, and logout. The launcher never prints its passwords and does not use production identities.

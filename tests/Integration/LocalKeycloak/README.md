# Isolated local Keycloak sign-in validation

This opt-in Windows-only test executable hosts the real local platform OIDC
handler and the unchanged deny-all directory policy. It is not registered in
the application, normal test suite, or production hosting. It requires the
separately configured local Keycloak realm, trusted localhost certificate,
DPAPI-protected demo credentials, Chrome, and the web project's Playwright
dependency. It does not run the normal local-development startup script.

The executable starts Kestrel only on loopback HTTPS port 55643. It creates a
temporary user-only Data Protection directory and synthetic blocklist, then
deletes them on normal exit. It replaces the application's registered
database-backed services with test-only throwing proxies and blocks context,
context options and factory resolution. A self-check deliberately invokes both
boundaries; the browser run must then cause zero further boundary calls. The
guard covers the application's registered data-access paths; it is not an
operating-system-wide SQL network monitor and cannot intercept arbitrary new
code constructing a connection directly. Current application source uses the
registered EF data-access paths. Do not use this host to test SQL operations.

From the repository root, build and run:

```powershell
dotnet build tests/Integration/LocalKeycloak/LocalKeycloak.Validation.csproj -m:1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/Integration/LocalKeycloak/Run-Validation.ps1
```

For a private manual sign-in, use the same command with `-Interactive`, open
the printed URL in a local browser, and retrieve the synthetic credentials
with the separately installed `IdentityDemo\Show-TestAccount.ps1` window.
Press Enter in the host window to stop it. Restarting clears its platform
sessions. Neither mode creates an assignment or enables directory access.
The client secret and certificate password are loaded from the current user's
DPAPI-protected files into the test process, not passed as command arguments.
The automatic browser receives only the synthetic user credentials. No
request URLs, callback queries, credentials, or token contents are logged.

For the separate synthetic permission demonstration, run the wrapper with
`-SyntheticPermissions`. This mode replaces the policy and garage reader only
inside this test host. A test-only in-memory assignment is keyed to the
issuer and subject returned by the validated platform cookie, and is controlled
over the child process's private standard input, never an HTTP administration
endpoint. The browser checks denial before assignment, denial when an
assignment belongs to a different identity, synthetic list and detail access
after assignment, denial for an authenticated synthetic employee carrying
forged platform claims, and denial after removal. The test process discards
the assignment on exit. Run the default mode separately to test the actual
production deny-all policy; synthetic permission mode does not test that policy.

This verifies local authentication only. It is not a production deployment,
an SQL isolation run, an assignment/revocation demonstration, or a security
audit. Keycloak's own local development store is separate and may record its
normal login and session activity.

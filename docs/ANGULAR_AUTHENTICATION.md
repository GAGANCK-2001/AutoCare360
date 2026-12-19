# AC-004E — Angular authentication

## Authentication and workspace state

```mermaid
sequenceDiagram
    participant User
    participant Angular
    participant API
    participant SQL
    User->>Angular: Open a protected route
    Angular->>API: GET /api/v1/auth/me
    API->>SQL: Validate and renew the server session
    alt No valid session
        API-->>Angular: 401
        Angular-->>User: Sign-in form and an internal return destination
        Angular->>API: GET /api/v1/auth/csrf
        Angular->>API: POST /api/v1/auth/login with X-XSRF-TOKEN
        API-->>Angular: Secure HttpOnly cookie and new antiforgery token
        Angular->>API: GET /api/v1/auth/me
    end
    Angular-->>User: Workspace filtered to server permissions
```

`AuthService` holds anonymous, loading, authenticated and unavailable states in memory. It shares one current-user request during bootstrap. Session changes increment the identity epoch, cancel old HTTP subscriptions and remove the workspace, including dialogs and lists. The server publishes the current employee and tenant, and the browser sends the session cookie through normal same-origin requests.

```mermaid
stateDiagram-v2
    [*] --> Loading
    Loading --> Anonymous: 401
    Loading --> Unavailable: verification cannot complete
    Loading --> Authenticated: current employee verified
    Anonymous --> Authenticated: sign-in then current-user verification
    Authenticated --> Anonymous: logout, expired session, password change, or cross-tab lock
```

The cross-tab channel sends only an identity-change signal. Receiving tabs lock immediately. The app also revalidates on visibility return and checks history-cache restoration before displaying the workspace. Logout closes the workspace before requesting revocation and reports if the server could not confirm it. Password change validates confirmation and length, preserves the backend password policy, clears fields after submission, and requires fresh sign-in.

## Routes, permissions and HTTP

Dashboard, Customers, Vehicles and Account have named permission guards. The return URL allowlist permits only those paths and rejects protocol-relative and external destinations. Navigation and actions consume current server grants, and the backend remains responsible for authorization. Customer selection also requires customer read access. Future modules are absent from navigation.

The HTTP interceptor cancels earlier operational requests on an identity change and handles concurrent operational 401 responses as one session expiration. Authentication endpoints handle their own 401s. A 403 preserves the session. Customer and Vehicle screens retain structured validation and resource or conflict feedback. Network errors and 429/503 use safe local messages. Mutation requests are never automatically replayed.

Angular `withXsrfConfiguration` reads only the script-readable `XSRF-TOKEN` and adds `X-XSRF-TOKEN` to relative, same-origin mutations. Auth requests refresh the antiforgery state before mutation, and the server returns new tokens on supported identity changes. Passwords, session keys and employee details are absent from browser persistence, URLs and channel messages. [Angular HTTP security](https://angular.dev/best-practices/security)

## Isolated live validation

The integrated UI host requires `AuthenticationTesting__Enabled=true`, `AuthenticationTesting__EnableOperations=true`, and `AuthenticationTesting__ServeAngular=true`, with Development or Test, loopback HTTPS, and the exact live `AutoCare360_AC004E_Integration` catalog on local SQL Express. AC-004C and AC-004D modes retain their separate catalog guards. There is no new EF migration in AC-004E.

Before running the opt-in harness, build the Angular production bundle into the API's checked-in `wwwroot`, build Release, install Playwright Chromium, and ensure the dedicated catalog is absent. Run from the repository root:

```powershell
dotnet run --project tests/Integration/AngularAuth/AngularAuth.Validation.csproj --configuration Release -- --create-fresh
```

The harness verifies the live SQL machine and catalog, applies the existing migrations only there, and generates synthetic passwords for child processes. It starts the actual HTTPS API and opens real Chromium. Screenshots are saved under `src/AutoCare360.Web/dist/ac004e-screenshots`. The harness retains the database. Normal CI uses synthetic API interception and does not depend on SQL Server.

The live run retained all five migrations and used four synthetic accounts across two tenants. Actual Chromium verified protected-route navigation, sign-in, reload, Customer and Vehicle CRUD, Advisor and Technician restrictions, tenant switching, logout, and password invalidation. During validation the browser harness was resumed only in the same verified disposable catalog to refine form assertions. The checked-in harness refuses existing catalogs.

Final local verification passed 108 .NET, 70 Angular unit and HTTP, and 42 simulated Chromium tests. Both builds, npm and NuGet audits, EF pending-model checks and Git whitespace checks passed. The first simulated run exposed a fixture header-reading error and ran under parallel tool load. The targeted sign-in case and the full suite passed with the corrected fixture and a two-worker configuration. No timeout or retry settings were increased.

## Interview examples

- **Dependency injection and signals.** Components inject a single AuthService and derive visibility from its permission state, so clearing identity removes the signed-in workspace without manually synchronizing each component.
- **RxJS and an identity race.** Bootstrap shares a single request. A transition cancels that request and guards against stale completion with an epoch. Existing Customer and Vehicle streams are disposed with their components.
- **Route policy versus backend policy.** The guard controls navigation. The server validates the cookie, antiforgery token, tenant and write permission using its own current state.
- **CSRF and cookies.** The browser carries the HttpOnly session cookie, while the framework's readable antiforgery cookie supplies a separate request header.

## Release gates

AC-004F must validate the full security and operational release criteria. Production employee access, privileged MFA, approved delivery and recovery, and legacy ownership approval remain gated. Session invalidation is enforced on the next server check. An idle visible tab without an API request cannot receive server-side revocation until it revalidates.

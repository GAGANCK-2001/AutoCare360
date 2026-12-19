
# AC-004C — Authentication API and revocable sessions

## Release boundary

Authentication defaults to disabled. The only issuance mode in this story is an explicit synthetic-account mode under Development or Test on local HTTPS. That mode blocks the SPA and every operational API, including Customer and Vehicle endpoints. A Development instance with the mode off can still serve the legacy preview on loopback. Preview is browser-only state and grants no server identity. Production and other environments serve neither preview nor employee authentication through these routes at this stage. Keep the real employee feature gated until operational tenant isolation, authorization, Angular integration and security release validation are complete. [Authentication roadmap](AUTHENTICATION_REQUIREMENTS.md)

The test host needs an approved, separately created SQL Express catalog named `AutoCare360_AC004C_Integration`. It takes only the isolated connection override and verifies the live server machine, instance and catalog before EF can issue commands. It refuses alternate catalogs, credentials in the connection string, attachments, remote instances and Kestrel endpoint configuration. Use synthetic accounts exclusively. No operator provisioning command, public enrollment, activation, recovery or privileged account administration route is exposed.

## Login sequence

```mermaid
sequenceDiagram
    participant Client as Same-origin HTTPS client
    participant API as ASP.NET Core
    participant Accounts as AccountManagement
    participant SQL as Session store
    Client->>API: GET /api/v1/auth/csrf
    API-->>Client: 204 and antiforgery cookie pair
    Client->>API: POST /api/v1/auth/login with X-XSRF-TOKEN
    API->>API: Isolated host, limits, request and antiforgery checks
    API->>Accounts: Verify tenant, employee and password
    Accounts-->>API: Generic failure or credential-stage identity
    alt Credential rejected
        API-->>Client: Generic 401 Problem Details
    else Synthetic credential verified on isolated host
        API->>SQL: Serializable identity recheck and fresh ticket insertion
        SQL->>SQL: Revoke presented session in the same transaction if replacing
        SQL-->>API: Safe employee summary
        API-->>Client: 200, protected session reference and new request token
    end
    Client->>API: GET /api/v1/auth/me with cookie
    API->>SQL: Validate state and version, renew within expiry
    API-->>Client: Current employee summary or generic 401
```

The Application credential-stage result contains verified identifiers and the security version only. It creates no principal or permissions. A future approved MFA adapter must bind that result to a short-lived, single-use factor challenge before privileged issuance. This story has no factor provider, completion endpoint or production pre-authentication token. The isolated synthetic path is the only existing path from credential verification to issuance.

## Session lifecycle and SQL

```mermaid
stateDiagram-v2
    [*] --> Created: credentials and identity verified
    Created --> Live: commit new protected ticket
    Live --> Live: authenticated access renews idle deadline
    Live --> Revoked: logout or replacement
    Live --> Expired: idle or absolute deadline
    Live --> Invalidated: authoritative identity or security version differs
    Revoked --> [*]
    Expired --> [*]
    Invalidated --> [*]
```

- SQL stores a 256-bit opaque reference, a Data Protection-encrypted framework ticket and lifecycle metadata. The ticket binds the protected contents to the row key. The composite FK `(TenantId, EmployeeId)` references `EmployeeAccounts(TenantId, Id)`. Indexes support employee, revocation and expiry lookups. SQL rowversion guards tracked writes.
- Issuance uses a serializable transaction to reread employee and tenant state and the exact credential security version before commit. An existing presented session is revoked in the same transaction when replacement succeeds. The issuance cookie handler has a write-only cookie manager so the framework always calls `StoreAsync` with a fresh key.
- Retrieval and revocation take an update lock on the session row before checking or modifying it. The serializable transaction keeps the tenant and employee recheck consistent with the renewal write. The Domain rejects renewal at or after either deadline and caps idle renewal at the absolute deadline. A revoked session stays revoked. A request admitted before a concurrent state change can still be in flight. Future privileged write endpoints must recheck at their own transaction boundary.
- Password change verifies the session's expected version and current credential in the existing account transaction, then increments the account version. Every prior session fails the next authoritative check, including sessions on other devices. The presented session is also explicitly revoked and the browser cookie cleared. Role changes and employee or tenant inactivity are checked before admission. Invalidated rows remain available for retention processing.
- The proposed defaults are 30 minutes idle and 480 minutes absolute. Source and process-wide fixed-window limits are 20 and 100 per minute by default. The existing account lockout is separate. Shared cross-node rate limiting and a retention/purge policy are operational decisions. Missing keys reject unreadable tickets. SQL failures return a generic 503, and credential failures return a generic 401.

## HTTP contracts

All routes are under `/api/v1/auth`. Responses are marked `Cache-Control: no-store`.

| Endpoint | Request | Success |
|---|---|---|
| `GET /csrf` | Anonymous or current cookie | 204, framework and readable request-token cookies |
| `POST /login` | `{ tenantCode, userLogin, password }` and antiforgery header | 200, current employee JSON and fresh cookies |
| `GET /me` | Valid session cookie | 200, current employee JSON |
| `POST /logout` | Current antiforgery pair, with or without a session | 204, revocation if presented session is valid, cleared auth cookie and renewed anonymous request token |
| `POST /password/change` | Valid session, antiforgery header, `{ currentPassword, newPassword }` | 204, old sessions invalidated and sign-in required |

The current employee JSON contains `userId`, `displayName`, `tenantId`, `tenantCode`, `roles`, and `permissions`. The catalog permissions are descriptive here. Operational policy enforcement belongs to AC-004D. Failure responses use Problem Details. 400 covers invalid input and CSRF, 401 covers rejected credentials or missing authentication, 403 covers disallowed transport or origin, 429 covers throttling, and 503 covers unavailable infrastructure. Disabled routes return 404. Protected authentication API responses carry no HTML redirects.

| Cookie | Scope and purpose |
|---|---|
| `__Host-AutoCare360` | Secure, HttpOnly, host-only, Path=/, SameSite=Lax. Carries the protected server reference. |
| `__Host-AutoCare360-Antiforgery` | Secure, HttpOnly, host-only, Path=/, SameSite=Strict. Holds the framework antiforgery cookie token. |
| `XSRF-TOKEN` | Secure, script-readable, host-only, Path=/, SameSite=Strict. Echo as `X-XSRF-TOKEN` on unsafe requests. |

ASP.NET Core validates the request token against the cookie and the current identity. Login creates a fresh antiforgery identity, including for the same employee. Logout and password change return to anonymous identity. Older authenticated tokens fail after the transition. Log, audit and response payloads exclude credentials, cookie values, ticket keys and challenge data. Same-origin requests with an Origin header must match the local HTTPS listener. [Microsoft cookie authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0) · [Microsoft antiforgery](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)

## Local operation after SQL approval

Start the API only after the dedicated database, migrations, and synthetic fixture plan have separate approval. Use process-level configuration, an approved local development HTTPS certificate and the dedicated localhost port (default 5443). Reserve the key directory for this mode and restrict it to the runtime account. Windows keys are protected with user-scoped DPAPI. Other test hosts require restrictive filesystem permissions. Never share the test key directory with another environment, place it under the web root, or commit it. External production still requires approved encrypted key storage, rotation and recovery, HTTPS proxy policy, and coordinated deployment settings. [ASP.NET Core key management](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings)

| Process setting | Value |
|---|---|
| `AuthenticationTesting__Enabled` | `true` after approval, with Development or Test |
| `AuthenticationTesting__KeyDirectory` | Existing absolute protected local directory outside the web root |
| `AuthenticationTesting__PasswordBlocklist` | Absolute path to an approved line-delimited local list |
| `ConnectionStrings__AuthenticationTesting` | Explicit local SQL Express catalog `AutoCare360_AC004C_Integration` using Windows integrated authentication |
| `AuthenticationTesting__Port` | 5443 by default |
| `AuthenticationTesting__IdleMinutes`, `AuthenticationTesting__AbsoluteMinutes` | 30 and 480 by default |
| `AuthenticationTesting__RequestsPerSourcePerMinute`, `AuthenticationTesting__RequestsGloballyPerMinute` | 20 and 100 by default |

The security owner should approve the provenance and size of the list, restrict file access, and periodically review common and breached-password coverage. Maintain it offline with one blocked value per UTF-8 line. Empty and unavailable lists prevent startup. Comparison is case-insensitive and preserves spaces. Replace an approved file atomically and restart the host to load it. CI uses a single generated synthetic entry in its temporary directory. No password is sent to an external list service.

## Migration and validation

`20261219035349_AddEmployeeSessions` creates only the session table, composite FK, and three indexes. Downgrade drops the session table and signs out all sessions. It preserves legacy tblUser, Customers, Vehicles and EmployeeAccounts. No migration runs automatically. An operational rollback requires a compatible application version and renewed sign-in, along with the normal backup process.

From the repository root, execute database-independent checks with the authentication mode disabled:

```powershell
dotnet build src/AutoCare360.sln --configuration Release
dotnet test src/AutoCare360.sln --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
dotnet ef migrations script AddTenantEmployeeFoundation AddEmployeeSessions --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
dotnet ef migrations script AddEmployeeSessions AddTenantEmployeeFoundation --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
```

Final local validation passed 187 tests with zero failures or skips. The .NET total was 93, including 30 added tests (25 HTTP, four Domain and one Application). Angular passed 60 tests and simulated Chromium passed 34. Both production builds, the NuGet audit, full and production-only npm audits, the EF pending-model check, offline upgrade and downgrade SQL review, and Git whitespace checks passed. The .NET Release build had zero warnings and errors. npm clean installation emitted existing toolchain advisories about a deprecated transitive resolver and install-script approvals.

The HTTP suite uses the real MVC, authentication, antiforgery, rate-limiting and error pipeline with in-memory account and session stores. A controlled clock covers expiry, and controlled interleavings cover concurrent state changes without real SQL. Domain tests cover expiry, revocation and account binding. Existing Angular and simulated Chromium tests continue to cover the preview client. The separately approved SQL validation below exercised persistent tickets, database constraints, concurrent requests, restart behavior and a real SQL command timeout.

## Interview examples from the code

- **Middleware and schemes.** `AuthenticationSetup` rejects the wrong host, protocol or route before rate limiting, authentication and authorization. The read scheme reconstructs the authenticated principal from the ticket store. The issuance scheme obtains a fresh session reference even when the incoming request already has a cookie.
- **Claims, cookies and CSRF.** `EmployeeTicketStore.Principal` carries tenant, employee, version and a per-login antiforgery identity as claims. Cookie middleware protects the opaque reference. The Angular-readable token carries no employee authority and must be echoed separately for mutation.
- **Dependency injection and async.** The controller consumes the existing credential service through `EmployeeAuthentication`. EF's context factory supplies a fresh DbContext per session operation. Repository operations await SQL asynchronously and propagate cancellation.
- **Rate limits and concurrency.** Rate-limiter middleware partitions by remote IP and also applies a process-wide partition. `EmployeeSessionStore.RetrieveAsync` uses a serializable transaction with an update lock to prevent a renewal from reversing revocation. The rowversion is a second stale-write check. [ASP.NET Core rate limiting](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0)

## Approved isolated SQL validation

On December 19, 2026, the validation confirmed the local SQL Express instance and the live master catalog, checked that `AutoCare360_AC004C_Integration` was absent, and created it. The harness verified the live machine, instance and database on each target connection. The development catalog and the AC-001B and AC-004B integration catalogs were outside this run.

All four migrations are retained through `20261219035349_AddEmployeeSessions`. Before the session migration the harness inserted one synthetic row in each legacy table. In-database fingerprints and baseline column, index and foreign-key metadata matched after the upgrade. SQL reported 11 session columns, the primary key, three secondary indexes and one enabled, trusted, restricted composite foreign key. A cross-tenant insert failed with SQL error 547. The retained database has 26 synthetic session rows across the validation attempts, including nine with a persisted revocation timestamp. Other rows can be expired or invalidated by their authoritative account version. The downgrade SQL was reviewed offline only. Executing it drops all session records and forces fresh sign-in.

| Real SQL and HTTPS check | Observed outcome |
|---|---|
| Runtime gates | Default auth and production routes returned 404. The enabled process rejected an alternate catalog at startup. The two test listeners bound only to loopback. Customer and Vehicle requests returned 404 before and after login. Forwarded headers did not override the host gate. |
| Authentication and CSRF | CSRF bootstrap and successful login issued the expected cookie flags and safe current-user response. Missing, malformed, mismatched and stale tokens returned 400. Unknown tenant, unknown login, wrong password, pending, inactive and locked accounts returned the same generic 401 title. |
| Persistence and expiry | SQL stored protected tickets and renewal metadata. Moving only the current-run fixture deadlines to the relevant boundaries verified idle expiration, the absolute cap and rejection of expired cookies. Logout was repeatable. Password change, role change and deactivation invalidated older tickets. |
| Concurrent HTTP work | Independent HTTP requests and DbContexts contended on a guarded SQL row lock. Both simultaneous renewals succeeded. One renewal admitted ahead of logout returned 200, logout returned 204, and subsequent replay returned 401. Renewal queued during deactivation and an authenticated request queued during password change returned 401. |
| Login recheck | The real Application credential stage produced a proof, then independent SQL operations committed password or role changes before calling the actual session-store issuance method. Both stale proofs were rejected and no session row was inserted. These two tests coordinate at the internal issuance boundary. |
| Restart and two instances | An existing cookie survived an API restart with the same key ring. A different key ring rejected it. Revocation in one live instance was enforced in the second instance and after another restart. |
| Limits and outage | The configured rate limit returned 429 with Retry-After. A deliberately held SQL lock caused a real session-store command timeout and 503. The same client succeeded once SQL access recovered. Error responses used Problem Details without HTML redirects. Captured API logs excluded the checked synthetic passwords, cookie values and session references. |

The first rate-limit check counted its readiness request as an extra request. Reusing the readiness client's CSRF bootstrap produced the expected limit sequence. No product source correction was required. The initial browser run overlapped with SQL validation and had three timeouts. All 34 passed on the standalone rerun with the existing configuration. The underlying timeout cause remains unconfirmed. This run used a SQL command timeout as the outage case. It did not stop the shared SQL service or exercise production MFA, real employee access, approved recovery delivery, or production tenant isolation.

# AC-004A — Authentication and authorization architecture

**Status:** Proposed for approval. See the [requirements and rollout gates](AUTHENTICATION_REQUIREMENTS.md) and [permission matrix](AUTHORIZATION_MATRIX.md).

## Repository findings

| Area | Implemented | Missing or required |
|---|---|---|
| [API startup](../src/AutoCare360.Api/Program.cs) and [error handler](../src/AutoCare360.Api/Errors/ApiExceptionHandler.cs) | Controllers, EF Core SQL Server, request validation, centralized Problem Details, development Swagger, and Angular SPA fallback outside API paths. | Authentication scheme, middleware, authorization policies, tenant context, antiforgery, auth-specific audit and throttling. Customer and vehicle endpoints have no auth enforcement. |
| [Angular login](../src/AutoCare360.Web/src/app/login/login.component.ts), [routes](../src/AutoCare360.Web/src/app/app.routes.ts) and [dashboard](../src/AutoCare360.Web/src/app/dashboard/dashboard.component.ts) | Preview sign-in stores the entered username and tenant label in session storage and navigates to the dashboard. Preview logout clears those values. Dashboard, Customers and Vehicles are routable directly. | Credential verification, server session, session bootstrap, guards, permission-aware navigation, and real logout. |
| [User account](../src/AutoCare360.Domain/Users/UserAccount.cs), [mapping](../src/AutoCare360.Infrastructure/Persistence/Configurations/UserAccountConfiguration.cs) and [migration](../src/AutoCare360.Infrastructure/Persistence/Migrations/20261011160852_AddTblUser.cs) | `tblUser` has GUID `Id`, `TenantId` (64), `UserLogin` (100), `PasswordHash` (512), `DisplayName` (150), `Role` (50), `IsActive`, and timestamps. The unique index covers `(TenantId, UserLogin)`. The entity accepts an already-produced hash and supports deactivation and updating the hash. | No tenant FK, auth service, persisted sessions, normalized-login column, trusted recovery contact or controlled role catalog. The source schema alone cannot establish existing hash formats, rows, or deployed schema state. |
| [Customers](../src/AutoCare360.Infrastructure/Persistence/Configurations/CustomerConfiguration.cs) and [Vehicles](../src/AutoCare360.Infrastructure/Persistence/Configurations/VehicleConfiguration.cs) | Customer email and vehicle registration have global unique indexes. Vehicle has a restricted `CustomerId → Customers.Id` relationship. | Both tables lack tenant ownership. The current FK permits relationships by customer ID alone. All reads, writes, counts, joins and uniqueness checks must be tenant-scoped before rollout. |
| [Project boundaries](ARCHITECTURE.md) and tests | Application references Domain. Infrastructure references Application and Domain. API composes Application and Infrastructure. xUnit, Vitest and Chromium suites run without SQL in normal CI. The [opt-in SQL harness](../tests/Integration/Invoke-CustomerValidation.ps1) verifies the SQL instance, isolated database and live API SQL session before writes. | Add real session, policy and two-tenant regressions. Existing browser tests simulate API behavior and preview login. |

Investigation used source and migration metadata only. Live account or customer data and credential material were outside the inspection.

## Decision for the same-origin application

Use **ASP.NET Core cookie authentication with server-side revocable tickets**, and a narrow Application credential flow over the existing account model using the framework's `IPasswordHasher<UserAccount>`. Use ASP.NET Core Data Protection and an `ITicketStore` adapter backed by a durable shared store. Start by evaluating SQL Server for that store within the modular monolith. The cookie architecture is the baseline. Confirm the framework-backed MFA and administrator-assisted recovery implementation before opening external access. Full Identity or an external identity provider can supply those capabilities if the narrow account service is insufficient. Do not add a parallel bearer scheme for this browser flow.

| Option | Benefits | Costs and security tradeoffs |
|---|---|---|
| Full ASP.NET Core Identity | Established account, role, lockout, security-stamp, token-provider and MFA features. Lower maintenance when those features fit. | Medium to high integration effort. Standard stores and identifiers need a schema adoption plan. Retaining `tblUser` may require tenant-aware custom stores, normalized lookups and policy integration. Default account behavior still needs tenant review and coordinated session revocation. |
| Application credential service with framework components | Fits the existing domain model and tenant/login key. Framework verifies and upgrades supported hashes. Business rules remain in Application and Domain. | Medium integration effort and ongoing ownership of account lifecycle, lockout, secure bootstrap, recovery and audit. Keep the service small and use vetted framework components; confirm feature and security ownership before choosing this route permanently. |
| Secure cookie-based authentication | Browser-native credential transport fits the existing origin. HttpOnly protects against direct script reads. Server-side tickets enable immediate revocation on subsequent requests. | Medium with durable ticket storage. Automatic credential sending requires CSRF controls. Each request needs a session check, and multiple nodes need shared state and protected keys. |
| JWT bearer authentication | Useful for delegated clients and independently hosted resource APIs using a trusted issuer. Signed access tokens allow audience-specific validation. | Higher full-lifecycle complexity for this browser app. APIs must validate issuer, audience, signing key, lifetime and algorithm policy. Tokens can be replayed until expiry unless the architecture adds revocation or sender constraints. Browser storage and refresh rotation add risk and state. |

Identity versus a narrow credential service is an **account management** decision. Cookie versus bearer authentication is a **transport and session** decision. A system can use Identity with cookie authentication. There is no JWT issuance or refresh endpoint in the recommended browser flow. If third-party or mobile clients later need delegated auth, evaluate standards-based OIDC/OAuth with a trusted identity provider. [Microsoft Identity](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity?view=aspnetcore-10.0) · [Microsoft cookie authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0) · [Microsoft JWT bearer authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0)

## Proposed sign-in and session flow

```mermaid
sequenceDiagram
    actor Employee
    participant Angular
    participant API as ASP.NET Core
    participant Accounts as Application and account store
    participant Sessions as Session and ticket store
    Employee->>Angular: Enter tenant code, login and password
    Angular->>API: GET /api/v1/auth/csrf
    API-->>Angular: Antiforgery cookie pair
    Angular->>API: POST /api/v1/auth/login with XSRF header
    API->>API: Validate CSRF and apply limits
    API->>Accounts: Resolve tenant and verify employee
    alt Invalid, inactive or temporarily locked
        Accounts-->>API: Generic rejection and internal audit outcome
        API-->>Angular: 401 Problem Details
    else Credentials verified
        Accounts-->>API: User, tenant and security version
        opt MFA required by approved policy
            API-->>Angular: Short-lived pre-authentication challenge
            Angular->>API: Complete verified MFA with antiforgery
            API->>Accounts: Recheck account, tenant and security version
        end
        API->>Sessions: Issue new session and supersede prior browser session
        Sessions-->>API: Ticket key
        API-->>Angular: 200 session summary and protected session cookie
        Angular->>API: GET /api/v1/auth/csrf with new identity
        API-->>Angular: Fresh XSRF request token
        Angular->>API: GET /api/v1/vehicles with session cookie
        API->>Sessions: Check session, account, tenant, and deadlines
        API->>API: Evaluate policy and query within authenticated tenant
        API-->>Angular: Tenant-scoped response
    end
```

### Credentials, throttling and recovery

- Use the framework's versioned, salted `PasswordHasher<UserAccount>` through an Infrastructure adapter. Benchmark the PBKDF2 settings against current guidance and login capacity, and document approved settings. Use the verification result to rehash supported older formats after successful authentication. Compare-and-swap the old hash or concurrency version so a concurrent password reset cannot be overwritten. Re-check the security version before issuing a session.
- Normalize tenant code and login under an agreed comparison policy. Do not normalize or trim passwords. Use bounded validation and a common failure envelope for wrong credentials, unknown tenant, inactive account and account lockout. For missing accounts, apply comparable framework verification work with a generated dummy hash and rate limits, so the fast path does not disclose account presence. Do not invent compatibility for unknown legacy hash formats.
- Layer ASP.NET Core endpoint/source limits with an atomic account lockout or backoff shared across instances. Configure a bounded global budget to limit expensive hashing. Resolve the source IP from trusted proxy configuration. Reserve public 429 for source or global throttling, with Retry-After where available and behavior independent of account existence. Monitor abuse and shared-workstation impact.
- Provision the first tenant administrator through an authenticated operator process with explicit tenant-owner approval, least privilege, audit and a one-time activation challenge delivered through a verified channel. Make bootstrap concurrency-safe and prevent replay or repeated first-admin creation. Avoid default credentials, seeded passwords and a public provisioning endpoint. Enforce the last-active-admin rule. Store only a framework-protected verifier or digest of a high-entropy recovery secret. Bind the challenge to account, tenant, purpose, expiry and security version. Consume it atomically with the credential change. Build recovery URLs from a configured trusted origin and keep links and codes out of logs. Initially support administrator-assisted recovery only. A tenant administrator with the recovery policy and recent reauthentication verifies the employee under an approved procedure, then initiates delivery. The administrator does not see the reset secret or choose the employee's password. Privileged-account recovery requires independent approval. A reset does not issue a session or bypass MFA enrollment or factor recovery.
- Password changes require the current password and recent authentication for privileged changes. Recovery and MFA-factor reset are separate operations with independent verification. Reset, password change, role assignment changes, critical permission changes and account deactivation invalidate affected sessions through an atomic security-version change. Invalidate every affected account when shared role grants change. Do not accept a ticket on the strength of a stale permissions cache. Re-enable accounts without restoring old sessions. Tenant deactivation invalidates every session in that tenant. [Microsoft PasswordHasher](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.passwordhasher-1?view=aspnetcore-10.0) · [OWASP password storage](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) · [Microsoft rate limiting](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0) · [OWASP password recovery](https://cheatsheetseries.owasp.org/cheatsheets/Forgot_Password_Cheat_Sheet.html)

External production requires MFA for administrators and equivalent privileged roles. Require recent MFA-backed reauthentication for role grants and privileged recovery initiation. Prefer phishing-resistant factors when feasible, and agree on factor enrollment, recovery and employee-wide MFA/SSO scope before release. Real employee access requires enforced tenant isolation and named API policies, removal of preview authentication and unprotected operational paths, and AC-004F approval. [OWASP Multifactor Authentication](https://cheatsheetseries.owasp.org/cheatsheets/Multifactor_Authentication_Cheat_Sheet.html)

### Cookie, browser and middleware security

- Use a host-only `__Host-AutoCare360` cookie with `Secure`, `HttpOnly`, `Path=/`, and no `Domain`. Start with `SameSite=Lax` subject to workflow review. Prefer session cookies without persistent sign-in. Set server-enforced idle and absolute expirations. Renew within the absolute cap and prevent renewal of revoked records. Issue a new ticket at sign-in; shared workstations should require explicit logout. Logout revokes the presented server session and clears the browser cookie. A request already admitted before revocation can be in flight, so privileged operations recheck authorization and security version at their write boundary.
- Persist ticket state in a durable shared server-side store behind the framework ticket-store adapter. Verify every ticket against session expiry, revocation, user and tenant activity, and current security version. Expire and purge old rows under the retention policy. Renew idle expiry atomically without exceeding the absolute deadline or reviving a revoked ticket. Treat an unavailable authoritative store as a fail-closed service error. Persist the shared Data Protection key ring across restarts, protect it at rest, isolate it by environment and application, and restrict access to app identities. Rotate keys using the framework, retain still-needed keys, and test multi-node use, backup, recovery and key compromise response. Use production secret management with least-privilege database credentials, development Secret Manager for development only, and ephemeral test keys. [Microsoft Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview) · [Microsoft app secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-10.0) · [OWASP Session Management](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html)
- Enforce HTTPS and HSTS in production with an approved proxy configuration. Run authentication before authorization, build the tenant context from the validated principal before policy or data access, and apply endpoint-specific rate limiting after route selection. Verify challenge and forbid return Problem Details with 401/403 rather than HTML or redirects. ASP.NET Core 10 already returns these statuses for known API endpoints by default, but the exact response contract and any redirect headers need integration tests. Keep the SPA shell accessible for bootstrap and preserve structured 404s for unmatched API routes. [Microsoft cookie behavior in .NET 10](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/10/cookie-authentication-api-endpoints?view=aspnetcore-10.0)
- The HttpOnly authentication cookie carries the protected session reference and is never read by Angular. ASP.NET Core antiforgery separately uses an HttpOnly framework antiforgery cookie and a Secure, Angular-readable `XSRF-TOKEN` cookie scoped to the same host. Angular echoes that request token via `X-XSRF-TOKEN` on relative mutating calls. The readable cookie grants no authentication authority. Validate the server pair explicitly on unsafe controller actions, including sign-in, logout, password changes, recovery and CRUD. Refresh the antiforgery token after identity changes. Validate trusted Origin on browser mutations as defense in depth where applicable. Keep this deployment same-origin without permissive CORS. Use an explicit allowlist and reassess credential handling if the origin model changes. [Microsoft antiforgery](https://learn.microsoft.com/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0) · [Angular security](https://angular.dev/best-practices/security) · [OWASP CSRF](https://cheatsheetseries.owasp.org/cheatsheets/Cross-Site_Request_Forgery_Prevention_Cheat_Sheet.html)
- Prefer Angular interpolation and sanitized bindings, avoid trust bypasses for user content, and evaluate CSP and Trusted Types. HttpOnly does not prevent injected script from making authenticated requests. Keep session identifiers and credentials out of JavaScript storage. Hydrate safe user state via `/auth/me`, clear sensitive state on expiry or logout, and allow only validated local post-login destinations. Angular guards guide navigation. The API checks every protected request. [Angular route guards](https://angular.dev/guide/routing/route-guards) · [Angular security](https://angular.dev/best-practices/security)
- Audit login success and failure, throttling, logout, revocation, recovery, user and role changes, denied actions and isolation violations. Record UTC time, event, outcome category, correlation ID, verified tenant and actor/target IDs when available. Limit failed-login identifiers to approved pseudonymous or internal data. Exclude passwords, hashes, challenge values, cookie or header contents, connection strings, and customer payloads. Restrict audit read access and retention. Disable sensitive data logging and redact request-body logs for auth endpoints. [OWASP Logging](https://cheatsheetseries.owasp.org/cheatsheets/Logging_Cheat_Sheet.html)

## Proposed API contracts

All paths are under `/api/v1`. JSON inputs have explicit size and type validation. Error responses use Problem Details with a trace ID and safe text. Invalid field values and failed antiforgery validation use distinct 400 problem types. Unknown and inaccessible tenant-scoped resource IDs share 404. The table lists expected application responses. Unexpected faults use generic 500, and unavailable required security infrastructure may return 503. Auth, recovery and user responses use `Cache-Control: no-store`.

| Endpoint | Request | Success | Expected failure |
|---|---|---|---|
| `GET /auth/csrf` | No body. Available before and after sign-in or sign-out. | 204, writes the antiforgery cookies. | 429 if throttled. |
| `POST /auth/login` | `LoginRequest { tenantCode, userLogin, password }` and antiforgery header. | 200 `CurrentUserDto` and new session cookie. If MFA applies, 202 `MfaRequiredDto` with no authenticated session. | 400 invalid fields/CSRF, generic 401, 429 for source/global limit. |
| `POST /auth/mfa/complete` | Proposed verified-factor response bound to the short-lived pre-authentication challenge and antiforgery token. Exact DTO depends on the approved provider. | 200 `CurrentUserDto` and new session cookie after successful verification and atomic challenge consumption. | 400 malformed/CSRF, generic 401 invalid or expired challenge, 429 throttled. |
| `GET /auth/me` | Session cookie. | 200 `CurrentUserDto { userId, displayName, tenantId, tenantCode, roles, permissions }`. | 401 missing or invalid session. |
| `POST /auth/logout` | Session cookie if present and current CSRF token. | 204, revoke the presented session if valid and clear the cookie. Repeated logout is safe after renewing the CSRF token if necessary. | 400 CSRF, 503 if authoritative revocation cannot be confirmed. |
| `POST /auth/password/change` | `ChangePasswordRequest { currentPassword, newPassword }` and session. | 204, revoke all account sessions and require sign-in. | 400 validation or current password failure, 401 session invalid, 429 throttled. |
| `POST /auth/password/reset` | `ResetPasswordRequest { challenge, newPassword }`. | 204, consume the challenge and revoke sessions. Activation can use the same endpoint with a separately bound challenge purpose and activation policy. | 400 invalid or expired challenge, validation or CSRF, 429 throttled. |
| `GET /users`, `GET /users/{id}` | Validated paging for list. Session with `users.read`. | 200 paged `UserAdminDto` or single item. DTO exposes ID, login, display name, role codes, active state and timestamps. | 400 query, 401, 403, 404 missing or foreign user. |
| `POST /users` | `CreateUserRequest { userLogin, displayName, roles }` plus verified work contact if approved. Requires `users.manage` and `users.assign_role` when assigning roles. Tenant comes from identity. | 201 with Location and `UserAdminDto`. Start approved activation flow, initially pending. | 400, 401, 403, 409 duplicate normalized login. |
| `PATCH /users/{id}` | `UpdateUserRequest { displayName?, roles?, isActive? }` with approved state transition and stale-update detection. Requires `users.manage`. Supplying roles replaces the assignment set and also requires `users.assign_role`. | 200 updated `UserAdminDto`. Revoke sessions on relevant changes. | 400, 401, 403, 404, 409 stale update or protected last-admin state. |
| `POST /users/{id}/password/reset-requests` | Session with `users.recover` and recent reauthentication. Tenant and target identity are verified server-side. | 202 initiate approved recovery, without revealing the challenge. | 400, 401, 403, 404, 429. |

The password and session endpoints accept no client role or tenant authority. The sign-in tenant code is only a lookup hint. There is no public employee registration or anonymous recovery initiation endpoint in the first release. Select the approved MFA provider, contact and activation/account state representation before finalizing those DTOs. A pre-authentication challenge must be bound to the tenant, account and browser flow, expire quickly, and confer zero operational access. Permission claims are derived from current server-side account grants. The browser contract has no bearer-token refresh route.

## Tenant and data design

```mermaid
erDiagram
    TENANTS ||--o{ WORKSHOPS : operates
    TENANTS ||--o{ USER_ACCOUNTS : scopes
    USER_ACCOUNTS ||--o{ USER_ROLES : holds
    ROLES ||--o{ USER_ROLES : assigned_as
    TENANTS ||--o{ CUSTOMERS : owns
    TENANTS ||--o{ VEHICLES : owns
    CUSTOMERS ||--o{ VEHICLES : owns_within_tenant
    USER_ACCOUNTS ||--o{ AUTH_SESSIONS : opens
    USER_ACCOUNTS ||--o{ RECOVERY_CHALLENGES : receives
    TENANTS o|--o{ SECURITY_AUDIT_EVENTS : scopes_when_known
```

| Proposed entity | Keys and constraints |
|---|---|
| Tenant | Independent vehicle service business. Internal GUID key, unique normalized external code, name and active state. |
| Workshop | GUID identifier, required tenant FK and unique tenant-scoped code. Provision one active workshop per tenant initially through the service. Allow additional workshops in the model and defer workshop-specific access rules. Tenant remains the security boundary. |
| UserAccount mapped to `tblUser` | Account GUID, tenant FK, unique `(TenantId, NormalizedUserLogin)`, alternate key `(TenantId, Id)`, active or activation state, version and credential fields. Add a verified contact only if approved. |
| Role and UserRole | Controlled role-code catalog. Tenant-scoped assignments use unique `(TenantId, UserId, RoleCode)`, a composite FK to the account and a role-code FK. Compute the union of approved grants and apply explicit policy restrictions. Migrate the legacy single role only after validating its approved mapping. |
| Customer | Keep global GUID PK, add `TenantId` with tenant FK and alternate key `(TenantId, Id)`. Replace global email uniqueness with approved per-tenant `(TenantId, NormalizedEmail)` uniqueness. Confirm matching and normalization rules with the client. |
| Vehicle | Keep global GUID PK; tenant FK and unique `(TenantId, NormalizedRegistrationNumber)`. Composite restricted FK `(TenantId, CustomerId) → Customers(TenantId, Id)` forbids cross-tenant ownership. Retain the restricted delete behavior. |
| AuthSession | Opaque ticket identifier, account and tenant linkage, created/last seen, idle and absolute deadlines, revocation UTC, security version. Require same-tenant account linkage via composite FK or derive tenant from the account. Index account/revocation for invalidate-all and expiry for cleanup. Store ticket data securely and avoid raw identifiers in logs. |
| RecoveryChallenge | Tenant/account binding as above, verifier, purpose, version, expiry and consumed timestamp. Index expiry and enforce uniqueness of challenge identifier. |
| SecurityAuditEvent | UTC, event type, actor/target IDs where known, verified tenant where known, correlation ID and outcome. Index tenant/time. Use retention independent of employee deletion and restrict access. |

Resolve tenant from a validated session on every protected request. Use a required scoped tenant context for tenant-owned repositories. Fail closed if it is absent or invalid. Apply this scope to read, list, create, update and delete. Set `TenantId` on writes from that context and guard against changing it, including tracked updates and bulk/explicit SQL paths. Use tenant-aware EF query filters as a default and explicit scoping for joins, data access that bypasses filters, and mutations. Review all uses of `IgnoreQueryFilters`, raw SQL, admin tooling, caches, and background work as separate tenant-boundary entry points. Use request-scoped contexts initially and avoid pooling tenant state without dedicated isolation tests. Use a narrow pre-auth lookup by normalized tenant/login for credential verification. Resource GUIDs are identifiers, so by-ID queries still require tenant conditions. [EF Core multi-tenancy](https://learn.microsoft.com/ef/core/miscellaneous/multitenancy) · [EF Core query filters](https://learn.microsoft.com/ef/core/querying/filters) · [OWASP Multi-Tenant Security](https://cheatsheetseries.owasp.org/cheatsheets/Multi_Tenant_Security_Cheat_Sheet.html)

### Proposed staged migration and backfill

1. Obtain explicit owner approval and a recorded authoritative mapping for legacy tenant strings and customer and vehicle ownership before backfill. Derive proposed vehicle ownership from its customer assignment and include that derivation in the sign-off. If authoritative ownership conflicts, stop and obtain a corrected mapping. Audit collisions under proposed normalization, missing owners and ambiguous rows in an approved isolated copy using counts and internal IDs only. Establish backup/restore and a tested rollback plan before cutover.
2. Expand with the tenant catalog and nullable ownership/reference columns. Keep the existing uniqueness and relationship protections while backfilling in resumable batches. Constrain or pause writes during the switchover, or approve a verified dual-write path. Do not assign ambiguous records to a default tenant. Keep them inaccessible until ownership is approved.
3. Reconcile row counts, mappings, duplicate keys and invalid links. Rehearse same-tenant CRUD and cross-tenant denial with two synthetic tenants. Resolve or explicitly quarantine unmapped data outside live access before promoting tenant columns to required. Install trusted tenant FKs, the composite restricted vehicle FK and scoped unique keys before dropping superseded global constraints. Verify named uniqueness/FK exception mappings against the new indexes.
4. Activate tenant-required code only after schema, mappings and permissions are verified together. Define the rollback boundary before accepting tenant-scoped duplicates. Returning to old global uniqueness may require forward repair or restore with an approved reconciliation plan. A rollback must preserve tenant isolation; keep operational routes disabled if that cannot be guaranteed.

## Clean Architecture and verification

| Layer | Proposed folder and responsibility |
|---|---|
| Domain | `Users/`, `Tenants/`. Own account state transitions and tenant ownership rules. Keep framework and storage details out. |
| Application | `Authentication/`, `Users/`, `Tenancy/`. Coordinate sign-in, recovery, user lifecycle and authorization-sensitive operations. Define only needed interfaces such as tenant-scoped account lookup, password verification, atomic session/revocation operations and read-only current tenant context. |
| Infrastructure | `Persistence/Configurations/`, `Persistence/Repositories/`, `Security/`. Implement account and tenant-aware repositories, durable session and challenge persistence, framework hasher adapter and scoped writes. Keep EF/SQL error translation in this layer. |
| API | `Controllers/`, `Security/`, `Errors/`. Compose DI, cookie principal and ticket-store adapter, antiforgery, authorization policies, Problem Details and session DTOs. Translate the validated principal into the Application tenant context. |
| Angular | `src/app/auth/` plus existing routes and modules. Real login form, session bootstrap, guard, status-aware HTTP handling and permission-driven UI. |
| Tests | Keep xUnit unit and HTTP pipeline checks, Vitest and simulated Chromium in normal CI. Run SQL constraints/revocation/persistence and cross-tenant checks separately under the verified isolated harness. Add a real browser-to-API sign-in and CSRF smoke check before production acceptance. |

Dependency direction stays API → Application → Domain, with Infrastructure implementing inward-facing contracts. The API composition root wires adapters. Avoid moving claims principals, cookie primitives or database types into Domain.

Test generic failure equivalence, 401/403/404, antiforgery across identity changes, stale cookie replay, concurrent recovery and revocation, session expiry, tenant-scoped counts and joins, foreign-owner assignment, permission table allow/deny cases, and absence of sensitive values in logs. A two-tenant fixture must exercise horizontal access and privileged actions. Simulated browser tests cover interaction and routing. Real ASP.NET Core and SQL tests establish enforcement.

## Interview notes

| Topic | Explanation in AutoCare360 |
|---|---|
| Authentication and authorization | Login establishes which employee and tenant the session represents. A policy determines whether that identity can delete a vehicle. A tenant-scoped query determines whether that vehicle belongs to the session's tenant. |
| Hashing and encryption | Password hashing stores a one-way verifier. The framework derives and compares it using a salt and a configurable work factor. Encryption is reversible with the key and suits protected ticket data when the server needs to recover it. |
| Claims and roles | Claims carry identity facts such as the subject and tenant ID. A role groups responsibilities. Policies combine verified identity, role-derived permissions and resource context. |
| JWT and cookies | JWT describes a token format. A cookie describes how a browser stores and sends data. In this design the cookie transports a protected server ticket key. A separately hosted API could accept an issuer-signed JWT bearer access token. |
| Access and refresh tokens | An access token authorizes resource calls for a limited lifetime. A refresh token goes to the authorization server to obtain new access tokens and needs its own storage and revocation controls. Neither is issued to the browser in the proposed session design. |
| 401 and 403 | 401 means the request lacks a valid session. 403 means the authenticated employee lacks permission. A scoped lookup of an inaccessible resource returns the same 404 as a nonexistent one. |
| Middleware and policies | Middleware establishes and validates identity for the pipeline. Policies express endpoint-specific access rules. Repositories and database constraints add tenant and ownership safeguards. |
| Multi-tenancy | Shared tables carry tenant keys. A composite foreign key guarantees that a vehicle and its customer belong to the same tenant even under concurrent writes. |
| Angular guards and backend security | Guards improve navigation and avoid presenting unavailable actions. Direct HTTP calls bypass browser routing, so the server is the enforcement point. |

## AC-004B implementation notes

The [account foundation](ACCOUNT_FOUNDATION.md) documents the implemented internal use cases and additive schema. New mapped accounts use EmployeeAccounts to keep legacy tblUser identifiers, roles and credentials untouched pending an explicit migration.


The [AC-004C session implementation](AUTHENTICATION_SESSIONS.md) records the actual authentication endpoints, SQL ticket lifecycle, and fail-closed synthetic test mode. Production employee access remains gated on the authorization, tenant isolation, frontend integration and security release stories.

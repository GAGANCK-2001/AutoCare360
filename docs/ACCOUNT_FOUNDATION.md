# AC-004B — Tenant and employee account foundation

## Scope and lifecycle

AC-004B adds an internal Application service for tenant-scoped employee management and a trusted operator provisioning use case. Neither is exposed by HTTP or a runnable provisioning command. The API composition root registers the persistence and framework adapters. Register the use cases only when an approved local password blocklist and vetted operator and delivery adapters are available. The existing preview login remains unchanged. Accounts created by these use cases remain pending until a valid activation challenge is consumed and a password is set. A pending account cannot be deactivated or reactivated directly. A rejected deactivation leaves the account and its outstanding activation challenge usable. An inactive employee account with an existing credential can be reactivated. Last-active-administrator protection continues to apply to active administrators. A future cancellation workflow requires a separate design.

```mermaid
erDiagram
    TENANTS ||--o{ WORKSHOPS : operates
    TENANTS ||--o{ EMPLOYEE_ACCOUNTS : scopes
    EMPLOYEE_ACCOUNTS ||--o{ EMPLOYEE_ROLE_ASSIGNMENTS : holds
    EMPLOYEE_ROLES ||--o{ EMPLOYEE_ROLE_ASSIGNMENTS : defines
    EMPLOYEE_ACCOUNTS ||--o{ EMPLOYEE_ACCOUNT_CHALLENGES : receives
    TENANTS o|--o{ SECURITY_AUDIT_EVENTS : identifies
```

The audit relationship is logical. Audit IDs can be absent and intentionally remain independent of account or tenant record retention.

| Schema | Important constraints |
|---|---|
| `Tenants` | GUID primary key and unique normalized business code. |
| `Workshops` | Required tenant FK and unique `(TenantId, Code)`. Provisioning creates one initial workshop. |
| `EmployeeAccounts` | Tenant FK, globally unique account GUID, alternate key `(TenantId, Id)`, unique `(TenantId, NormalizedLogin)`, nullable hash for pending accounts, security version and SQL Server rowversion. |
| `EmployeeRoles` and `EmployeeRoleAssignments` | Seven seeded role definitions. Assignments use the composite primary key `(TenantId, UserId, RoleCode)`, an account composite FK and a catalog FK. |
| `EmployeeAccountChallenges` | Composite account FK, purpose, version binding, verifier, expiration, consumed timestamp and rowversion. |
| `SecurityAuditEvents` | Event code and internal identifiers only. A filtered unique index on approval-event correlation IDs prevents operator approval replay across transactions. |
| `tblUser` | Existing table stays separate. Its legacy string tenant ID, role, credential and account identifier remain intact. |

Tenant, workshop and login lookup keys are trimmed and uppercased invariantly. Binary collation on normalized keys keeps equality explicit. The role catalog implements grants for existing customer, vehicle and account operations. HTTP enforcement and future module grants belong to later stories.

## Provisioning and recovery

1. An independently authenticated operator obtains tenant-owner approval and verifies the employee's work contact or approved out-of-band channel. Generate a unique operation reference from that workflow. The internal service requires the reference and records it, but it cannot verify the external approval by itself.
2. The provisioning use case creates the tenant, its initial workshop, a pending employee with the Administrator role, and the activation challenge in one transaction. A duplicate tenant code or replayed approval reference is rejected. Recover a lost or expired first-admin challenge only through the separate approved operator flow.
3. A future trusted delivery adapter hands off the activation data through the verified channel after commit. Keep the challenge out of console output, command-line arguments, telemetry and incident reports. AC-004B sends no messages. The only test consumer uses the in-process receipt and synthetic identities.
4. Challenge consumption checks purpose, account, tenant, security version, expiry and the verifier. The account update and single-use marker commit together. Administrator-assisted recovery uses a separate purpose. Ordinary tenant admin recovery cannot target privileged accounts. Independent recovery requires a new approved operation. Issuing a replacement challenge invalidates earlier challenges and advances the account security version.
5. Deactivation, password reset or change, and role changes advance the account security version. AC-004C will validate this version when issuing and using sessions. A successful hash upgrade preserves the version and is protected by rowversion so it cannot overwrite a concurrent reset.

The framework hasher uses versioned PBKDF2 with an initial cost of 220,000 iterations and accepts supported previous formats for upgrade. Unknown or out-of-bounds formats fail generically. Password policy preserves spaces and case, requires 15–128 Unicode code points and calls an injected local blocklist before setting a password. The 5-attempt, 15-minute lockout is a starting value for review. The credential use case applies dummy verification on eligible missing or inactive paths. AC-004C still needs source rate limits, and the deployment team must benchmark the cost and review timing equivalence. [Microsoft PasswordHasher](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.passwordhasher-1?view=aspnetcore-10.0) · [OWASP password storage](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html)

## Migration and rollback

Generate SQL for review only from the repository root:

```powershell
dotnet tool restore
dotnet build src/AutoCare360.sln --configuration Release
dotnet ef migrations script 20261011160852_AddTblUser AddTenantEmployeeFoundation --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build --output <local-review-file.sql>
dotnet ef migrations script AddTenantEmployeeFoundation 20261011160852_AddTblUser --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build --output <local-downgrade-review-file.sql>
dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
```

The upgrade is additive and leaves the legacy table and operational tables intact. New account queries use `EmployeeAccounts` exclusively. Before migrating legacy accounts, require explicit mapping from each legacy tenant string and role to approved records. Preserve GUIDs after collision checks, and investigate duplicates under normalized login rules. Review hash format compatibility without exposing hashes and require verified recovery for unsupported formats. Do not import ambiguous or unmapped rows into live access. Back up and reconcile before any cutover. The generated Down migration drops all seven foundation tables and removes their tenants, workshops, accounts, roles, challenges and audit data. It is a destructive downgrade, so a rollback that must retain that data requires a verified backup and restore or a forward repair.

## Validation and operating gates

Run `dotnet test src/AutoCare360.sln --configuration Release` for the offline account and existing backend tests. The account use-case tests use an in-memory transaction fake, so SQL Server locking, database rollback, race conditions and migration execution require separate guarded tests.

## Reproducing isolated SQL validation

The [integration harness](../tests/Integration/AccountFoundation/Program.cs) runs separately from the solution and CI. Obtain approval for a fresh local SQL Express environment before running it. The original approved database has been retained for inspection. The harness refuses any existing database.

Run from the repository root in a dedicated PowerShell session on the approved test machine:

```powershell
$env:AC004B_VALIDATION_CONNECTION = 'Server=localhost\SQLEXPRESS;Database=AutoCare360_AC004B_Integration;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
try {
    dotnet run --project tests/Integration/AccountFoundation/AccountFoundation.Validation.csproj --configuration Release -- --create-fresh-and-rehearse-downgrade
} finally {
    Remove-Item Env:AC004B_VALIDATION_CONNECTION
}
```

The override uses local Windows authentication. Before creation, the harness verifies the local SQL Express instance and the live master session, then checks that the exact database name is available. It verifies the live target of each EF connection, uses synthetic fixtures and ephemeral secrets, and retains the new database after rehearsing downgrade and reapply.

The first SQL run reached the migrated schema and then failed when provisioning tried to access the active transaction through a different scoped account store. The corrected harness gives provisioning and account management the same store for a transaction. Independent operations use separate stores and DbContexts. The recorded account and concurrency results come from the corrected run. The final PR review compiled the checked-in harness and reviewed generated migration SQL offline, reusing the recorded SQL results.

The account transaction uses SQL Server's default transaction isolation. Administrator membership and state changes take an update lock on the tenant row with `UPDLOCK, HOLDLOCK` before reading actor permissions and counting active administrators. The lock is held through commit and serializes those changes within the tenant. Account and challenge row versions detect stale writes. The store translates optimistic concurrency and SQL Server unique-key exceptions into an application conflict. Other failures propagate and the uncommitted transaction is disposed.

The production gates still require an approved local password blocklist, authenticated operator identity, independent approval verification, verified activation and recovery delivery, and explicit ownership approval for legacy data. Complete MFA, revocable sessions, rate limiting, tenant authorization and isolation validation, and security release sign-off before enabling external employee access. [Authentication roadmap](AUTHENTICATION_REQUIREMENTS.md)

## Isolated SQL validation results

The owner approved a new local `AutoCare360_AC004B_Integration` database. The
validation confirmed that it was absent, verified local SQL Express and the live
`master` session before creation, then checked the exact database on every
opened validation connection. The connection override was process-scoped.
No other database was targeted. All fixtures were synthetic and validation
reported no passwords, hashes or challenge values.

- The two baseline migrations applied. The AC-004B upgrade created seven tables,
  16 indexes including key indexes, five enabled and trusted foreign keys, and
  seven role definitions. An in-database fingerprint of every field in each
  synthetic tblUser, Customers and Vehicles fixture matched before and after
  upgrade. EF reported no pending model changes.
- Normalized tenant codes were unique. The same normalized login was allowed in
  two tenants and rejected within one tenant. Multiple role assignments persisted.
  The use case treated a repeated role assignment as idempotent. A direct duplicate
  assignment failed with SQL error 2627. Unknown roles and cross-tenant role and
  challenge relationships failed with SQL error 547.
- Pending and inactive accounts rejected credential verification. Activation,
  password change, successful supported hash upgrade, role removal, reactivation,
  and security-version persistence were verified. Invalid, expired and consumed
  challenges were rejected. The lockout rejected the correct password while active
  and cleared on successful verification after expiry.
- Independent DbContexts verified one winner for concurrent provisioning and
  concurrent activation. Replaying a committed approval with a different tenant
  code forced a persistence conflict. Counts remained unchanged for tenants,
  workshops, employees, assignments, challenges and audit events. A coordinated
  reset committed before the old hash-upgrade attempt could save. The stale attempt
  failed and the new credential still verified. Concurrent credential failures
  each incremented the persisted counter. Concurrent deactivation and demotion
  left one active administrator.
- The downgrade removed all seven new tables and preserved the legacy fixture
  fingerprints. Reapplying succeeded and restored the schema and role catalog.
  The retained database has all three migrations through
  `20261218182442_AddTenantEmployeeFoundation`, the three legacy fixtures, and one
  fresh pending synthetic administrator with its tenant and initial workshop.
  The downgrade removed the earlier account fixtures as expected.

This validation ran the real persistence adapter directly. It did not exercise
HTTP authentication, external delivery, production data, or session revocation.

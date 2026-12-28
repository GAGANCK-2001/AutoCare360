
# AC-004D — Authorization and tenant isolation

## Request and authorization flow

1. The isolated host accepts requests only over loopback HTTPS. Operational access additionally requires `AuthenticationTesting__EnableOperations=true` and the guarded `AutoCare360_AC004D_Integration` catalog. Production employee access is still disabled.
2. Cookie authentication retrieves the protected ticket through the session-store bridge. SQL validates expiration, revocation, active employee and tenant, and security version. The bridge resolves the ticket adapter from the request scope.
3. Named policies check current server-side grants. `SessionTenant` uses the verified server-side employee and session to supply the scoped tenant. Headers, query strings and request bodies carry no authority.
4. For mutations, `OperationalWriteAttribute` validates ASP.NET Core antiforgery before `OperationalWriteBoundary` rechecks the permission and security version in a serializable SQL transaction. The tenant and employee reads and the session update lock remain under that transaction through the mutation. Revocation or a role change can prevent an operation that has reached the HTTP policy but has yet to pass the write boundary.
5. Repositories apply scoped filters to SQL reads, counts and deletes. Missing or foreign IDs yield the same 404. A missing session returns 401, an insufficient grant returns 403, and invalid input or antiforgery returns 400. Uniqueness or relationship conflicts use 409 Problem Details.

| Grants | Administrator | Workshop Manager and Service Advisor | Technician, Claims Officer, Inventory Manager, Accountant |
|---|---|---|---|
| `workspace.read`, `account.self` | Yes | Yes | Yes |
| `customers.read/write`, `vehicles.read/write` | Yes | Yes | No |
| `customers.delete`, `vehicles.delete` | Yes | No | No |
| `users.read/manage/assign_role/recover` | Yes | No | No |
| `audit.read` | Deferred | Deferred | Deferred |

Unknown roles and permissions are denied. The employee-management grants have internal consumers and documented named policies. Public employee administration, recovery, provisioning and audit queries remain outside this story. The logout contract also permits anonymous cleanup with a valid antiforgery pair.

## Data model and EF guardrails

```mermaid
erDiagram
    TENANTS ||--o{ CUSTOMERS : owns
    TENANTS ||--o{ VEHICLES : owns
    CUSTOMERS ||--o{ VEHICLES : owns_within_tenant
    TENANTS ||--o{ EMPLOYEE_ACCOUNTS : scopes
    EMPLOYEE_ACCOUNTS ||--o{ EMPLOYEE_SESSIONS : authenticates
```

- Domain constructors require a tenant ID. Tenant ownership has a private setter. During staging, SQL permits null ownership only so pre-existing unmapped rows can remain where they are. Such rows cannot enter the live API.
- The context applies an explicit non-null tenant equality filter to both sets. The factory is scoped, and account/session persistence can still operate without an operational tenant during login. There are no operational query-filter bypasses in the production repositories. [EF Core global query filters](https://learn.microsoft.com/en-us/ef/core/querying/filters)
- Tracked writes require current and original tenant ownership as applicable. TenantId is an EF concurrency token, so updates carry the original tenant in the SQL write predicate even if a caller supplied a detached entity with a foreign GUID. Bulk deletes use the filtered DbSet and run under the operational write boundary.
- Vehicle reads and tracked updates join on both customer ID and tenant. SQL also enforces that pair with a restricted composite foreign key referencing the unique customer index on `(TenantId, Id)`. EF retains its original restricted customer relationship during staging because introducing a nullable EF alternate key would change key nullability. The additive composite constraint is explicitly managed in the migration.
- Filtered indexes enforce tenant-specific uniqueness on trimmed, case-insensitive email and registration values. The original uniqueness semantics remain in separate indexes for unmapped records. The staged migration installs replacement indexes and foreign keys before removing the former global unique indexes.

## Approved ownership migration and rollback

1. Back up the database, inventory dependencies, and rehearse schema and data changes in a separately authorized environment. Preserve every existing GUID and source mapping decision.
2. Apply the staged migration first with operational access gated. It adds nullable ownership and the tenant-aware indexes and foreign keys. It assigns no default tenant.
3. Obtain authoritative approval per customer and vehicle, including an explicit tenant match between each vehicle and its owner. Use the [ownership-map SQL](../tests/Integration/Invoke-OperationalOwnershipBackfill.sql) with approved temporary mapping tables loaded in the same guarded SQL session. It rejects invalid or conflicting relationships, checks prospective normalized duplicates, and updates customers before vehicles in one serializable transaction. Unknown records stay quarantined.
4. Reconcile counts, unmapped IDs, duplicate risks and relationship metadata. A later production cutover needs a separately approved plan for any remaining quarantined rows before SQL can require non-null ownership globally.
5. Downgrade requires globally unique values again and discards ownership metadata. The down SQL refuses to proceed if global duplicates exist. Once cross-tenant duplicates are legitimate, use a verified backup/restore plan or an approved forward repair. Do not use downgrade as a lossless rollback.

## Validation and reproduction

The opt-in harness uses a fresh local SQL Express `AutoCare360_AC004D_Integration` database, validates the live instance and catalog before writes, and refuses to reuse any existing database. Start from the repository root with ports available and Windows integrated SQL access.

```powershell
dotnet build src/AutoCare360.sln --configuration Release
pwsh -NoProfile -File tests/Integration/Invoke-CustomerValidation.ps1 -CreateTenantIsolationDatabase
```

The secured harness tests the historical baseline and staged ownership migration with synthetic legacy fixtures and explicit mapping. It then applies the remaining migrations to bring the isolated catalog up to the current model before seeding synthetic accounts and workshops. It starts loopback HTTPS with an in-process disposable certificate, uses real cookies and antiforgery, and retains the database. Normal CI continues to use database-independent tests. The historic vehicle helper remains available to the original PowerShell harness version.

For a separately approved rerun when the original catalog is retained, the explicit `-TenantIsolationRerun` switch selects only `AutoCare360_AC004D_Rerun_Integration` on the same verified local SQL Express instance. The API permits this catalog only for the Test environment with the matching test-host switch, operational access enabled, and Angular and service-request validation disabled. The harness still refuses an existing catalog and never drops it. Confirm the rerun catalog does not exist and obtain approval before running:

```powershell
dotnet build src/AutoCare360.Api/AutoCare360.Api.csproj --configuration Release -m:1
dotnet build tests/Integration/TenantIsolation/TenantIsolation.Validation.csproj --configuration Release -m:1
dotnet tests/Integration/TenantIsolation/bin/Release/net10.0/TenantIsolation.Validation.dll --create-fresh --catalog-rerun
```

Local verification passed the .NET Release build, 108 .NET tests, 60 Angular tests, and 34 simulated Chromium tests. The Angular production build, npm and NuGet vulnerability audits, offline EF migration and model checks, and Git whitespace validation passed.

In the approved rerun on `MSI\SQLEXPRESS`, the harness created the fresh, isolated synthetic database `AutoCare360_AC004D_Rerun_Integration`. It validated the first five migrations through `20261219043048_StageOperationalTenantOwnership`, then applied the remaining migrations through `20261220051131_AddVehicleDeliveries` (13 in total). Synthetic customer and vehicle IDs and hashed legacy fields matched across staging; an inconsistent map was rejected before any ownership change, and the corrected map assigned one customer and vehicle while leaving the other pair unmapped. No application data was migrated. The test database was retained.

Real HTTPS and SQL verified Administrator and Advisor access, Technician denial of Customer/Vehicle access, anonymous and revoked requests, antiforgery, independent same-value creation across tenants, same-tenant normalized duplicates, cross-tenant GET/PUT/DELETE, foreign-owner assignment, tenant-only joins, search/sort/page/count behavior, concurrent reads, and restricted customer deletion. A direct SQL insert referencing a foreign customer's ID failed with SQL 547. A direct duplicate insert failed with SQL 2601. The retained dataset contains three customers and three vehicles, including the mapped and unmapped synthetic fixtures. The run also included the separate platform-directory changes present in the working tree. The checked-in harness refuses to resume against an existing catalog.

## Interview examples

- **Policy versus resource isolation:** ASP.NET Core first checks whether the caller has `vehicles.write`. SQL then scopes the vehicle and proposed owner by the validated tenant. A general permission cannot establish ownership of a particular record.
- **LINQ query filters and joins:** `AutoCare360DbContext` adds a parameterized tenant predicate before `CountAsync`, sorting and paging. `VehicleRepository` also joins on tenant and owner ID. Both checks apply in SQL.
- **Tracked versus bulk writes:** EF uses original TenantId as a concurrency predicate for tracked mutations. `ExecuteDeleteAsync` bypasses change tracking and takes its tenant predicate from the filtered query. The HTTP write boundary covers both in the same session-validated transaction.
- **Database constraints and concurrency:** The composite FK keeps relationships correct even for direct SQL. The unique indexes settle duplicate races. The serializable HTTP write boundary keeps the active session and role decision coordinated with the mutation.

## Remaining release gates

Approve production legacy ownership and disposition of unmapped records, then rehearse cutover and assess lock contention with representative traffic. Angular real authentication belongs to AC-004E. Approved MFA and recovery delivery and end-to-end security release approval are required before enabling real employees. The isolated database is retained for inspection.

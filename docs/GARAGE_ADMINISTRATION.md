# Multi-tenant garage administration — initial read-only slice

## Repository assessment (main at d461ebc)

- .NET 10 (SDK pinned to 10.0.405), EF Core SQL Server 10.0.16, Angular 22, xUnit, Playwright and .NET/frontend PR CI.
- Existing `Tenants` and `Workshops` support independent organizations and future branches; the normalized tenant code is unique. `EmployeeAccounts`, `EmployeeRoles`, `EmployeeRoleAssignments`, `EmployeeAccountChallenges`, `SecurityAuditEvents` and `EmployeeSessions` are the current account model. The old `tblUser` survives separately and must not become a second authentication source.
- Existing `FirstAdministratorProvisioning` creates the tenant, initial workshop, pending administrator, challenge and approval audit event transactionally. The local interactive operator tool can provision and activate a synthetic administrator with hidden password input. There is no public HTTP registration or platform operator login. Independent approval references and verified delivery are required before exposing onboarding.
- The seven employee roles already cover the requested tenant functions; Administrator means garage administrator, Workshop Manager means manager, Inventory Manager means parts manager, Claims Officer means claims manager. Preserve stored role codes so existing grants and sessions are not broken. Platform operator privileges must not be added to these employee roles.
- Current authentication uses HTTPS loopback-only local/test hosts, protected cookie references backed by SQL sessions, per-request active account/tenant and security version checks, CSRF, rate limits, password hashing/blocklist and lockout. External employee access is intentionally disabled pending the prerequisites in [release readiness](RELEASE_READINESS.md).
- Operational modules already include customers, vehicles, service requests, repair orders, estimates, claims, inventory, work execution, billing, service history and vehicle delivery. Their existing tenancy controls and test harnesses must be preserved.
- Thirteen committed migrations include the account foundation, sessions, staged operational ownership, and workshop modules. The assessment did not inspect application database state; actual account state, applied migration state and ownership mappings require separate local verification.

## Implemented in this slice

`GET /api/v1/garage-administration/garage` returns only the authenticated tenant's name, code, active status, timestamps and a page of workshop summaries. `pageNumber` defaults to 1 and accepts 1–1,000,000; `pageSize` defaults to 10 and accepts 1–100. The `workshops` object contains `items`, `pageNumber`, `pageSize` and `totalCount`. It is ordered by workshop code and ID; a page beyond the end has no items and retains the count. Count and page are separate reads and may change with concurrent edits. This replaces the former unbounded `workshops` array.

`GET /api/v1/garage-administration/employees` supports `pageNumber` (1–1,000,000), `pageSize` (1–100), optional `search` (up to 150 characters), `state` (PendingActivation, Active, Inactive), `sortBy` (login, name), and `descending` (boolean). Both handlers require the existing `users.read` policy, which is granted only to the tenant Administrator in the approved matrix. The reader resolves the authenticated tenant server-side; no tenant-ID argument is accepted. Explicit predicates scope account lists, counts, workshops and role assignments. The result never selects password hashes, challenge verifiers, session tickets or security versions.

Angular adds a Garage administration workspace in the existing dashboard, with a reactive search/status/sort form and pagination. It uses only the real GET endpoints; browser-test fixtures are synthetic and do not ship as runtime data. The session interceptor also cancels directory requests when identity changes and handles 401. There are no mutation actions in this slice.

This slice introduces no schema changes, real credentials, or external host changes. The existing login contract and business modules are unchanged. The approved validation below applied existing migrations and created synthetic employee accounts only in an isolated test database.

## Validation

- HTTP regression tests exercise anonymous and technician denial, authenticated tenant resolution, invalid pagination and revoked-session rejection with synthetic storage.
- The opt-in SQL Server tenant-isolation harness passed on `MSI\SQLEXPRESS` in the fresh, isolated synthetic test database `AutoCare360_AC004D_Rerun_Integration`. It applied 13 existing migrations through `20261220051131_AddVehicleDeliveries` and verified both garages, spoofed tenant identifiers, tenant-specific counts and role-safe projection, search, and operational isolation. No application data was migrated. The run also included the separate platform-directory changes present in the working tree. The test database was retained; future runs require explicit approval and a fresh isolated catalog.
- The later workshop-pagination changes add multi-page and cross-tenant SQL harness assertions; those new assertions have not yet been run against SQL Server.
- Browser regression tests cover directory filtering, no client-supplied tenant, and administrator-only menu/route access.
- The normal PR CI checks compile/test .NET and Angular; database and production readiness are separate gates.

## Remaining vertical slices

1. **Platform control plane:** decide approved independent operator identity (prefer dedicated platform identity rather than making a tenant administrator a super administrator) and MFA; define first operator bootstrap and recovery. Require explicit tenant-owner approval and verified delivery, do not accept an arbitrary approval GUID from a browser. Keep platform privileges out of the tenant account role catalog. Build platform search/detail/edit/onboarding and separate audited policies around the existing transactional provisioning service.
2. **Contact metadata:** additive nullable metadata for existing tenants/accounts (owner name, email, phone, address, city, state, country, postal code, employee first/last name and contact). Require validated fields for new registrations. Backfill only verified records. Retain normalized login uniqueness, workshop relationships, GUIDs, and legacy quarantine; review generated SQL/rollback and obtain explicit migration execution approval.
3. **Activation and recovery:** choose a verified delivery adapter and confirmation workflow; retain single-use version-bound challenges and never render a secret in admin responses or logs. Only the verified recipient enters a new password; consume in a guarded transaction with CSRF and rate limits. Preserve independent recovery for privileged accounts.
4. **Employee mutation endpoints/UI:** bind actor and tenant to authenticated context, enforce existing server-side grants, recheck authority within serialized mutation operations, explicitly prevent platform role assignment, protect last active administrator, implement profile updates and role/state changes with audit and session revocation. Add scoped audit history with an explicit permission decision. Include two-tenant tests for every new mutation and lookup, role escalation, concurrency, and deactivation. Do not enable deployment until security release gates are met.
5. **Production readiness:** MFA, delivery, key protection, audited operator identity, legacy ownership approval, deployment/backup and incident response controls. Do not remove loopback gating as part of a feature implementation.

The current slice is intentionally read-only; it does not complete platform onboarding, activation delivery, employee creation, or production hosting.

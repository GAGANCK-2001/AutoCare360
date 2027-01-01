# Proposed fixed-catalog SQL validation

The first SQL run created `AutoCare360_PlatformDemo_Integration` and applied 14
migrations, then failed before fixture insertion because tenant-owned customers
were saved through an unscoped context. That database is retained and must not
be reused or dropped. After fixture setup was corrected to use one context per
tenant, the separately approved run against `AutoCare360_PlatformDemo_Rerun_Integration`
passed all 14 migrations, tenant checks, assignment/authorization/audit checks,
and lifecycle rollback/concurrency checks. Both databases are retained. The
harness connects only when explicitly
invoked with `--create-fresh` on Windows machine `MSI`. The separate
`--verify-offline` mode uses an always-throwing database factory and TestServer;
it opens no database connection. Its only SQL server is
`MSI\SQLEXPRESS`; the supported fixed catalogs are the original,
`AutoCare360_PlatformDemo_Rerun_Integration` selected with `--catalog-rerun`, and
`AutoCare360_PlatformAdmin_Integration` selected with `--catalog-platform-admin`,
and `AutoCare360_PlatformActors_Integration` selected with `--catalog-platform-actors`.
The corrected actor rerun and actor-store test use the fixed catalogs
`AutoCare360_PlatformActors_Rerun_Integration` (`--catalog-platform-actors-rerun`)
and `AutoCare360_PlatformActorStore_Integration` (`--catalog-platform-actor-store`).
The fixed session-state fixture target is `AutoCare360_PlatformSession_Integration`
(`--catalog-platform-session`).
The OIDC/SQL ticket fixture target is `AutoCare360_PlatformTicket_Integration`
(`--catalog-platform-ticket`).
The selection fixture target is `AutoCare360_PlatformSelection_Integration`
(`--catalog-platform-selection`). It has been used and must not be reused.
The create path rejects other command-line options,
servers, catalogs, credentials and attached database files. It opens `master`,
checks the live machine/instance/database identity, confirms `VIEW ANY DATABASE`
permission and verifies the target is absent before its hard-coded `CREATE DATABASE`. A concurrent creation
also makes `CREATE DATABASE` fail; it never reuses an existing catalog and never
drops a database. If any step fails after creation, retain the catalog and stop;
do not rerun against it. Every EF target connection checks its configuration
before opening and checks live server and catalog immediately after opening.

The updated harness applies the 35 current migrations to a new catalog, creates two
synthetic garages, workshops and customer records, and uses test-only in-memory
HTTP hosting with synthetic authentication to exercise the real dormant
assignment authorization handler, repository, directory controller and SQL
store. It checks no assignment, assignment grant, duplicate rejection, list
and detail access, another synthetic subject and employee denial, revocation,
inactive retention, audit rows, workshop scope and tenant query filters. A
test-only interceptor injects an exception before the second lifecycle SQL
command after the first has completed; it checks both grant and revoke rollback.
Two independently loaded contexts check the EF optimistic concurrency token
and that a losing revoke's audit insert rolls back. Reactivation, audit rollback,
stale revoke/reactivate, and concurrent synthetic Super Administrator reactivation
passed on the fresh `AutoCare360_PlatformAdmin_Integration` catalog with 15
migrations. The actor foundation migration and the new actor/backfill checks
passed against those two later synthetic catalogs. The first actor catalog
failed in a fixture because a duplicate index was reported before a check
constraint; its synthetic active assignment was subsequently revoked and
audited. The unregistered actor-store and assignment-lock checks passed on
`AutoCare360_PlatformActorStore_Integration` with 16 migrations. Session-state,
locking and audit rollback checks passed on `AutoCare360_PlatformSession_Integration`
with 17 migrations. A synthetic OIDC provider and the real OIDC handler also
passed SQL-bound ticket, revocation and logout checks in the fresh ticket
catalog. That fixture does not use a real
Keycloak login, demonstrate provider disablement, or prove all possible
concurrent timings. The later selection fixture passed on the fresh retained
`AutoCare360_PlatformSelection_Integration` catalog with 18 migrations. It used
a synthetic OIDC provider with the maintained OIDC handler, created and revoked
a synthetic Super Administrator assignment, checked selection and audit attribution
for both garages, failed-switch clearing, post-revocation denial, and injected
an audit failure to verify actor insertion rolls back. The catalog retained zero
active assignments. This is test-host-only selection, not real Keycloak testing
or authorization of garage operations. The retained 17-migration real-Keycloak
fixture is not upgraded by this run and must not be reused automatically.

The first employee-actor run on `AutoCare360_EmployeeActors_Integration` applied
19 migrations and passed the earlier checks, but its concurrency fixture failed
to recognize SQL lock timeout 1222 through an EF exception wrapper. That catalog
is retained. The corrected run on `AutoCare360_EmployeeActors_Rerun_Integration`
passed reconciliation, synthetic first-administrator and employee creation,
transaction rollback and the employee-table lock check. The later fresh
`AutoCare360_ServiceRequestActors_Integration` run applied 20 migrations and
also created an employee service request before the FK migration, then verified
its replay, history and employee update afterward. All three catalogs are retained.
These tests do not implement or authorize a platform write.

Subsequent fresh synthetic runs on `AutoCare360_PlatformRequest_Integration`,
`AutoCare360_PlatformRequestRace_Integration`, and
`AutoCare360_PlatformRequestIsolation_Integration` applied 21 migrations and
tested the unregistered platform service-request write in a test-only host. The
last run included cross-garage customer and vehicle rejection, same-key isolation,
write/replay/audit fault rollback, a lock-contention check and garage-switch
serialization. It used a synthetic OIDC provider, not real Keycloak. The catalogs
are retained; the normal application policy remains deny-all.

The fresh `AutoCare360_KeycloakRequest_Integration` catalog passed the synthetic
guarded-write checks with 21 migrations, including retention of an expired replay.
It was then used once for a separate real local Keycloak validation. That test
created and revoked one temporary assignment for the server-verified identity;
the assignment is inactive, the test-created session is revoked, and prior replay
and audit rows remain. It is retained and its baseline is now consumed: do not
rerun the fixture against it. The test-only host and nonce do not expose a normal
platform operation or alter the production policy.

The final-code rerun used the fresh retained `AutoCare360_KeycloakRequestFinal_Integration`
catalog. Its synthetic SQL checks and one real local Keycloak run passed with 21
migrations. The latter covered session-bound antiforgery, 400/404/409 test-route
responses, creation, replay and audited assignment revocation. It preserved earlier
replay and audit rows and ended with zero active assignments and unrevoked sessions.
Its exact preflight baseline is consumed; do not rerun it against the same catalog.

The later `AutoCare360_RepairOrderActors_Integration`, `AutoCare360_PlatformRepair_Integration`,
`AutoCare360_PlatformRepairRollback_Integration`, `AutoCare360_PlatformRepairRace_Integration`
and `AutoCare360_PlatformCheckIn_Integration` catalogs are retained. The latest
run applied 24 migrations and exercised synthetic platform request creation,
check-in and repair conversion, replay, cross-tenant denial, audit and rollback.
The repair race fixture additionally checked assignment lock and garage-switch
ordering. A subsequent synthetic setup and real local Keycloak run used the fresh
`AutoCare360_KeycloakFinal24_Integration` catalog with 24 migrations. It checked
creation, platform check-in, conversion, replay, isolation, session-bound CSRF and
temporary-assignment revocation. Previous request, history, replay and audit rows
were preserved, and its temporary assignment was inactive. This catalog is retained
and its exact baseline consumed. No normal platform operation or Super Administrator
assignment was enabled.

The fresh `AutoCare360_EstimateActors_Integration` catalog passed the staged
employee estimate migration check with 25 migrations. Later synthetic runs on
`AutoCare360_PlatformEstimate_Integration`, `AutoCare360_PlatformEstimateFinal_Integration`
and `AutoCare360_PlatformEstimateDecisions_Integration` passed with 26 migrations,
including estimate consent, decision, replay, rollback and lock checks. The
separate real-Keycloak test on `AutoCare360_KeycloakFinal26_Integration` passed
creation, check-in, conversion and estimate creation, draft, submission and
approval using synthetic data. Its temporary assignment and session were revoked;
all these fixed catalogs are retained and must not be reused by the fresh harness.

The 27-migration synthetic runs on `AutoCare360_PlatformEstimateRevision_Integration`,
`AutoCare360_PlatformEstimateRevisionRollback_Integration`, and
`AutoCare360_PlatformWorkHistory_Integration` exercised a platform estimate
revision and replay with a work execution, actor and audit attribution, and
injected rollback failures. The last run also staged an employee work event
before the new foreign-key migration and verified its actor and tenant scope
afterward. These runs did not use Keycloak or enable normal platform access.

The later `AutoCare360_PlatformRequestMutation_Integration` run applied 32
migrations and passed synthetic OIDC/SQL request update, scheduling and
cancellation, claims, stock, work, billing and delivery checks. It covered
platform-only same-actor claim review, stock approval, work inspection and
payment reversal, selected employee denials and injected audit rollback. It is
not a real-Keycloak or normal-application run. An earlier
`AutoCare360_PlatformBillingDelivery_Integration` attempt passed billing and
delivery but failed a later estimate assertion that assumed one estimate; the
assertion was corrected and fresh later catalogs passed. All are retained.

The synthetic runs `AutoCare360_PlatformGarageReadsFinal_Integration` and
`AutoCare360_PlatformReadExpansion_Integration` exercised the scoped read
boundary. The latter checked customer, vehicle and service-request lists,
pagination, selected-garage isolation and denial after revocation. These are
test-host routes, not normal application endpoints.

The fresh `AutoCare360_KeycloakFinal33_Integration` baseline passed the
synthetic SQL harness, but its real-Keycloak run was not started: a point-in-time
preflight observed another session and request which disappeared before their
owner could be identified. No Keycloak-user assignment was created there.
That catalog has the earlier 33-migration schema and is not a valid target for
the current model or for a later real-Keycloak test.

The fresh `AutoCare360_PlatformHistoryLink_Integration` run applied 35 migrations
and passed the synthetic SQL harness, including workspace history after an audited
platform self-inspection, the exact inspection-event audit link, employee actor
reconciliation, tenant isolation, replay, revocation, and injected rollback.
An earlier `AutoCare360_PlatformWorkspaceReads_Integration` run exposed that
history omitted the allowed platform self-inspection; that retained database was
not modified by the fix. Neither run validates real Keycloak or normal-app access.
The later `AutoCare360_PlatformHistoryNegative_Integration` attempt failed when
the fixture tried to modify an immutable audit record. The corrected test checks
that rejection, and the full 35-migration synthetic run passed on the fresh,
retained `AutoCare360_PlatformHistoryImmutable_Integration` catalog. The
The later `AutoCare360_PlatformHistoryMismatchRerun_Integration` synthetic run
also checked that an audit linked to a different valid work event does not admit
the delivered visit into service history. The test changed that synthetic link
only within a transaction, rolled it back, and verified the original link was
preserved. The first attempt selected the wrong work order and failed; its
retained `AutoCare360_PlatformHistoryMismatch_Integration` catalog was cleaned
up by the guarded audited synthetic revocation path.

The later fresh `AutoCare360_PlatformDetailReads_Integration` run applied 35
migrations and passed synthetic OIDC/SQL detail reads for customers, vehicles,
requests, orders, estimates, claims, work, invoices and deliveries. It checked
the successful actor/session audit entries and denied the same IDs after
switching to the other garage. It did not use real Keycloak or exercise the
normal host's authorization policy. The catalog is retained.
The failed negative-test catalog initially retained one active synthetic
assignment and an unrevoked synthetic session. A sleeping SQL Server system
session delayed cleanup. After the other session disappeared, the fixed-target
cleanup path was exercised against `AutoCare360_PlatformCleanup_Integration`,
then run against the original failed catalog. Both paths use the audited
assignment and session revocation stores. Independent read-only checks found
zero active assignments and unrevoked sessions in the failed catalog and one
revocation audit for each affected record. These are synthetic identities, not
the real Keycloak-user assignment; normal platform access remains disabled.

## Historical rerun commands (do not repeat)

Prerequisites: Windows user authorized to create a local SQL Server database,
SQL Server `MSI\SQLEXPRESS` online, .NET 10 SDK and restored project packages,
and the reviewed repository tree. The API and harness builds do not invoke an
Angular build or overwrite the existing generated Angular assets. Before
running the harness, independently inspect the live instance and existence
using a read-only query in `master` (for example, with a current `sqlcmd`):

```powershell
sqlcmd -S 'MSI\SQLEXPRESS' -d master -E -C -b -Q "SELECT CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')) AS MachineName, CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName')) AS InstanceName, DB_NAME() AS CurrentDatabase, HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW ANY DATABASE') AS CanViewDatabases, DB_ID(N'AutoCare360_PlatformDemo_Rerun_Integration') AS TargetDatabaseId"
```

The rerun catalog now exists, so the command below must not be run again.
The historical preflight required `MSI`, `SQLEXPRESS`, `master`, permission value `1`, and a NULL target ID.
If `sqlcmd` or read-only verification is unavailable, stop rather than assume.
The approved historical run used these commands; they are shown for the record:

```powershell
dotnet build src/AutoCare360.Api/AutoCare360.Api.csproj --configuration Release -m:1
dotnet build tests/Integration/PlatformDemo/PlatformDemo.Validation.csproj --configuration Release -m:1
dotnet tests/Integration/PlatformDemo/bin/Release/net10.0/AutoCare360.PlatformDemo.Validation.dll --create-fresh --catalog-rerun
```

The harness repeated the server and absence checks itself. It created and kept
the new catalog with 14 migrations, synthetic tenant/customer/workshop rows,
synthetic platform assignment rows and redacted audit events; the transaction
fault and concurrency tests also leave their successfully committed synthetic
fixtures and audit records. It does not read, migrate or modify `AutoCare360`,
`AutoCare360_AC004D_Integration`, `AutoCare360_AC004D_Rerun_Integration`, or
the retained `AutoCare360_PlatformDemo_Integration` catalog.
There is no cleanup or drop. Verify the console reports all PASS markers and
the retained catalog name; inspect failures without publishing SQL exception
messages or sensitive values. The Keycloak data store is not used.

## First local Keycloak assignment: separate future work and approval

The SQL harness above uses only synthetic subjects. It does not create the
first Keycloak-linked assignment. A separate [test-only Keycloak SQL demo](../KeycloakSqlDemo/README.md)
completed one separately approved grant-and-revocation run against the retained
database. Review that workflow and obtain separate approval before any further
run. The workflow authenticates the existing Keycloak user through the
maintained OIDC handler, derive the exact issuer and stable subject from its
validated server-side platform session, and bind a short-lived pending request
to that session. A browser-supplied subject, email, role or claim must never
select an assignment. It must present the identity privately for independent
comparison with the local Keycloak administrator's verified user record and
require an explicit approval by a separate authorized operator or the user
after independent verification. The operator must approve the exact identity,
permission, target server and catalog before the command calls the internal
grant operation. Record the approver and lifecycle outcome in a reviewed audit
design; the existing audit schema does not yet attribute an operator.

After a separately approved grant, use the same isolated, explicitly reviewed
test host to check denial before grant, list/detail access after grant, and
denial on the next request after a separately approved revoke. Revoke by the
opaque assignment ID selected from that trusted workflow, commit revocation and
its audit event together, then verify the stored active state and the next
authorization denial. Also terminate the local application session; provider
session or account disablement requires separate handling. Do not activate the
normal production policy. The bootstrap, approval mechanism and isolated SQL
host guard are in the separate test executable, not this harness or normal
production runtime; the combined real-local-Keycloak/SQL path was tested once.

# Isolated Keycloak + SQL platform demonstration

## Separate bound-session validation

`Run-BoundSessionValidation.ps1` invokes a separate opt-in test host against the
fixed `MSI\SQLEXPRESS / AutoCare360_PlatformTicket_Integration` catalog. The
host uses the real Keycloak handler and the unregistered database-bound ticket
store; it leaves the application's directory policy deny-all. Normal database
services are replaced by throwing proxies. The session store's connection guard
checks the exact local instance/catalog and its EF commands are limited to the
session and access-audit tables. The local SQL connection uses the existing
`TrustServerCertificate=true` convention; this guard is not an OS-wide SQL
sandbox or a defense against local server impersonation.

One automated run passed real local Keycloak sign-in, callback replay denial,
directory denial and logout. It verified the captured validated session was
revoked in SQL, its two lifecycle audit events were recorded, earlier sessions,
assignments and audits were unchanged, and no assignment was created. The
fixed target then contained 17 migrations, five revoked sessions, seven inactive
synthetic assignments and 38 access-audit events. Its exact baseline checks make
this one-shot fixture refuse a repeat; inspect and deliberately update the test
plan rather than bypassing them. The browser receives protected synthetic test
credentials and retains normal TLS certificate validation; credentials, codes,
tokens, identity values and callback query strings must not be logged.

This validates binding and logout, not a garage operation, Super Administrator
access, provider-side logout or a production security review.

This is a **test-only executable**, not a production registration or an enabled
platform administrator. One separately approved run against the retained SQL
test catalog completed with real local Keycloak sign-in, operator identity
comparison, denial before grant, a directory read, revocation and denial after
revocation. A post-run comparison confirmed the new assignment was inactive,
the expected audit records existed and prior records were unchanged. This is
not a production authorization test. Do not launch it again without separate
approval for database access and any resulting audit or assignment writes.

## Target and safeguards

The only accepted target is `MSI\SQLEXPRESS` /
`AutoCare360_PlatformDemo_Rerun_Integration`, with Windows authentication. Each
connection checks its fixed configuration before opening and verifies the live
machine, instance and catalog before queries or writes. No migration, database
creation, drop or SQL configuration is performed. Startup checks the complete
17-migration sequence, exact synthetic garage/workshop/customer fixtures, and
the two expected inactive synthetic assignments from the successful harness.
It refuses unexpected fixture contents or more than one additional active
assignment. A directory wrapper validates every returned garage and workshop
against the startup manifest and refuses unexpected data. Other application
database services are blocked; the test host exposes only the local platform
authentication and read-only directory routes over loopback HTTPS.

Reusing the retained test database is reasonable only after a new read-only
verification of server, catalog, schema, expected fixtures and existing
assignments, with other writers stopped. The startup checks are useful guards,
not a backup, a proof that the catalog has never contained real data, or a
substitute for SQL least privilege. The SQL connection follows the existing
local convention of `TrustServerCertificate=true`, so the server certificate is
not independently validated. The fixed local instance check is not a defense
against a hostile process impersonating that instance. Never use this fixture
with the application database or production data.

The app still uses the maintained OIDC handler and normal TLS validation for
Keycloak. The local host keeps the production policy unchanged outside this
executable. Within the executable, a separate test-only policy requires a
validated platform cookie, the real assignment evaluator and SQL store, and a
closed-by-default gate bound to the captured cookie. No HTTP endpoint can grant
or revoke an assignment. The host accepts only local HTTPS at
`https://localhost:55643`, and a pending identity expires after at most five
minutes. It revalidates the same server-side session immediately before grant.
The user must independently compare the issuer and subject shown in the private
local console with the Keycloak administrator's verified record before typing
`GRANT`; email, headers and browser-supplied identity claims are not used.
If the host stops, its fixed stage, exception type, and (for session capture)
`NotCaptured` or `Expired` status can be shared for diagnosis. Do not share
the subject, cookies, callback URL, credentials, tokens or raw logs.
If an unexpected callback error occurs, the isolated host can also show a
fixed `DEMO_CALLBACK_FAILURE` category in its private console. The diagnostic
does not output the exception message or URL and leaves the normal sanitized
HTTP error response unchanged.
For this local Keycloak setup, open `https://localhost:8443/admin/` in a
private browser session, sign in with the existing bootstrap administrator,
select realm `autocare360`, open **Users**, and inspect the existing synthetic
user's immutable user ID on its details page. The existing local
`IdentityDemo\Show-BootstrapAdmin.ps1` and `IdentityDemo\Show-TestAccount.ps1`
windows can reveal those account credentials privately when needed; do not
copy credentials or the subject into chat or logs. The operator compares that
user ID with the console subject and verifies the exact realm issuer and target.
Keep the console private and do not capture its output, since it displays the
stable subject for verification. Secrets, tokens, callback queries and cookie
values are not printed or intentionally logged.

## Proposed run, only after explicit approval

Prerequisites: Keycloak is already running with its existing local realm and
synthetic user; the local certificate is trusted in the user's context; port
55643 is free; the user runs a private, non-redirected local PowerShell console;
and the fixed SQL catalog is available. After separate approval for read access,
first perform a read-only SQL `master` identity and catalog check:

```powershell
sqlcmd -S 'MSI\SQLEXPRESS' -d master -E -C -b -W -s '|' -Q "SET NOCOUNT ON; SELECT CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')) AS MachineName, CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')) AS InstanceName, DB_NAME() AS CurrentDatabase, HAS_PERMS_BY_NAME(NULL,NULL,'VIEW ANY DATABASE') AS CanViewDatabases, DB_ID(N'AutoCare360_PlatformDemo_Rerun_Integration') AS TargetDatabaseId"
```

Stop unless the identity is `MSI`, `SQLEXPRESS`, `master`, permission is `1`
and the target ID is non-null. Then inspect only the exact target, using a
second read-only query. This prints counts, not subjects or credentials:

```powershell
sqlcmd -S 'MSI\SQLEXPRESS' -d 'AutoCare360_PlatformDemo_Rerun_Integration' -E -C -b -W -s '|' -Q "SET NOCOUNT ON; SELECT CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')) AS MachineName, CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')) AS InstanceName, DB_NAME() AS CurrentDatabase, (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory) AS MigrationCount, (SELECT COUNT(*) FROM dbo.Tenants) AS GarageCount, (SELECT COUNT(*) FROM dbo.Workshops) AS WorkshopCount, (SELECT COUNT(*) FROM dbo.Customers) AS CustomerCount, (SELECT COUNT(*) FROM dbo.PlatformAccessAssignments WHERE Issuer=N'https://localhost:8443/realms/autocare360' AND SubjectId IN (N'synthetic-platform-subject',N'synthetic-atomic-revoke') AND Permission=1 AND IsActive=0) AS ExpectedInactiveAssignments, (SELECT COUNT(*) FROM dbo.PlatformAccessAssignments WHERE SubjectId NOT IN (N'synthetic-platform-subject',N'synthetic-atomic-revoke')) AS OtherAssignments"
```

For a first grant, stop unless the identity is `MSI`, `SQLEXPRESS`, the exact
target catalog, and counts for a previously unused target are 17, 2, 2, 2, 2 and 0 respectively. The retained
rerun target has one additional, previously revoked Keycloak assignment; verify
it against the independently authenticated test identity before reactivation.
The retained target was upgraded to 15 migrations after its target and fixture
state were verified; the three existing assignments and 17 prior audit events
were retained at the time of migration. The later real local Keycloak test
passed denial, reactivation, synthetic directory access, revocation and denial.
The post-test catalog had three inactive assignments and 23 audit events. The
updated host now requires the subsequent actor and session migrations, so it will
refuse that 15-migration catalog unless it is deliberately upgraded.
The host
also verifies exact migration IDs, names, ownership and assignment fields.
These count checks alone do not verify content or concurrent activity. For
recovery, one additional active assignment is allowed only when the host
matches it to the newly validated session; it offers revoke, not grant. Stop if
any other process may write to the catalog. This reuse is a separate
authorization from the earlier fresh-catalog harness run.

From the repository root, after review and approval, open PowerShell directly
in the user's interactive Windows desktop. A console launched by a background
automation process may be hidden from the desktop and cannot be used for the
private approval. The wrapper explicitly loads the built-in PowerShell modules
needed to read the protected credentials. Its optional `-CheckPrerequisites`
mode checks only command and file availability; it does not read credentials,
connect to a database or start the host.

Run in that private PowerShell window:

```powershell
dotnet build tests/Integration/KeycloakSqlDemo/KeycloakSqlDemo.csproj --configuration Release -m:1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/Integration/KeycloakSqlDemo/Run-Demo.ps1
```

The wrapper reads the existing DPAPI-protected Keycloak client and keystore
passwords into the process environment without printing or putting them on the
command line. Sign in using the existing private test-account window and the
displayed local URL. Press Enter in the demo console, then compare the printed
issuer, subject, permission, server and catalog with the independently
verified Keycloak user and target. Only after explicit approval, type `GRANT`
in that private console. Before this point the directory is denied. Lowercase
`grant` is also accepted; the entire word is required. After a
successful grant, the host checks an authorized directory request and the
browser can view the synthetic garage JSON at the printed URL. Press Enter to
revoke; the host also attempts revocation when the five-minute window expires.
It checks the stored inactive state and that the next request is
denied, then stops and clears the process-local session.

## Expected writes and recovery

Starting and signing in do not grant an assignment. Directory authorization
checks can write redacted **ineligible** audit events even before grant. A
grant inserts one `PlatformAccessAssignments` row for the validated issuer,
subject and read permission and an `AssignmentGranted` audit row in the same
save. Successful and denied directory checks write redacted evaluation audit
rows. Revocation changes that assignment's `IsActive` to false and writes an
`AssignmentRevoked` audit row in the same save. The catalog and audit records
remain. No garage, customer, workshop or application database record is
deliberately changed. Keycloak may record its normal local login/session
activity in its own separate data store. The existing audit format does not record the
approving operator; it is insufficient for production governance. Evaluation
events describe assignment eligibility, not the final result of the additional
test-only gate, so an eligible event can coexist with a gate denial.

On ordinary timeout, failure or exit after a confirmed grant, the host closes
its gate and attempts automatic revocation. A forced termination, SQL outage, or an
uncertain commit can leave an active assignment. Do not assume cleanup
succeeded. With separate approval to reconnect, restart this same guarded
executable, sign in as the **same** identity and independently verify it. If
the sole extra assignment is active and matches that validated session, the
console offers only `REVOKE`; the gate stays closed throughout recovery. If
the database contains another unexpected identity or inactive extra
assignment, startup stops for review. The unique index retains a revoked
assignment, so a second grant to the same subject is not supported by this
demo; do not delete it to rerun. If recovery cannot establish the target,
session or assignment, stop and request a separately reviewed remediation.

The completed run exercised the combined path once; it does not establish
production readiness or cover all failure and concurrency cases. MFA assurance,
provider-account disablement, full revocation, operator audit,
recovery, concurrency review and independent security review remain before any
real-data or production use.

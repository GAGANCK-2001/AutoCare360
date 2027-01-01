# Platform actor and garage operations: proposed design

Working-tree update: `PlatformIdentity:LocalWorkspaceEnabled` is an explicit,
default-off opt-in restricted to the guarded local Keycloak host. It installs
the SQL-bound ticket store and a Super Administrator assignment policy; it is
not yet validated end to end in that host and must not be enabled for use yet.
The selection coordinator shares one selected garage per platform session,
while separate browser tabs retain independent displayed workspace state. The
normal workspace routes now require an expected garage header and compare it
with the selected garage under the selection gate before entering a transactional
operation. The Angular client attaches its confirmed selection to workspace
operations; a missing, ambiguous or stale value denies the operation. This value
is a safety check, never an authorization credential. The isolated TestServer
and SQL run on `AutoCare360_PlatformStaleTabRerun_Integration` paused an
in-flight write, verified a garage switch waited for it, rejected a stale write
after the switch, and checked replay rollback after injected audit failure. The
earlier `AutoCare360_PlatformStaleTab_Integration` run is retained after a test
fault remained armed and caused a later fixture failure. Its synthetic active
assignment and session were subsequently revoked with audit records through
the guarded cleanup. The corrected rerun
does not establish the complete normal-host browser flow.
The Angular workspace has customer and vehicle create/edit/delete forms, plus
service-request creation, scheduling, check-in, cancellation and conversion,
and inventory part registration, stock receipt, reservation, release,
adjustment request and approval, plus estimate submit, approval, decline and
cancellation controls. Estimate creation from repair orders, draft editing and
revision creation now have line editors which load current versions and retain
existing pricing inputs; creation and revision retries retain request keys;
the vehicle list also provides paged service-history reads. Other operation
forms and several lookups remain unfinished. Parts, reservations,
adjustments, stock history, technicians, stock locations and eligible order
lookups use distinct operation audit codes 420–429.

The fresh synthetic `AutoCare360_PlatformLookup_Integration` SQL harness passed
all 35 migrations, lookup pagination, selected-garage audit attribution and
cross-garage stock lookup checks. A copy-only checksum backup of that catalog
was verified and restored to the separate retained
`AutoCare360_PlatformLookup_Restore_Integration` catalog; migration, customer
and operation-audit counts matched and `DBCC CHECKDB ... PHYSICAL_ONLY` passed.
This is a synthetic recovery rehearsal, not a current application backup.
The later fresh `AutoCare360_PlatformEligibilityLookup_Integration` run passed
the expanded lookup pagination, actor/session attribution and selected-garage
isolation checks alongside the existing synthetic workflow harness.
The application catalog was inspected read-only: it had 13 migrations, four
customers (two with unknown tenant ownership) and no other catalog connections
at the time. The two unassigned customers have no linked vehicles and predate
the sole existing garage; these facts do not establish their ownership. A fresh
copy-only checksum backup, `AutoCare360_preplatform_20270101.bak`, was created
and passed `RESTORE VERIFYONLY`. A future migration still needs a current backup
and recheck of writers and data immediately before it runs. No application
migration or grant was applied in these stages.

An isolated real-Keycloak browser run passed sign-in, callback replay denial,
logout, synthetic assignment/revocation and employee-claim forgery checks with
its database boundary blocked. This does not validate the SQL-backed normal
host. Keycloak's client registers only the `localhost:55643` callback; the
employee API was temporarily stopped and then restarted against the documented
local application catalog with its existing Data Protection keys. Its home page
and employee CSRF endpoint responded after restart. The reference catalog still
contains one inactive directory-read assignment and 15 migrations; no new
platform grant was made.

Status: an actor/audit foundation and several operation paths are implemented
and exercised by isolated test hosts. The normal application's platform
policy remains deny-all unless the unvalidated local Keycloak workspace opt-in
above is set. Selection is not an authorization credential. The design below
must be completed and tested before a grant is usable in the normal application.

The guarded local host now registers the workspace boundary services and shares
one selection coordinator across requests, with a scoped database store for
each selection operation. Some platform transport routes exist, but the
SQL-bound platform ticket store and assignment policy are installed only by
the default-off local Keycloak workspace opt-in. The default policy remains
deny-all.
Lifetime tests do not establish a successful normal-host or Keycloak workflow.
The detail-read boundaries for nine record types now have synthetic SQL tests
covering selected-garage results, actor/session audit attribution and
cross-garage denial. They are not a real-Keycloak or normal-host test.
The workspace transport now maps the existing scoped read boundaries and the
implemented customer, vehicle, service-request, estimate, claim, inventory,
work, billing and delivery writes. These mappings remain behind deny-all and
have not yet passed an authenticated normal-host integration test. Directory
eligibility for an explicit Super Administrator assignment is implemented as a
separate, fail-closed eligibility check; it is not authentication and is not
wired into the directory policy.

## Current surface and attribution inventory

The platform directory currently has list and detail reads only. Garage
administration exposes tenant and workshop/employee summary reads. Employee
`account.self`, logout and employee authentication describe the employee's own
account and session; they cannot be made platform actions by mapping the
platform identity to an employee. The application has account-management
services, but the listed `users.manage`, `users.assign_role` and `users.recover`
permissions do not by themselves establish an HTTP management endpoint.

Current operational APIs cover customers and vehicles; service requests and
conversion to repair orders; estimates; insurance claims; inventory; work
execution; billing and payments; vehicle delivery; and service history. All
their reads must use a validated selected garage, including reads with no actor
column. All their mutations currently require `OperationalWrite`, an employee
ticket, a tenant derived from that ticket, and employee-role revalidation in a
serializable transaction. The work service additionally uses the actor ID for
technician-specific visibility; platform access must have an explicit manager
path rather than pretending to be the assigned technician.

| Area | Existing actor references and replay records |
| --- | --- |
| Service requests | `ServiceRequests.CreatedById/UpdatedById`, `ServiceRequestHistory.ActorId`, and `ServiceRequestReplays` keyed by tenant, actor and key. The proposed migration changes actor FKs to the tenant-scoped actor registry. |
| Repair orders | `RepairOrders.CreatedById` and `RepairOrderConversionReplays` use tenant-scoped actor FKs in the proposed migration; replays use tenant, actor and key. |
| Estimates | `Estimates.CreatedById`, `EstimateRevisions.CreatedById`, `EstimateEvents.ActorId`, and actor-keyed `EstimateReplays` use tenant-scoped actor FKs in the proposed migration. |
| Claims | `InsuranceClaims.SubmittedById/ReviewedById`, `ClaimSubmissions.SubmittedById`, `ClaimDecisions.ActorId`, `ClaimEvents.ActorId`, and actor-keyed `ClaimReplays` have tenant-scoped employee FKs. |
| Inventory | `StockAdjustments.RequestedBy/ApprovedBy`, `StockMovements.ActorId`, and actor-keyed `StockReplays` have tenant-scoped employee FKs. |
| Work | `WorkAuthorizations`, `WorkAssignments`, `WorkRecords` and `WorkEvents` have employee FKs on `ActorId`. `WorkTasks.CreatedBy`, `WorkStockEntries.ActorId` and actor-keyed `WorkReplays` also record actor IDs. `WorkExecutions.TechnicianId` and `WorkAssignments.TechnicianId` identify actual employees and must keep employee FKs. |
| Billing and payments | `BillingInvoices.CreatedBy`, `BillingPayments.ActorId`, `BillingPaymentReversals.ActorId`, `BillingEvents.ActorId` and actor-keyed `BillingReplays` record actor IDs; their present configuration does not enforce an employee FK on those actor fields. Preserve their existing history when introducing typed attribution. |
| Vehicle delivery | `VehicleDeliveries.PreparedBy/CompletedBy`, `VehicleDeliveryEvents.ActorId` and actor-keyed `VehicleDeliveryReplays` have tenant-scoped employee FKs. |
| Customers, vehicles, garage and history reads | These require tenant isolation and policy checks even where their present records lack an actor FK. Add an actual operation audit rather than assuming selection audit proves a read or write occurred. |

This inventory describes the currently implemented surface; any newly added
endpoint must be reviewed and added explicitly before platform authorization.
Existing tenant query filters, the tenant write guard, immutable history rules,
financial/balance constraints, idempotency fingerprints and replay semantics
remain in force.

## Intended actor and session model

Use an immutable tenant-scoped actor registry, with an explicit employee or
platform kind. An employee actor links to the existing `(TenantId, EmployeeId)`;
a platform actor links to the platform assignment and selected tenant, never to
an employee account. Backfill employee actor rows from existing employee IDs so
historical actor values and replay keys remain meaningful. A platform actor ID
is a separate server-generated ID unique within that tenant. Creation and
lookup must be concurrency-safe, retain disabled/revoked actor history, and
never automatically create an employee or grant a role. Employee creation
must create its corresponding actor atomically.

The proposed `AddGarageActorFoundation` migration creates the separate
`GarageActors` and `PlatformOperationAuditEvents` tables and backfills employee
actors from the employee rows present when it runs. The application context
filters both by tenant and rejects actor/audit updates or deletion. The new
tables are not proof of authorization. The proposed `MaintainEmployeeGarageActors`
migration reconciles employees added after the backfill and installs a SQL Server
insert trigger to create employee actors within the employee insert transaction.
It holds an exclusive employee-table lock from reconciliation through trigger
installation, and fails on conflicting actors. EF uses a trigger-compatible output
form. Synthetic first-administrator and employee creation, transaction rollback,
and employee-table lock checks passed in a fresh isolated catalog. The migration
can block employee writes and needs operational review before normal deployment.
The actor audit's composite FK binds each event to a platform-kind actor in the
same tenant. These application guards do not protect against a database owner
directly altering the tables. The migration must not run concurrently with
employee creation if its backfill is to describe a consistent point in time.

The migration passed a staged synthetic SQL test on
`MSI\SQLEXPRESS / AutoCare360_PlatformActors_Rerun_Integration`, including an
employee created before the migration. The first catalog,
`AutoCare360_PlatformActors_Integration`, is retained after a fixture expected
the wrong SQL error number; its one active synthetic assignment was revoked and
audited. A later fresh `AutoCare360_PlatformActorStore_Integration` run passed
the unregistered attribution store, per-garage actor uniqueness, audit rollback,
and assignment-lock/revocation ordering checks. Each catalog remains isolated;
none of those checks authenticates a platform session or performs a garage
operation.

Migrate only actor references to the registry; retain employee FKs for genuine
employee targets, including technician IDs, account challenges and employee
sessions. Backfill and validate every affected table before replacing an FK.
Retain the `(TenantId, ActorId, Key)` replay identity and existing fingerprints,
with a distinct immutable platform actor ID per assignment and garage. Do not
reinterpret historical actor IDs, delete history, or collapse employee and
platform identities. Add composite tenant-scoped FKs and checks so an actor
from one garage cannot be attributed to another. Inspect generated SQL and
validate existing data before applying the migration.

The platform cookie must authenticate through its dedicated handler; an email,
employee role, request field, or constructed identity object cannot prove
authentication. An explicitly selected active garage is resolved server-side
after authenticating the platform cookie and finding exactly one active Super
Administrator assignment for the validated issuer and stable subject. The
selection is bound to that server-side session; a client-supplied tenant ID is
never accepted as proof. A switch of garage creates a new scoped request and
must not leave cached data from the prior garage visible.

The next isolated selection slice uses a bounded process-local selection map
keyed by the server-held ticket's session ID, matching the lifetime of the
current process-local ticket cache. A request must authenticate the named cookie
and match its server-held identity before it can request a garage. The SQL
selection transaction rechecks the session, exactly one active Super Administrator
assignment, and the active garage under locks; it creates or reuses that
garage's platform actor and appends a selection audit event in the same
transaction. Only after commit is the selection associated with the session.
Restart clears the selection; expiry and subsequent session or assignment
revocation deny future use. Selection is not operation authorization: every
future operation must recheck state in its own transaction, and a real HTTP
selection endpoint must enforce antiforgery. This slice is not registered in the
normal application or exposed through a production endpoint.

The current process-local ticket store is insufficient for transactional
revocation. Introduce a durable server-side platform session with expiry and
revocation, associated with the validated provider identity and represented by
an opaque protected cookie; do not store provider tokens or raw cookie values
in logs. On every platform write, authenticate the cookie, open the write
transaction, lock and revalidate the durable session, exact active assignment,
actor and selected active garage, execute the tenant-scoped operation, and
persist attribution/audit in the same transaction. Logout and assignment
revocation must acquire compatible locks, so their commits serialize with
in-flight writes. Recheck session expiry before committing and bound transaction
duration. Reads require fresh authorization and tenant scope too. A failed
authorization or audit must fail closed; cancellation and database failure must
not commit a partial operation. Explicitly test both possible revocation/write
orderings and document that a write already committed before revocation is not
retroactively undone.

The proposed `AddPlatformSessionFoundation` migration adds versioned session
state and an optional session reference on access audit records. Its unregistered
store can create and revoke synthetic state, and its transaction-only state
guard locks and checks session and assignment rows. Neither component authenticates
a caller. An unregistered `DatabaseBoundPlatformTicketStore` now binds a
validated Keycloak callback to the SQL state through a server-held ticket; it
checks the exact issuer and subject and live state on retrieval. It is enabled
only in test hosts. It uses a process-local ticket cache, so restart invalidates
cookies even though their SQL rows remain until revoked or expired. It does not
yet bind the session to a selected garage or transactionally authorize an
operation. No tokens or cookie values are stored in these records.

The staged synthetic harness passed all 17 migrations on the fresh retained
`MSI\SQLEXPRESS / AutoCare360_PlatformSession_Integration` catalog. It checked
session expiry, mismatched identity and missing assignment denial, session
creation and revocation audit rollback, and SQL locking of synthetic session
and assignment rows. The final fixture state had one revoked session and seven
inactive assignments. This does not establish cookie binding, provider sign-in,
transaction-bound real operations, or authorization for a real user.

A subsequent isolated test against real local Keycloak and the fixed
`AutoCare360_PlatformTicket_Integration` catalog passed validated sign-in,
callback replay denial, the normal deny-all directory policy, logout and SQL
session revocation. A test-only host installed the binding and blocked normal
database services; it compared all prior session, assignment and audit records
before and after. The run added one revoked session and two audit events, with
no assignment. This validates authentication binding only, not garage selection,
operation authorization, durable cookies across restart, or Super Administrator
access. Keycloak's own local data store may record its normal login activity.

The unregistered selection coordinator now binds selection to the authenticated
server-held platform cookie session. Its SQL store locks and checks the session,
active Super Administrator assignment, and active garage in one transaction;
it creates a garage-specific platform actor and records the successful selection
with the session, actor, garage and correlation ID atomically. Switching to an
unavailable garage clears the prior selection. The process-local selection is
discarded on restart and cannot authorize a later operation; every operation
still needs its own transactional checks. Failed selections are denied but are
not yet durably audited. A future browser endpoint must include CSRF protection.
No selection route or store is registered in the normal application.

The selection audit migration adds a nullable session foreign key and requires
it for selection events; existing audit rows remain intact. It passed the fresh
synthetic SQL harness on `MSI\SQLEXPRESS / AutoCare360_PlatformSelection_Integration`
with 18 migrations. That run used a synthetic OIDC provider, not a real Keycloak
login, and did not exercise garage operations. The normal platform policy remains
deny-all and no real-user assignment was granted. Existing Keycloak demo hosts
that require the prior exact migration set need a separately reviewed target and
fixture update before they can run against this model.

### First operational write: service-request creation (not yet supported)

Service-request creation is the proposed first operational slice because it is
an existing tenant-scoped write with an actor-scoped idempotency key and history.
It checks that the customer and vehicle belong to the garage, allocates the request
number in a transaction, and records a replay for the actor. It therefore exercises
both tenant isolation and replay rather than introducing a separate demonstration
operation. The proposed migration changes the creator, updater, history and replay
foreign keys to tenant-scoped garage actors after employee reconciliation. A staged
synthetic SQL test created an employee request before that migration and replayed
and updated it afterward, preserving historical actor IDs and the replay key. This
migration is not applied to the normal application database, and does not map a
platform identity to an employee.

The unregistered coordinator provides a test-only operation lease that pins
the selected garage while a callback runs, so a concurrent garage switch cannot
change the scope mid-operation. This lease authenticates the platform cookie and
checks the server-held selection; it is not operation authorization. The eventual
write must lock and revalidate session, assignment, active garage and actor inside
its own transaction, then atomically commit the service request, replay and actual
operation audit. Its request boundary must enforce antiforgery. The lease now uses
a bounded per-session gate: a garage switch waits for that session's operation,
while unrelated sessions can proceed. In-flight and waiting references prevent
a gate from being removed and replaced. Capacity and deployment availability
still need review before production.
The isolated synthetic TestServer host connects that lease to an unregistered
service-request creator. The creator locks and revalidates the SQL session,
assignment, active garage and selected actor in the same transaction as request,
history, replay and operation audit writes. It identifies the request by ID in the
audit and records new creation and successful replay as distinct actions. The normal
application does not register this path or a platform write route. The test-only
route maps all failures to denial; an eventual user-facing API still needs reviewed
validation/conflict responses and CSRF protection.

The synthetic OIDC/SQL harness exercised creation, replay, conflicting keys,
customer and vehicle tenant boundaries, equal keys in different garages, injected
request/replay/audit failures, assignment lock contention and a same-session
garage switch. It did not use real Keycloak or prove every possible race. A real
Keycloak test subsequently passed on `MSI\SQLEXPRESS / AutoCare360_KeycloakRequest_Integration`
with 21 migrations. A separate loopback-only host compared the validated provider
identity with the uniquely confirmed prior demo record, denied selection before a
temporary assignment, created and replayed a synthetic service request, rejected a
cross-garage reference, revoked the assignment and denied the next request. It
verified platform actor and session audit attribution and retained earlier replay
and audit rows; the assignment was inactive afterward. This single successful run
does not validate production authorization, every possible failure or every race.

The platform path preserves expired replay rows, rejecting reuse of an expired
key instead of deleting it. The employee path retains its existing cleanup behavior.
The operation lease now propagates recognized service-request validation, conflict,
and not-found errors only after session and selection checks. The isolated route
maps them to 400, 409 and 404; unexpected failures still deny. A separate platform
antiforgery helper authenticates the server-held cookie and binds the token to the
SQL session. Tests reject reuse across two sessions for the same provider subject,
as well as missing tokens and revoked sessions. The local token endpoint does not
enable an operation or change the production deny-all policy.

The real-Keycloak rerun on `MSI\SQLEXPRESS / AutoCare360_KeycloakRequestFinal_Integration`
passed with 21 migrations, including missing-CSRF rejection, validation/conflict
responses, selection, request creation, replay, cross-garage denial and revocation.
The temporary assignment and session were revoked. The test host is isolated;
the normal application does not have an enabled platform session/assignment
policy, so these checks do not establish normal-app access.

After that earlier real-provider run, the branch added repair-order actor references
and test-only platform check-in and conversion stores, bringing the model to 24
migrations. On the fresh `AutoCare360_PlatformCheckIn_Integration` catalog a
synthetic OIDC session created, checked in and converted a request using the
same platform actor. The harness checked request and conversion history, audit,
replay, stale versions, cross-garage denial, revocation and injected rollback.
Its earlier repair fixture also checked assignment-lock contention and garage
switch ordering. The existing employee conversion and replay were staged across
the actor FK migration. A further real local Keycloak run on the fresh retained
`AutoCare360_KeycloakFinal24_Integration` catalog then passed the same-actor
creation, check-in and conversion flow, replay, CSRF, validation, isolation and
revocation. It checked existing request, history, replay and audit rows remained
unchanged; the temporary assignment and session ended revoked. Both runs use
test-only paths and do not enable the normal application policy or user interface.

The model contained 26 migrations for the following tests. The unregistered test-only estimate
boundary supports create, draft, submit, approve, decline and cancel, retaining
existing pricing and consent-evidence checks. It revalidates session, assignment,
garage and actor in the write transaction and records action-specific audit.
At that point estimate revision was denied because it could modify work-execution attribution.
The fresh `AutoCare360_PlatformEstimateDecisions_Integration` SQL harness passed
synthetic actor, tenant, replay, consent, decision, rollback and lock tests. A real
local Keycloak test on `AutoCare360_KeycloakFinal26_Integration` exercised request
creation, check-in, repair conversion and estimate creation, draft, submission and
approval with synthetic data and evidence. Its temporary assignment and session
were revoked. Neither test enables normal application access.
The subsequent `UseGarageActorsForWorkEvents` migration moves the work-event
actor foreign key to the tenant-scoped actor registry without changing IDs and
extends the audit constraint for revision and revision replay. Its automatic
downgrade is blocked to preserve platform attribution. On fresh catalogs
`AutoCare360_PlatformEstimateRevision_Integration` and
`AutoCare360_PlatformEstimateRevisionRollback_Integration`, the synthetic SQL
host passed estimate revision and replay with a work execution present, checked
the work event and audit actor, and injected work-event, replay and audit write
failures to verify rollback. This is still test-only and does not establish
normal platform access or full work-execution support.
The subsequent claims slice is also unregistered and test-only. It moves six
claim actor foreign keys to the tenant actor registry, retains replay history,
and records each platform claim action against the session and target claim.
For a same-actor review, its protected write boundary revalidates the session,
active assignment, tenant and actor; the exception has a distinct audit code.
The ordinary employee review method still rejects the submitter as reviewer.
Fresh SQL catalogs `AutoCare360_PlatformClaims_Integration` and
`AutoCare360_PlatformClaimsHistory_Integration` exercised the synthetic OIDC
path, review exception, action audit, replay, tenant and revocation denial,
and rollback on an injected audit failure. The latter staged employee claim
attribution before the migration and checked it afterward. These tests do not
provide a normal application endpoint, Keycloak validation, or complete claims
and operational coverage. The claim actor migration blocks automatic downgrade.
The work-execution slice is likewise test-only. It uses platform actor IDs for
work attribution while keeping technician references tied to employee records.
The synthetic SQL host exercised assignment, authorization, work actions,
same-platform-actor inspection and rollback, while confirming employee
self-inspection is rejected. Stock issue, return and release were exercised
through the work path on `AutoCare360_PlatformWorkStockFinal_Integration`.
The stock migration adds actor-kind-backed foreign keys and permits equal
requester and approver only for the same platform-kind actor. The SQL harness
checked historical employee-kind backfill, rejected employee self-approval and
forged actor kind, and tested platform self-approval and audit rollback. These
are synthetic SQL tests, not real Keycloak or normal-app authorization tests.
Database-independent tests also exercise ticket-store exhaustion after the SQL
session is created: cleanup revokes that session when the state store is
available. If revocation itself fails, no ticket is issued, but the database
row can remain unrevoked until it expires and requires operator investigation;
the test does not establish successful cleanup during a database outage.
Broader existing-data and operational review also remain necessary. The normal
production policy remains deny-all and no platform garage operation is exposed.

Audit actual operation, result, timestamp, selected garage, immutable platform
assignment/actor and correlation ID. Selection or assignment eligibility is
not proof that an operation succeeded. Record a failed attempt separately if it
cannot share a rolled-back transaction, without weakening denial if audit is
unavailable. Avoid tokens, credentials, callback queries, provider claims and
unnecessary personal information. Preserve existing event and audit records.

The service-history reader recognizes an approved same-platform-actor inspection
only when an audit record points to the exact inspection event. Migration
`LinkPlatformInspectionAudit` introduces that link and a composite foreign key;
the fresh 35-migration synthetic harness passed the linked history check. A
pre-existing exceptional-inspection audit without an event link causes the
migration to fail rather than inventing attribution. Investigate and reconcile
such records before any upgrade; automatic downgrade is blocked because it
would discard audit links. Schema changes and index replacement require a
reviewed maintenance window and tested backup and restore plan.

## Approval exceptions and validation

Employee stock adjustment and claim review reject the same actor on both sides.
The isolated implementation permits the same
actor on both sides only when the transaction-bound boundary has authenticated
and revalidated that exact platform Super Administrator actor and assignment.
Do not expose a client-controlled `isPlatform`, override flag or employee role
as proof. Keep the employee checks and database protection for employee actors;
any schema replacement must enforce actor kind and preserve existing rows. Both
actions and the exceptional approval must retain their separate actor-attributed
events. Other business, tenant and financial integrity checks remain enforced.
Work inspection also requires an independent manager: it rejects the assigned
technician and any actor who created a task or work record. The requested
platform exception separately audits that inspection in the isolated boundary;
the employee rule remains in place. A separately audited platform-only payment
reversal exception has synthetic SQL coverage; employees remain subject to the
independent-actor rule.

Before activation, test each implemented read and write, including replay with
the same key across actor kinds and garages; a forged claim, employee cookie,
wrong provider/subject, inactive or duplicate assignment, inactive garage,
wrong tenant and missing audit store must deny. Exercise transactional rollback
and concurrent session/assignment revocation against SQL Server. Test both
same-platform approvals and employee self-approval denial for stock and claims.
Run migrations and a real Keycloak operation flow against an isolated synthetic
database before reviewing the exact application catalog and enabling access.

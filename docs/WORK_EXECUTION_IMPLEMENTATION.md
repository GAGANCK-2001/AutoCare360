# AC-010B — Workshop Work Execution API

The execution lifecycle is separate from the Open Repair Order. One execution belongs to one order and has one active technician. The approved first-release baseline requires a current Approved Estimate revision, its recorded customer acceptance, and separate manager-recorded work authorization. Claims decisions and payments do not authorize work. Staff verification is application evidence only.

## API and permissions

All routes require a validated session. Writes require antiforgery, an `Idempotency-Key` (16–128 URL-safe characters) and, except creation, the current base64 `version` from the execution. A retry must use the same key and identical body. A changed payload or stale version returns 409. Foreign and missing resources return 404. Validation returns 400, denied permissions 403, unexpected failures sanitized 500.

- `GET /api/v1/work-executions?pageNumber=1&pageSize=10` and `GET /api/v1/work-executions/{id}` require `work-execution.read`. Technicians see only their current assignment. Responses include state, order number, technician, authorization identifier, version, tasks, records and history. Stock details and event reasons are withheld from technician-only access.
- `POST /api/v1/repair-orders/{id}/work-execution` initializes an execution. Manager authorization permission is required.
- `POST /api/v1/work-executions/{id}/assign` takes `technicianId`, `reason`; `authorize` takes `revisionId`, `reference`, `method` and `verifiedAtUtc`; `revoke` requires a reason. These require manager assignment or authorization grants. Evidence methods are InPerson, Phone or Written; references are bounded identifiers, not URLs or documents.
- `start`, `pause`, `resume`, `request-completion` require progress permission and the assigned technician. Pause requires a reason. `task` takes `text`, zero-based `estimateLineIndex`, and `partId` for a part line. `complete-task` takes `taskId`. `record` takes `kind` (labor, odometer, inspection-note or note), `text` and a bounded numeric quantity for labor/odometer. `request-correction` takes `originalId` and `reason`. These require assigned record permission.
- `correct` appends a manager correction referencing `originalId` and `reason`. `inspect-approve` and `inspect-reject` require an independent manager; rejection requires a reason. `close` and `cancel` require manager permission and reason. There is no reopening.
- `issue` takes `taskId`, `reservationId`, `quantity`; `return` takes `reservationId`, `issueId`, `quantity`; `release` takes `reservationId`, `quantity` (the exact unused hold). Manager permissions are required. Stock changes and linked movements commit with the execution. Cancellation requires returned issues and released holds. Closure requires released holds and current authorization.

All command paths above are relative to the execution URL. The protected write boundary rechecks the session and named permission. SQL transaction locks coordinate estimate, execution and stock writes. An Estimate revision change pauses affected work and revokes the current authorization. A fresh approved revision and authorization are required to resume. Reassign only while Ready or Paused. Posted records and movements remain immutable.

## Migration and rollback

`AddWorkExecution` adds execution, assignment, authorization, task, record, event, stock-entry and replay tables and an unfiltered unique movement index. Tenant-consistent foreign keys restrict parent deletion. The movement tenant link is added explicitly in the migration because legacy movement ownership is nullable. Existing ownership is not inferred. Downgrade drops the new tables and loses execution, authorization, audit and replay data. Posted inventory movements and existing balances remain; downgrade cannot reverse their physical effects. Stop writers, reconcile stock, preserve an approved backup and plan a reviewed recovery before any production rollback. Never apply this migration to an existing development database as part of validation.

## Validation

Run `dotnet test src/AutoCare360.sln -c Release` and `dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release`. The opt-in `dotnet run --project tests/Integration/WorkExecution/WorkExecution.Validation.csproj -c Release -- --create-fresh` creates a uniquely named local SQL Express database, verifies the live API session and retains the database. Normal CI does not require SQL Server. The harness uses synthetic accounts and data.

## Interview notes

The execution row version protects against stale edits, while the tenant-scoped application lock serializes replay and stock checks. A replay key is bound to the actor and command fingerprint. Composite foreign keys protect tenant relationships even if an application check is missed. Corrections append attributed records rather than rewriting history.

## Release limits

The browser workspace is deferred. Identity verification procedures, legal sufficiency, retention, mobile/offline access, billing and pending-Claims closure policy remain owner decisions. No production employee access or deployment is enabled by this story.

## AC-010D regression coverage

Database-independent tests cover execution transitions, role grants, exact authorization references, command validation, cancellation tokens and EF relationship metadata. Angular tests cover command routes, CSRF, version/key forwarding, identity changes, retry and preserved input. Chromium tests simulate manager and assigned-technician workflows, conflicts and mobile keyboard interaction.

```powershell
dotnet test src/AutoCare360.sln -c Release --filter FullyQualifiedName~WorkExecution
cd src/AutoCare360.Web
npm run test:ci -- --include='**/work-execution/*.spec.ts'
npm run test:e2e -- e2e/work-execution.spec.ts e2e/work-execution-regression.spec.ts
```

Browser responses are synthetic and intercepted; these tests do not establish SQL transaction or lock behavior. For actual persistence, use the separate opt-in [guarded SQL harness](../tests/Integration/WorkExecution/Program.cs), which requires an explicitly created fresh database and verifies the API session. Do not run it against a retained database. SQL was not rerun for AC-010D.

Consent verification procedures, legal sufficiency, retention policy and pending-Claims closure policy remain unresolved release gates.

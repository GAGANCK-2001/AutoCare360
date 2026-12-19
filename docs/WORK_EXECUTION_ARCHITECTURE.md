# AC-010A — Workshop Work Execution architecture

**Proposed design pending owner approval.** No implementation, migration or permission grant is included. Read the [decision brief](WORK_EXECUTION_DECISION_BRIEF.md), [requirements](WORK_EXECUTION_REQUIREMENTS.md) and [matrix](AUTHORIZATION_MATRIX.md#ac-010a-proposed-work-execution-permissions).

## Boundaries and model

Keep the existing Clean Architecture layers. The [order](../src/AutoCare360.Domain/Service/RepairOrder.cs) remains an Open intake snapshot today. The [Estimate](ESTIMATE_MANAGEMENT_ARCHITECTURE.md) owns priced revisions and customer decisions; [Claims](CLAIMS_MANAGEMENT_ARCHITECTURE.md) owns independently recorded insurer decisions. Inventory owns balances and movements. Work Execution coordinates authorized work without changing these historical records.

```mermaid
erDiagram
  REPAIR_ORDER ||--o| WORK_EXECUTION : has
  WORK_EXECUTION ||--o{ ASSIGNMENT : records
  WORK_EXECUTION ||--o{ WORK_TASK : contains
  WORK_EXECUTION ||--o{ WORK_AUTHORIZATION : records
  ESTIMATE_REVISION ||--o{ WORK_AUTHORIZATION : binds
  WORK_TASK ||--o{ LABOR_ENTRY : records
  WORK_TASK ||--o{ INSPECTION : checks
  STOCK_RESERVATION ||--o{ STOCK_ISSUE : supplies
  WORK_TASK ||--o{ STOCK_ISSUE : consumes
  STOCK_ISSUE ||--o{ STOCK_RETURN : reverses
  WORK_EXECUTION ||--o{ WORK_EVENT : audits
```

Propose one execution per tenant/order. Each assignment records technician, effective interval, assigning actor and reason. Enforce active same-tenant employee and workshop scope at write time. Work authorization binds exact approved revision, scope snapshot and verified evidence reference. Tasks carry state and assigned actor. Append labor, inspection, odometer and correction records with server UTC, actor and source references. Store bounded notes and controlled evidence references only. Keep immutable prior entries and revisions. Use restricted composite tenant foreign keys, unique execution/order, unique replay keys and row versions. Do not backfill ownership or infer historical work.

## Proposed API surface

Routes below are proposals, not available contracts. Require active session, named permission, tenant-scoped resource lookup and antiforgery for writes. Use Idempotency-Key and current execution version for commands.

| Method and route | Purpose |
|---|---|
| GET /api/v1/work-executions | Paginated scoped work list, assigned-only for technicians |
| GET /api/v1/work-executions/{id} | Minimal authorized detail and history |
| POST /api/v1/repair-orders/{id}/work-execution | Initialize execution for an eligible order |
| POST /api/v1/work-executions/{id}/assign | Assign or reassign a technician |
| POST /api/v1/work-executions/{id}/authorize | Record verified current customer authorization |
| POST /api/v1/work-executions/{id}/start | Start authorized work |
| POST /api/v1/work-executions/{id}/pause | Pause with reason |
| POST /api/v1/work-executions/{id}/resume | Resume after revalidation |
| POST /api/v1/work-executions/{id}/tasks | Record task or progress, labor and readings via bounded typed commands |
| POST /api/v1/work-executions/{id}/issues | Issue a specified reservation quantity to an authorized task |
| POST /api/v1/work-executions/{id}/returns | Return against a prior issue, or release unused reservation separately |
| POST /api/v1/work-executions/{id}/request-completion | Submit for inspection |
| POST /api/v1/work-executions/{id}/inspect | Record independent inspection |
| POST /api/v1/work-executions/{id}/close | Close with reason |
| POST /api/v1/work-executions/{id}/cancel | Cancel with reason and reconciliation |

Finalize separate request DTOs, field limits and permission names before implementation. Use 400 for validation, 401/403 for session/grant failure, 404 for foreign or missing resources and 409 for stale state, replay mismatch or insufficient quantity. Sanitize unexpected errors. Never accept tenant, actor, authoritative totals or timestamps from a client.

## Protected writes and concurrency

```mermaid
sequenceDiagram
  participant UI as Angular
  participant API as API
  participant DB as SQL Server
  UI->>API: Command, version, idempotency key
  API->>DB: Recheck session, permission, assignment and tenant
  API->>DB: Lock execution, authorization and stock reservation
  API->>DB: Validate quantities and append movement and audit
  DB-->>API: Commit command and replay result
  API-->>UI: Result or conflict
```

Use the existing operational write boundary and coordinate stock and work in one SQL transaction. Lock in a consistent order, validate current versions and reserve quantity under lock. An issue cannot exceed the unused reservation, and a return cannot exceed net issued. Update on-hand and reserved together for issue; return increases on-hand, and release reduces reserved only. Reject negative balances. Append compensating entries rather than editing posted movements. Replays bind tenant, actor, operation and payload; identical retries return the original result, mismatches conflict. Roll back execution, stock and history together. Existing Inventory does not implement issue or return, so a separately approved additive migration and coordinated API changes are required.

Recheck current approved revision inside the protected write. A replacement does not automatically authorize changed work. Pause affected tasks until new authorization is recorded; retain previous revision and decisions. Define policy for concurrent revocation and work already completed before enabling writes.

## Angular workflow

Add permission-aware navigation and a manager assignment view plus a minimal assigned technician queue. Display state, authorization scope, task progress and explicit actions. Use typed relative HTTP, CSRF bootstrap, version tokens, stable retry keys, and cancel requests and clear data on identity change. On conflict preserve input and refresh before resubmission. Use responsive keyboard-accessible forms. Do not cache sensitive records offline or expose Claims, prices or customer contact fields to technicians.

## Audit and rollout

Record actor, tenant, UTC time, transition, reason, revision and related movement identifiers in append-only history. Restrict history reads and avoid sensitive text in logs. Define retention and access review before production. Notifications and reporting require separate scope and recipient decisions. Deliver approved domain/persistence APIs first, then Angular, then dedicated concurrency and regression tests. No billing, payroll, supplier integration, payment or insurer portal is proposed for the first release.

## Decision boundary

The proposed initial assignment is unique per execution. Reassignment closes the previous interval and revokes access on subsequent requests. Separate correction requests from manager-posted compensating entries. Recheck authorization, assignment and stock versions at commit. A new revision does not automatically authorize a task. See the [decision brief](WORK_EXECUTION_DECISION_BRIEF.md) for unresolved coverage and retention decisions.

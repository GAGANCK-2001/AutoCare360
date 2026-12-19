# AC-005A — Service Request architecture

Status: proposed design. Read the [requirements](SERVICE_REQUEST_REQUIREMENTS.md) for assumptions and decisions requiring business approval. This story changes documentation only.

## Architecture and relationships

```mermaid
erDiagram
    TENANT ||--o{ CUSTOMER : owns
    TENANT ||--o{ VEHICLE : owns
    CUSTOMER ||--o{ VEHICLE : owns
    TENANT ||--o{ EMPLOYEE_ACCOUNT : employs
    TENANT ||--o{ SERVICE_REQUEST : scopes
    CUSTOMER ||--o{ SERVICE_REQUEST : requests
    VEHICLE ||--o{ SERVICE_REQUEST : concerns
    SERVICE_REQUEST ||--o{ REQUEST_ITEM : describes
    SERVICE_REQUEST ||--o{ STATUS_HISTORY : records
    EMPLOYEE_ACCOUNT ||--o{ STATUS_HISTORY : performs
    TENANT ||--|| REQUEST_COUNTER : maintains
    SERVICE_REQUEST ||--o{ CREATE_REPLAY : referenced_by
    EMPLOYEE_ACCOUNT ||--o{ CREATE_REPLAY : submits
```

Propose ServiceRequest with Id, TenantId, RequestNumber, CustomerId, VehicleId, Type, Source, Priority, ReportedConcerns, AppointmentUtc, AppointmentTimeZone, CheckedInAtUtc, Odometer, OdometerUnit, Notes, Status, CancellationReason, CreatedById, UpdatedById, CreatedAtUtc, UpdatedAtUtc and SQL rowversion. RequestItem holds tenant/request IDs, position and description. StatusHistory holds tenant/request IDs, previous/new status, actor, UTC time and optional reason. RequestCounter holds tenant ID and next number. CreateReplay holds tenant ID, actor ID, idempotency key, canonical payload fingerprint, request ID and expiry. Its unique key is (TenantId, ActorId, IdempotencyKey). These names are proposals, not existing tables.

Use unique (TenantId, RequestNumber), unique (TenantId, Id), and indexed (TenantId, Status, CreatedAtUtc, Id), (TenantId, CustomerId) and (TenantId, VehicleId). Index appointment time for scheduled lists if query plans justify it. Use tenant-consistent restricted FKs to employees, customer, vehicle, items and history. Enforce the vehicle/customer pairing with a unique vehicle key on (TenantId, CustomerId, Id) and a matching request FK on (TenantId, CustomerId, VehicleId). Keep the existing restricted customer/vehicle relationship. Validate actual deployed SQL constraints in integration tests because the staged ownership migration includes SQL-managed constraints. Unmapped legacy records remain inaccessible.

No cascade from Customer or Vehicle to requests. Retained requests, including cancelled ones, prevent parent hard deletion. Extend existing deletion conflict translation only for the named request FKs, preserve unrelated failures and return 409. The database arbitrates a concurrent request creation and parent deletion. Decide retention and lawful erasure policy before production.

Domain owns transitions and atomic validation. Application owns DTOs, service orchestration, permission/tenant contracts and repository interfaces. Infrastructure owns EF mappings, SQL queries, transactions, rowversion and constraint translation. API owns binding, named policies, antiforgery and Problem Details. Angular owns forms, navigation and presentation. Keep EF and IQueryable inside Infrastructure. Tests cover domain and application rules without SQL, simulated browser behavior and separately guarded SQL integration.

## Request flow

```mermaid
sequenceDiagram
    participant U as Angular
    participant A as API
    participant S as Application service
    participant R as Infrastructure
    participant D as SQL Server
    U->>A: POST + antiforgery + idempotency key
    A->>A: Validate session and permission
    A->>S: Validated intake and cancellation token
    S->>R: Create within verified tenant write boundary
    R->>D: Recheck authorization, ownership, reserve number
    R->>D: Insert request, items, history and replay record
    D-->>R: Commit transaction
    R-->>S: Result
    S-->>A: DTO
    A-->>U: 201 + Location
```

Reuse the existing authenticated tenant and write boundary, including session/security-version recheck inside the transaction. Apply permissions on every route. Return 403 for missing general permission, 404 for missing or foreign resources, 400 for invalid inputs or antiforgery, 409 for invalid transitions or stale versions, and sanitized 500 for unexpected errors. Never use client tenant or actor IDs as authority. Scope count and list queries to the tenant and project only required fields. Avoid logging concerns, notes or customer contact details.

## API contract

All routes are under /api/v1/service-requests. Proposed JSON uses camel case, string enums and ISO 8601 UTC timestamps. Use authenticated cookies and existing CSRF protection on mutations. Return Problem Details with validation errors where applicable.

| Method and path | Permission | Result |
|---|---|---|
| POST / | write | 201 with Location and detail; 400, 404, 409 |
| GET / | read | 200 paginated results; 400 |
| GET /{id} | read | 200 detail including history; 404 |
| PUT /{id} | write | 200 detail; 400, 404, 409 |
| POST /{id}/schedule | schedule | 200 detail; 400, 404, 409 |
| POST /{id}/check-in | check-in | 200 detail; 400, 404, 409 |
| POST /{id}/cancel | cancel | 200 detail; 400, 404, 409 |

Permission names have the service-requests. prefix. Schedule also handles rescheduling. Generic PUT cannot change status, customer, vehicle, number, actor or tenant. No DELETE or conversion route. Proposed create body:

```json
{
  "customerId": "00000000-0000-0000-0000-000000000001",
  "vehicleId": "00000000-0000-0000-0000-000000000002",
  "type": "Diagnostic",
  "source": "WalkIn",
  "priority": "Normal",
  "reportedConcerns": "Customer reports a warning light",
  "items": ["Inspect warning light"],
  "notes": null,
  "odometer": null,
  "odometerUnit": null
}
```

Create starts New. Schedule accepts appointmentUtc, appointmentTimeZone and version. Check-in accepts version. Cancel accepts reason and version. PUT accepts editable intake fields and version. Detail returns id, requestNumber, customer and vehicle summaries, type, source, priority, concerns, items, appointment and check-in information, odometer, notes, status, cancellation reason, actor IDs, timestamps, opaque version and history. Avoid returning password or session information.

Use Idempotency-Key on create, scoped to tenant and actor. Persist a request fingerprint and result reference atomically with creation; same key and payload replays the original result, different payload returns 409. Enforce unique scope in SQL and handle races by rereading the committed record. Define expiry and retention before implementation. Never deduplicate solely by vehicle or concern.

List supports pageNumber (default 1), pageSize (default 10, 1–100), search across number and approved customer/vehicle display fields, status, type, source, priority, customerId, vehicleId and appointment date range. Whitelist sortBy requestNumber, createdAtUtc, appointmentUtc, priority or status and asc/desc; default createdAtUtc descending with Id tie-break. Use AsNoTracking, SQL filters, CountAsync, bounded offsets, Skip/Take and projection. Empty pages return 200 with empty items and accurate totalCount, totalPages, hasPreviousPage and hasNextPage. A filtered foreign ID returns no matches.

## State and concurrency

New can be scheduled, checked in or cancelled. Scheduled can be rescheduled, checked in or cancelled. CheckedIn can be cancelled with a reason if approved; only notes and odometer corrections are proposed for editing. Cancelled is terminal. Converted is future AC-006 work and is never assigned here. Validate first, then mutate. Update the rowversion on each successful operation and append status history in the same transaction. Reject stale versions with 409 and require the client to reload. Preserve the client's edits on conflict. The server sets check-in time in UTC.

Allocate a tenant counter atomically in the create transaction with a locked counter row or an equivalent SQL atomic increment. Initialize safely under a unique tenant key, retry only recognized allocation races with a bounded policy, and enforce the unique request number index. Avoid MAX(number)+1. Number format and gap policy require approval. Use a transaction for number, request, items, history and idempotency record. Concurrent updates use the original rowversion in the write predicate; a failed match becomes a concurrency conflict. Do not retry a stale user edit silently.

## Migration and security

AC-005B proposes an additive migration with new tables, constraints and indexes. Verify ownership and existing staged schema before applying in a separately approved environment. Do not backfill unknown ownership. Review generated SQL and rehearse upgrade and downgrade only on isolated synthetic databases. Downgrade would lose requests and history; require backup and an approved recovery plan before any production change. No migration is generated or applied by AC-005A.

Proposed grants are in the requirements. Each command rechecks authorization and tenant ownership at the write boundary. Foreign references cannot reveal another tenant's records. Enforce cookie and antiforgery controls already used by operational endpoints. Keep sensitive intake out of telemetry and assess retention, access and audit requirements before release.

## Angular and testing

AC-005C adds /service-requests with listing, filters, sorting, pagination, details and history, permission-aware commands and accessible dialogs. Reuse customer and vehicle pickers with customer ownership enforced; clear vehicle selection when customer changes. Handle stale requests, 409 conflicts, loading, empty and error states. Use relative URLs, cancellation of stale requests, keyboard focus management and responsive layouts.

AC-005B tests validation, transitions, tenant ownership, permissions, request numbering and idempotency under concurrent SQL transactions, stale updates and parent deletion conflicts. SQL tests verify persisted state and named constraints in a guarded isolated database. AC-005C tests component behavior. AC-005D adds deterministic simulated browser tests with intercepted requests and blocked external traffic, plus opt-in real SQL/API tests for persistence and authorization. Cover create, edit, schedule, check-in, cancel, pagination and cross-tenant denial. Normal CI remains database-independent.

## Interview notes

A domain transition method keeps invalid states out of the model. A composite foreign key protects ownership even if concurrent requests bypass an earlier application check. A rowversion detects a lost update, while a unique index and transaction protect number allocation and idempotent creation. A permission check answers whether the actor may perform an operation; tenant filtering answers which records are visible. Both are required.

## Roadmap

- AC-005B implements the approved domain, API, persistence and guarded integration tests.
- AC-005C implements the Angular workspace after contract approval.
- AC-005D expands automated regression and security coverage.
- AC-006 may introduce actual Repair Order conversion with separately approved rules.

Business decisions remain open as listed in the requirements. Do not treat these proposals as signed-off requirements.

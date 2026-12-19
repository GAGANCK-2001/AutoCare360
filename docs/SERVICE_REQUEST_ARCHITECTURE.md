# AC-005A — Service Request architecture

Status: proposed project decisions pending owner review. See the [requirements and decision register](SERVICE_REQUEST_REQUIREMENTS.md). This story changes documentation only.

## Relationships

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

Propose ServiceRequest with Id, TenantId, RequestNumber, CustomerId, VehicleId, Type, Source, Priority, ReportedConcerns, AppointmentUtc, AppointmentTimeZone, CheckedInAtUtc, Odometer, OdometerUnit, Notes, Status, CancellationReason, CreatedById, UpdatedById, CreatedAtUtc, UpdatedAtUtc and SQL rowversion. RequestItem holds tenant/request IDs, position and description. StatusHistory holds tenant/request IDs, previous/new status, actor, UTC time, optional reason and changed field names. Record intake edits too, with no sensitive field values in audit logs. RequestCounter holds tenant ID and next number. CreateReplay holds tenant ID, actor ID, idempotency key, canonical payload fingerprint, request ID and expiry. Its unique key is (TenantId, ActorId, IdempotencyKey). These names are proposals, not existing tables.

Use unique (TenantId, RequestNumber), unique (TenantId, Id), and indexed (TenantId, Status, CreatedAtUtc, Id), (TenantId, CustomerId) and (TenantId, VehicleId). Index appointment time only if query plans justify it. Use tenant-consistent restricted FKs to employees, customer, vehicle, items and history. Enforce the vehicle/customer pairing with a unique vehicle key on (TenantId, CustomerId, Id) and a matching request FK on (TenantId, CustomerId, VehicleId). Keep the existing restricted customer/vehicle relationship. Verify actual SQL constraints because staged ownership includes SQL-managed constraints. Unmapped legacy records remain inaccessible.

Retained requests, including cancelled ones, prevent parent hard deletion. Extend existing deletion conflict translation only for named request FKs, preserve unrelated failures and return 409. The database arbitrates concurrent request creation and parent deletion. No request hard-delete route. Retention and lawful erasure need owner approval before production.

Domain owns transitions and atomic validation. Application owns DTOs, orchestration, permission/tenant contracts and repository interfaces. Infrastructure owns EF mappings, SQL queries, transactions, rowversion and constraint translation. API owns binding, named policies, antiforgery and Problem Details. Angular owns forms, navigation and presentation. Keep EF and IQueryable inside Infrastructure.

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
    R->>D: Recheck authorization, ownership and replay
    R->>D: Reserve number and insert request, items, history and replay
    D-->>R: Commit transaction
    R-->>S: Result
    S-->>A: DTO
    A-->>U: 201 + Location
```

Reuse the authenticated tenant and write boundary, including session/security-version recheck inside the transaction. Apply permissions on every route. Return 401 for missing session, 403 for insufficient permission, 404 for missing or foreign resources, 400 for invalid inputs or antiforgery, 409 for invalid transitions or stale versions, and sanitized 500 for unexpected errors. Never use client tenant or actor IDs as authority. Scope count and list queries to the tenant and project only required fields. Avoid logging concerns, notes or customer contact details.

## API contract

All routes are under /api/v1/service-requests. Proposed JSON uses camel case, string enums and ISO 8601 UTC timestamps. Use authenticated cookies and existing CSRF protection on mutations. Return Problem Details with field errors for validation.

| Method and path | Permission | Result |
|---|---|---|
| POST / | write | 201 with Location and detail, including replay; 400, 404, 409 |
| GET / | read | 200 paginated results; 400 |
| GET /{id} | read | 200 detail including history; 404 |
| PUT /{id} | write | 200 detail; 400, 404, 409 |
| POST /{id}/schedule | schedule | 200 detail; 400, 404, 409 |
| POST /{id}/check-in | check-in | 200 detail; 400, 404, 409 |
| POST /{id}/cancel | cancel | 200 detail; 400, 404, 409 |

Permission names have the service-requests. prefix. Schedule also handles rescheduling. PUT cannot change status, customer, vehicle, number, actor, tenant or appointment. In CheckedIn, PUT accepts only notes and odometer corrections plus version. Reject disallowed fields or transitions. Cancelled is read-only. No DELETE or conversion route. Proposed create body:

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

Create starts New. Schedule accepts appointmentUtc, appointmentTimeZone and version. Check-in accepts version. Cancel accepts reason and version. PUT accepts editable intake fields and version. Detail returns id, requestNumber, customer and vehicle summaries, type, source, priority, concerns, items, appointment and check-in information, odometer, notes, status, cancellation reason, actor IDs, timestamps, opaque base64 version and history. List returns items, pageNumber, pageSize, totalCount, totalPages, hasPreviousPage and hasNextPage.

## Numbering, replay and time zones

Allocate a tenant counter atomically in the create transaction with a locked counter row or equivalent SQL atomic increment. Initialize safely under a unique tenant key, retry only recognized allocation races with a bounded policy, and enforce the unique request number index. Avoid MAX(number)+1. Format SR- followed by at least eight decimal digits, increasing without truncation. Never reset or reuse. Gaps are acceptable, including failed or abandoned allocations. Store the numeric sequence separately if needed for numeric ordering.

Require an opaque random Idempotency-Key on create, scoped to tenant and employee. Retain replay for 24 hours from successful creation. Persist a canonical validated payload fingerprint and result reference atomically with creation. Same key and normalized payload replays the original result; a different payload returns 409. Enforce unique scope in SQL and reread the committed record after a recognized race. After expiry the key can create a new request, so clients must not retry expired submissions without checking existing requests. Never deduplicate solely by vehicle or concern. Define a guarded cleanup process for expired replay records.

Use the workshop's configured IANA time zone for local appointment entry. Initially one workshop per tenant; require an explicit configured zone before scheduling. Store UTC instant and the zone used. Reject nonexistent local times; for ambiguous times require the user to choose an explicit offset. Validate the supplied UTC instant and zone against the workshop configuration on the server. Do not trust browser time zone or silently shift invalid times. Future multi-workshop support must scope the zone to the selected authorized workshop.

## State and concurrency

New can be scheduled, checked in or cancelled. Scheduled can be rescheduled, checked in or cancelled. CheckedIn can be cancelled with permission and reason; only notes and odometer corrections are allowed with write permission. Cancelled is terminal. Converted is future AC-006 work. No conversion state or fake order link is written in AC-005. If approved in AC-006, record the actual order link, actor and UTC time atomically with conversion and history.

Validate first, then mutate. Update rowversion on each successful operation and append history in the same transaction. Reject stale versions with 409 and require the client to reload. Preserve the client's edits on conflict. The server sets check-in time in UTC. Multiple open requests for the same vehicle are permitted; the idempotency key handles retries.

## Listing

List supports pageNumber (default 1), pageSize (default 10, 1–100), search across number and approved customer/vehicle display fields, status, type, source, priority, customerId, vehicleId and appointment date range. Whitelist sortBy requestNumber, createdAtUtc, appointmentUtc, priority or status and asc/desc; default createdAtUtc descending with Id tie-break. Use AsNoTracking, SQL filters, CountAsync, bounded offsets, Skip/Take and projection. Empty pages return 200 with empty items and accurate metadata. A filtered foreign ID returns no matches.

## Migration and security

AC-005B proposes an additive migration with new tables, constraints and indexes. Verify ownership and existing staged schema before applying in a separately approved environment. Do not backfill unknown ownership. Review generated SQL and rehearse upgrade and downgrade only on isolated synthetic databases. Downgrade would lose requests and history; require backup and an approved recovery plan before production. No migration is generated or applied by AC-005A.

Proposed grants are in the requirements. Each command rechecks authorization and tenant ownership at the write boundary. Foreign references cannot reveal another tenant's records. Enforce existing cookie and antiforgery controls. Keep sensitive intake out of telemetry and assess retention, access and audit requirements before release.

## Angular and testing

AC-005C adds /service-requests with listing, filters, sorting, pagination, details and history, permission-aware commands and accessible dialogs. Reuse appropriate customer and vehicle pickers; clear vehicle selection when customer changes. Handle stale requests, 409 conflicts, loading, empty and error states. Use relative URLs, cancel stale requests and support keyboard focus and responsive layouts.

AC-005B tests validation, transitions, tenant ownership, permissions, numbering and idempotency under concurrent SQL transactions, stale updates and parent deletion conflicts. SQL tests verify persisted state and named constraints in a guarded isolated database. AC-005C tests component behavior. AC-005D adds deterministic simulated browser regressions with intercepted requests and blocked external traffic, plus opt-in real SQL/API tests for persistence and authorization. Cover create, edit, schedule, check-in, cancel, pagination and cross-tenant denial. Normal CI remains database-independent.

## Interview notes

A domain transition method prevents invalid states. A composite foreign key protects ownership during concurrent requests. A rowversion detects a lost update. A unique index and transaction protect numbering and idempotent creation. Permission checks determine allowed operations and tenant filtering determines visible records. Both are required.

## Roadmap and decisions

AC-005B implements the reviewed domain, API, persistence and guarded integration tests. AC-005C implements Angular after contract review. AC-005D expands automated regression and security coverage. AC-006 may introduce real Repair Order conversion with separately approved rules.

The decision register in the requirements identifies owner questions. These proposals do not represent client sign-off or production release approval.

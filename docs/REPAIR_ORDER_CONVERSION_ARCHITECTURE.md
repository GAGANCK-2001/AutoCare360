# AC-006A — Repair Order conversion architecture

**Status:** Proposed only. See the [requirements](REPAIR_ORDER_CONVERSION_REQUIREMENTS.md) and [authorization matrix](AUTHORIZATION_MATRIX.md).

## Existing boundaries

The modular monolith keeps domain transitions in ServiceRequest, orchestration in ServiceRequestService, and EF persistence in ServiceRequestRepository. Service requests use tenant-scoped queries, restricted customer and vehicle references, a SQL row version, and history. Operational writes recheck the session and permission inside the protected write boundary. Current statuses are New, Scheduled, CheckedIn and Cancelled. Request creation uses a transaction-owned tenant numbering lock and a tenant/actor idempotency record. No Repair Order entity, permission or endpoint exists yet.

## Proposed model

- RepairOrder owns a tenant ID, ID, source request ID and number, customer ID, vehicle ID, order number, Open status, intake snapshot, actor and UTC timestamps, and row version. Store requested items as ordered child rows. Keep source intake distinct from later order edits.
- Enforce unique (TenantId, SourceRequestId) and (TenantId, Number). Use composite restricted foreign keys to the source request, customer, vehicle and actor. The vehicle relationship must also match the customer. Revalidate ownership on conversion. Do not rely on global filters alone.
- Add Converted to the request state and a conversion history entry with actor, UTC time and order reference. Make the source immutable after conversion. Store the link on the order and project it for authorized readers rather than maintaining two independently writable links.
- Use a separate tenant order-number counter, protected by a transaction-owned SQL application lock or equivalent serialized allocation. Never derive the next number from existing orders. Enforce uniqueness in SQL; gaps are acceptable.
- Store a bounded idempotency record keyed by tenant, actor and key, with a canonical hash of source ID and submitted version, result reference and expiry. Propose 24 hours, matching request creation. Never store secrets in the record. After expiry the permanent source uniqueness rule still applies.

```mermaid
flowchart LR
  A[CheckedIn request] -->|authorized conversion| B[Open repair order]
  A -->|atomic transition| C[Converted request]
  B -->|restricted source reference| C
```

## Proposed HTTP contract

All routes below are proposals. Existing authentication, CSRF protection and Problem Details conventions apply. Tenant identity comes from the validated session, never the body.

| Method | Route | Permission | Result |
|---|---|---|---|
| POST | /api/v1/service-requests/{id}/convert | repair-orders.convert | 201 with order summary and Location |
| GET | /api/v1/repair-orders/{id} | repair-orders.read | 200 with order details |
| GET | /api/v1/repair-orders | repair-orders.read | 200 with paginated summaries |
| PUT | /api/v1/repair-orders/{id} | repair-orders.write | 200 with updated order and version |

Conversion requires an Idempotency-Key header and a body containing the current request version, for example `{"version":"<base64 row version>"}`. Return an order ID, number, source ID, customer and vehicle IDs, status, intake and version. Final DTO fields and updateable order fields need approval before implementation. List filters and update semantics need a separate contract review. No direct create or delete route is proposed.

Return 400 for malformed input or key, 401 for missing session, 403 for missing permission, 404 for missing or foreign resources, 409 for stale version, invalid state, key reuse with different payload or an existing conversion. Unexpected errors return sanitized 500. A matching replay returns the original 201 and Location after current authorization and tenant checks. Do not reveal another tenant's existence.

## Transaction and concurrency

1. Revalidate active session and permission in the write boundary. Look up a matching unexpired key after authorization. A matching replay returns the saved result before checking the old version; a different fingerprint conflicts.
2. Load the tenant-scoped source with concurrency protection. Require CheckedIn, matching row version and valid ownership. Coordinate concurrent conversion and cancellation through the same source row version or lock.
3. Allocate the number, insert the order and snapshot, advance the request to Converted, append history and store the replay result in one transaction. Commit together.
4. SQL uniqueness and row version are final safeguards. On a recognized source/key uniqueness race or concurrency exception, roll back and re-read with a fresh context under the same tenant and authorization checks. Return a matching replay or 409. Bound retries for transient deadlocks; never translate unrelated SQL errors to conflicts. A failure must not leave a partial order.

```mermaid
sequenceDiagram
  participant UI as Angular
  participant API as API
  participant DB as SQL Server
  UI->>API: Convert with version and key
  API->>DB: Check session and tenant within transaction
  API->>DB: Check replay and source version
  API->>DB: Allocate number and save order, history, replay
  DB-->>API: Commit
  API-->>UI: 201 and Location
```

## Authorization and UI

Proposed grants are in the [matrix](AUTHORIZATION_MATRIX.md). Conversion permission and read permission are separate. Enforce both on their respective routes and scope every query to the active tenant. Hide unavailable actions in Angular, but rely on server enforcement. A confirmation shows the source, customer and vehicle. Retain the key for retries of the same submission; changing the payload requires a new key. On 409 refresh the source and explain the conflict. Show the order link only with read permission. Use existing typed services, antiforgery, cancellation, accessible dialogs and dashboard navigation.

## Migration and release considerations

A future migration adds order, item and replay storage and required constraints; it extends request state handling. Review persisted enum values before adding Converted and preserve existing values. Existing requests must not be converted or assigned ownership automatically. Verify existing tenant ownership and referenced vehicle/customer consistency before adding constraints; stop and resolve exceptions explicitly. A downgrade may discard orders, history links and replay records and cannot safely restore converted requests without a reviewed reconciliation and backup plan. No migration is generated or applied here.

## Proposed delivery sequence

- AC-006B: approved domain, persistence, permissions and conversion API with transaction and SQL concurrency tests.
- AC-006C: Angular conversion and order workspace after API contract approval.
- AC-006D: dedicated regression, authorization and isolation validation.

Full repair execution, estimates, approvals, claims and billing remain future stories. Owner decisions include split orders, remote conversion, correction and retention policy, and the order lifecycle beyond Open.

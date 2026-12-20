# AC-012A — Vehicle Delivery architecture

**AC-012B implements the backend baseline.** See the [implementation guide](VEHICLE_DELIVERY_IMPLEMENTATION.md) for actual contracts and remaining gates. See [requirements](VEHICLE_DELIVERY_REQUIREMENTS.md) and the [workflow](VEHICLE_SERVICE_WORKFLOW.md).

## Boundaries and source contracts

Repair Orders remain Open in the current contract. Work Execution owns assignment, authorization, inspection and closure. Billing owns the issued invoice snapshot and payment allocations/reversals. Claims records insurer decisions, not payment. Delivery owns only the handover record; it must not mutate these sources or infer consent from payment. Service History is a later, separately authorized read model.

BillingRepository.Sources requires a Closed execution, an inspect-approve event before close, current approved revision and matching work authorization. Invoice stores OrderId, ExecutionId, AuthorizationId, EstimateId and RevisionId, an inspection sequence and financial snapshot. Invoice state is Draft or Issued; Outstanding is Total minus Allocated. Billing reads expose totals and versions to authorized staff. Work and billing permissions differ. Delivery needs a narrow server-side readiness projection, rather than granting broad billing/payment access to handover staff. The delivery endpoint now projects readiness and records handover metadata.

## Proposed relationships

~~~mermaid
erDiagram
  REPAIR_ORDER ||--o| WORK_EXECUTION : execution
  REPAIR_ORDER ||--o| INVOICE : billing
  WORK_EXECUTION ||--o{ WORK_EVENT : inspection_history
  INVOICE ||--o{ PAYMENT : allocations
  REPAIR_ORDER ||--o| VEHICLE_DELIVERY : handover
  WORK_EXECUTION ||--o{ VEHICLE_DELIVERY : readiness_source
  INVOICE ||--o{ VEHICLE_DELIVERY : financial_source
  VEHICLE_DELIVERY ||--o{ DELIVERY_EVENT : audit
~~~

The diagram describes proposed references, not new inverse navigation properties. Delivery has tenant, order, execution, invoice, exact revision, inspection sequence, source version references, planned pickup UTC, state and row version. On completion store the verified recipient category and bounded verification method/reference, verification time and actor, final odometer/unit, bounded condition and handover item lists, server completion time and actor. Avoid identity documents and raw secrets. Store an append-only event for each transition with actor, UTC time and reason where relevant. Use tenant-consistent composite foreign keys and a unique tenant/order constraint. Do not infer ownership or backfill historical records.

## Proposed lifecycle

~~~mermaid
stateDiagram-v2
  [*] --> Ready: prepare eligible order
  Ready --> Completed: recheck and hand over
  Ready --> Cancelled: manager reason
  Completed --> [*]
  Cancelled --> [*]
~~~

Ready and Cancelled do not assert physical delivery. One delivery record per order is proposed; replacement after cancellation and post-handover corrections need an approved compensating workflow. A cancelled record cannot be reused silently. No change to Repair Order status is proposed.

## HTTP surface and proposed extensions

The implemented routes are under /api/v1/vehicle-deliveries. Authentication and tenant come from the validated session. Use existing CSRF protection for state changes, version tokens for transitions and idempotency keys for writes. No client-supplied actor, tenant, time of completion, payment status or source totals.

| Method and route | Purpose |
|---|---|
| GET /eligible | Bounded, tenant-scoped candidate list with minimal readiness indicators |
| GET / | Paginated delivery list, filtered within tenant |
| GET /{id} | Delivery details, source references and authorized history |
| POST / | Prepare with order and expected source versions, optional planned pickup |
| POST /{id}/complete | Verify recipient and record final handover against current version |
| POST /{id}/cancel | Cancel Ready with current version and reason |

A planned pickup update is not implemented. Workshop-local display and scheduling changes remain future UI decisions. The source readiness projection must distinguish unavailable or unauthorized data from a zero balance. Missing and foreign IDs return the same 404. Return structured 400 for invalid input, 401 for no session, 403 for missing permission, 409 for stale or ineligible sources, and sanitized 500 for unexpected errors.

## Authorization and consistency

Workshop Manager has vehicle-delivery.read, prepare, complete and cancel permissions. Other roles have no implicit access. Check permission, tenant and resource scope again inside the protected write boundary. Minimize personal information in responses and logs.

At completion, lock or otherwise serialize against relevant billing, payment reversal, work and authorization changes, re-read readiness and require current versions before committing. Existing billing and work locks must be inspected for a shared lock order; a delivery-only lock cannot protect against a concurrent payment reversal. The implementation uses ordered tenant application locks shared with Billing, Work, Estimates and Claims; completed handover blocks later incompatible changes. Commit the transition, event and idempotency result atomically. Scope replay keys to tenant and actor, fingerprint the command, return the original result only after current authorization, and reject mismatched reuse. Reject duplicate completion and stale versions without partial writes.

## Release decisions

Approve recipient verification and representative evidence procedures, permitted outstanding-balance exceptions, pickup time handling, odometer corrections, retention and access policy before enabling real handover. No legal, tax or insurance compliance is implied. Angular should use a permission-aware list and detail, display readiness from the server, confirm completion and cancellation, preserve form input on conflicts and refresh without resubmitting blindly. No customer portal, payment processing or Service History endpoint is proposed.

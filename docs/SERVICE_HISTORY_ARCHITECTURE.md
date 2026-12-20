# AC-013A — Service History architecture

**AC-013A design baseline, implemented for reads in AC-013B.** See [requirements](SERVICE_HISTORY_REQUIREMENTS.md) and the [full workflow](VEHICLE_SERVICE_WORKFLOW.md). The read endpoint and grant are implemented in AC-013B without a new table or UI.

## Ownership and flow

Use a read-only application query and an Infrastructure projection over existing tenant-owned sources. Do not copy invoices, evidence, payment details or audit records into a new aggregate. Delivery completion is the candidate anchor, with the order's vehicle ID as the scope. The existing Repair Order status is Open, even when Work Execution is Closed. The history query must not manufacture a completed order status.

~~~mermaid
flowchart LR
  Staff[Authorized staff] --> API[Proposed history query]
  API --> Scope[Session permission and tenant]
  Scope --> Projection[Read-only projection]
  Projection --> Delivery[Completed delivery]
  Projection --> Order[Order and vehicle]
  Projection --> Work[Closed work and inspection]
  Projection --> Estimate[Exact approved revision]
  Projection --> Billing[Issued invoice and allocations]
  Projection --> Claims[Pending claim check]
  Projection --> Summary[Minimal visit summary]
~~~

~~~mermaid
erDiagram
  VEHICLE ||--o{ REPAIR_ORDER : vehicle_id
  REPAIR_ORDER ||--o| VEHICLE_DELIVERY : order_id
  VEHICLE_DELIVERY }o--|| WORK_EXECUTION : execution_id
  VEHICLE_DELIVERY }o--|| ESTIMATE_REVISION : revision_id
  VEHICLE_DELIVERY }o--|| INVOICE : invoice_id
  WORK_EXECUTION ||--o{ WORK_EVENT : inspection
  INVOICE ||--o{ PAYMENT : allocation
~~~

The diagram shows logical references, not new tables or navigation properties. Tenant equality is required at every join, including the vehicle/customer relationship and any authorization, revision, inspection and invoice references. Existing delivery stores order, execution, invoice, estimate, revision, authorization and inspection sequence. Existing sources remain authoritative. Customer identity is not part of the summary.

## Proposed HTTP contract

AC-013B implements `GET /api/v1/vehicles/{id}/service-history?pageNumber=1&pageSize=10` and `service-history.read`. Require the named grant and active session. Resolve tenant from the session; resolve the vehicle within that tenant before counting. Return 404 for missing and foreign vehicles alike. A bounded size of 1–100 follows existing paging conventions. Use a long offset with overflow protection, then SQL count, order, skip and take. Order by completion UTC descending and delivery ID descending for stable ties. Return items, pageNumber, pageSize, totalCount; pages beyond the end are empty. The initial route needs no free-text search: find the vehicle through the existing authorized vehicle search, or supply its ID. Do not search names, policy references or evidence.

Proposed item fields are deliveryId, completedAtUtc, orderId, executionId, estimateId, revisionId and invoiceId. A verified settled-at-handover indicator may be included only if the source projection establishes it. Avoid financial totals, recipient data, notes, raw audit events, claim identifiers, payment references and employee IDs. Links are identifiers for optional client navigation, not bearer capabilities. Check the corresponding existing module permission and its resource scope again on navigation; omit navigation when unavailable. No generic history detail endpoint is needed initially.

## Query and consistency

Project only required columns with no tracking. Join on tenant and IDs; verify the delivery's stored source references, work authorization, inspection sequence and approved acceptance event, issued invoice snapshot and balance, and absence of pending claims. Billing's snapshot binds the inspection and revision. Read immutable snapshot references rather than recalculating from mutable estimates. The delivery API already prevents incompatible source changes after completion, but history must still detect inconsistent legacy data. A claim decision does not establish payment. Inventory movements and work notes are outside the initial projection.

Use a consistent SQL read transaction or equivalent verified version checks across the page and count. Evaluate the same eligibility predicate for count and items. Do not take write locks for normal reads. Confirm SQL Server isolation configuration before choosing snapshot isolation; otherwise use a bounded serializable read and assess contention. If a source changes during the read, retry once or return a sanitized 409; if a required source is unavailable return 503, without partial financial or identity details. Do not cache across tenants or identities. Start with no shared cache and no persisted projection. Paging can shift between requests when new deliveries arrive; a future cursor can provide a stable traversal if needed.

## Boundaries and operations

The Application layer owns the query and DTO contract, Infrastructure owns tenant-scoped EF projections, and API owns permission enforcement and Problem Details. Do not expose IQueryable or EF types outside Infrastructure. No write, export, customer portal or general audit endpoint is proposed. Read access does not expand permissions to Billing, Claims, Work or Delivery. Any access logging must follow approved privacy rules and exclude raw search and evidence values. Source retention and restricted deletion remain authoritative. No migration is expected for this query design; measure query plans before proposing indexes or a materialized view.

## Delivery sequence and open decisions

AC-013B can implement the approved projection and permission with database-independent tests and guarded fresh-catalog SQL checks if needed. AC-013C can add a permission-aware Angular vehicle timeline using existing authentication and cancellation patterns. AC-013D can add synthetic browser and SQL regression coverage. Approve role grants, source visibility, ownership changes, privacy and retention policy before production. Export, customer/insurer access, legal erasure, compensating corrections and jurisdiction-specific obligations require separate review. No legal, tax or privacy compliance is asserted.
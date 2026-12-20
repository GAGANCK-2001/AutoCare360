# AC-011A — Billing and Payment architecture

**Proposed design only.** No routes, permissions, schema or runtime behavior are added. See [requirements](BILLING_AND_PAYMENT_REQUIREMENTS.md) and the [journey](VEHICLE_SERVICE_WORKFLOW.md).

## Existing boundaries

| Source | Existing contract | Billing implication |
|---|---|---|
| Repair Order | Open only; tenant, customer, vehicle and source request references | Do not invent a Delivered or Billed order status. |
| Estimate | One order estimate, sequential revisions, Approved decision and evidence; decimal price snapshots | Bind exact revision and policy; current approved totals are not payment. |
| Claims | Independent review, full insurer decision, exact submission revision | Insurer approval is neither customer consent nor settlement. Do not infer a payer allocation. |
| Work Execution | Ready, InProgress, Paused, AwaitingInspection, Completed, Closed, Cancelled; independent inspection and attributed events | Completed means inspection approved; Closed adds current authorization and released holds. Neither is invoice issuance. |
| Work records | Tasks reference authorization and estimate line index; records include kind, quantity, actor and original reference | Labor has no billing rate or explicit stable line association. Corrections need interpretation before billing. |
| Inventory | Reservation and immutable issue, return, release movements linked through work stock entries | Use net issued quantity per linked issue, not on-hand or reserved stock. Validate against approved part line and task. |

The existing [Estimate guide](ESTIMATE_IMPLEMENTATION.md), [Claims guide](CLAIMS_IMPLEMENTATION.md), [Work Execution guide](WORK_EXECUTION_IMPLEMENTATION.md) and [Inventory guide](INVENTORY_IMPLEMENTATION.md) describe the actual contracts. Inspection is an execution transition and event. No invoice eligibility projection, stable cross-revision line identity, billing approval snapshot or payment contract exists. Do not infer eligibility from the order's Open status alone.

## Proposed ownership and relationships

```mermaid
flowchart LR
  RO[Repair Order] --> EX[Work Execution]
  RO --> ES[Estimate]
  ES --> REV[Approved revision snapshot]
  EX --> AUTH[Exact revision authorization]
  EX --> INS[Inspection event]
  EX --> MOV[Task and net stock issues]
  RO --> INV[Invoice draft / issued snapshot]
  REV --> INV
  AUTH --> INV
  INS --> INV
  MOV --> INV
  INV --> AL[Payment allocation]
  PAY[Payment record] --> AL
  INV --> CR[Future credit note]
  PAY --> RF[Future refund / reversal]
```

Billing owns invoices, source-line snapshots, payment records, allocations and financial audit events. Use proposed tenant-owned entities with composite tenant foreign keys to source order, estimate/revision, execution and financial parents. Store identifiers and immutable source values rather than live joins for historical totals. Avoid copying unnecessary customer or policy data. Persist source version, scope/authorization, task and movement references, quantities, unit, rate, discount, tax rate, gross, net, tax, total, currency, minor units and calculation-policy version. A separate immutable issue snapshot includes approved billing identity fields once defined. Legal invoice identity and tax identifiers require owner review.

## Proposed lifecycle

```mermaid
stateDiagram-v2
  [*] --> Draft
  Draft --> Issued: validate and freeze
  Draft --> Cancelled: reason
  Issued --> PartPaid: allocate
  PartPaid --> Paid: allocate remainder
  Issued --> Paid: full allocation
  Paid --> PartPaid: authorized reversal
  PartPaid --> Issued: reverse allocation
```

Payment state is derived from posted allocations and reversals. Credit notes and refunds need separate approval rules and linked immutable records; do not silently change the issued total. Draft cancellation and the proposed payment states require owner approval. Delivery status is outside Billing.

## Contract proposal

These are proposed routes, not existing endpoints or grants. Use the existing API version, Problem Details, CSRF, validated tenant/actor session and protected write boundary.

| Proposed operation | Purpose |
|---|---|
| GET /api/v1/billing/eligible-orders | Tenant-scoped paginated eligibility and minimal source summary |
| POST /api/v1/repair-orders/{id}/invoices | Create a draft against exact revision and execution version with an idempotency key |
| GET /api/v1/invoices and GET /api/v1/invoices/{id} | Paginated read and immutable detail/history |
| PUT /api/v1/invoices/{id}/draft | Edit permitted draft selections with version; server recalculates |
| POST /api/v1/invoices/{id}/issue | Freeze validated draft, allocate number and append event |
| POST /api/v1/invoices/{id}/payments | Record and allocate one verified external payment atomically |
| GET /api/v1/invoices/{id}/payments | Read authorized allocations and payment state |
| Deferred credit and reversal commands | Require approved policies, evidence, separate grants and compensating entries |

Use bounded inputs, page sizes 1–100, row versions on changes and URL-safe idempotency keys on writes. Never accept tenant, actor, computed totals or financial state from the client. Distinguish 400 validation, 401 unauthenticated, 403 denied, 404 missing/foreign, 409 stale/duplicate and 503 unavailable pricing configuration. Sanitize unexpected 500 responses. Return only the authorized projection.

## Calculation and persistence

Reuse the Estimate decimal calculation order where applicable. Round gross per line to currency minor units away from zero, round discount on gross, subtract discount, calculate and round tax on net, then sum rounded lines. Snapshot actual inputs and policy version. Do not infer jurisdiction tax rates or currency. Before invoice issuance, confirm the approved snapshot and current policy treatment with the owner; never silently reprice an approved scope. Currency changes, tax exemptions, discount limits, rounding adjustments and invoice legal fields need explicit decisions.

Use a serialized tenant counter for invoice numbers, with a proposed INV- prefix and at least eight digits. Never use MAX plus one, reuse or reset numbers. Gaps are acceptable as a proposed default subject to jurisdiction review. Unique tenant/number and tenant/order constraints prevent duplicate issues; retain draft identity separately until issue. If multiple invoices per order are required, define split and credit rules first.

Within one SQL transaction recheck session, permission, tenant, source eligibility, revision and execution versions; acquire locks in a consistent order, allocate number, persist snapshot and event and store replay. Use unique constraints and row versions as final guards. Payment allocation locks the invoice balance and checks currency and outstanding amount. Bind replay to actor, operation, key and canonical payload fingerprint. Matching retries return the original authorized result; mismatches conflict. Define replay retention before production.

Existing work records and stock entries do not supply a complete billable-line projection. Propose a tenant-scoped read projection with exact execution/inspection/authorization IDs, revision line references, quantities and returns. Missing stable identity across revisions or unresolved corrections must block issue. Review whether a minimal immutable mapping and inspection-version snapshot are required before implementation. Do not broaden technician access to prices.

## Authorization and audit

Proposed permissions are billing.read, billing.draft, billing.issue, payments.read and payments.record. Grant none until owner review; propose Workshop Manager for draft/issue and Accountant for payment recording and financial reads, with explicit read grants for the staff who need them. Independent reversal/credit approval needs separate decisions and grants. Enforce named policies and resource scope inside writes. Existing Claims, Estimate and Work Execution permissions do not confer billing rights.

Record actor, server UTC, operation, source versions, reason and controlled references in append-only events. Limit payment evidence visibility; never store card numbers, bank credentials or raw documents. Restrict reads and exports. Preserve financial history and backups pending a reviewed retention and legal-erasure process. No external processor, payment collection, tax service or accounting ledger is proposed.

## Delivery boundary

AC-011B can implement approved persistence and APIs with guarded SQL tests after owner decisions on eligibility, mapping, grants, policy and correction behavior. AC-011C can provide the authenticated Angular workspace. AC-011D can add dedicated regression coverage. Vehicle Delivery and Service History remain separate future modules. No migrations or database access are required for this design.

# AC-007A — Estimate management architecture

**Status — recommended, pending owner approval.** No estimate entities, policies, routes or migrations exist as a result of AC-007A. Read the [requirements](ESTIMATE_MANAGEMENT_REQUIREMENTS.md) and [decision brief](ESTIMATE_DECISION_BRIEF.md) for recommendations and risks requiring owner sign-off.

## Existing system

The modular monolith uses Domain, Application, Infrastructure and API boundaries with an authenticated Angular workspace. RepairOrder contains an immutable intake snapshot, tenant/source/customer/vehicle references, number, Open status and row version. Conversion creates it from a CheckedIn request and marks the source Converted. RepairOrdersController exposes conversion plus authorized list and detail reads. There is no order update, closure or estimate operation. OperationalWriteBoundary rechecks session and permission inside a protected write transaction. See the [implementation](REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md) and [authorization matrix](AUTHORIZATION_MATRIX.md).

## Proposed relationships

```mermaid
erDiagram
    TENANT ||--o{ REPAIR_ORDER : owns
    REPAIR_ORDER ||--o| ESTIMATE : has
    ESTIMATE ||--|{ ESTIMATE_REVISION : versions
    ESTIMATE_REVISION ||--|{ ESTIMATE_LINE : contains
    ESTIMATE_REVISION ||--o{ ESTIMATE_DECISION : records
    ESTIMATE ||--o{ ESTIMATE_EVENT : audits
```

Propose Estimate with tenant, order ID, tenant number, current revision pointer, state, row version and server timestamps. One estimate per order initially. A revision holds sequence, currency, calculation policy version, line snapshots, totals, creation and submission metadata. Freeze submitted content. Decisions reference the exact revision and record actor, decision, UTC time, reason and a controlled evidence reference. Draft changes can be saved until submission; retain submitted revisions and decisions permanently subject to an approved retention policy. History records state transitions and changed field names without logging customer evidence or sensitive line text.

Use tenant-consistent restricted composite foreign keys for the order, revision, line, decision and actor. Enforce unique tenant/order, tenant/number, tenant/estimate/revision sequence and line position. Ensure the current revision belongs to the same estimate and tenant. Order deletion remains unsupported. Existing parent deletion restrictions remain authoritative. No inferred ownership or automatic estimates for existing orders.

## Reproducible money

Propose fixed-precision decimal SQL columns and .NET decimal, never binary floating point. Store currency code, quantity, unit rate, line type, discount and tax inputs, calculation policy version, rounded line amounts, tax components and totals. Snapshot applicable rates and rules on submission so later catalog or tax changes cannot alter an approved revision. Recalculate on the server using a deterministic order and explicit midpoint rounding. A proposed starting point is quantity/rate decimal(18,4) and monetary amounts decimal(19,4), with currency-specific display rounding. Validate multiplication and sum bounds before persistence. Recommended, pending owner approval: one configured currency, tax-exclusive prices, line discount before tax, per-line rounding away from zero to currency minor units. The owner must approve supported currencies, scale and jurisdiction rules. Do not aggregate mixed currencies or trust client totals.

## Proposed API contracts

Names and routes are proposals for review, not implemented endpoints. Authentication, CSRF for mutations and Problem Details follow existing conventions. Tenant and actor come from the session.

| Method | Route | Proposed permission | Result |
|---|---|---|---|
| POST | /api/v1/repair-orders/{id}/estimates | estimates.draft | 201, Location, estimate and revision |
| GET | /api/v1/estimates?pageNumber=1&pageSize=10 | estimates.read | 200 tenant-scoped page |
| GET | /api/v1/estimates/{id} | estimates.read | 200 detail and authorized history |
| PUT | /api/v1/estimates/{id}/draft | estimates.draft | 200 updated draft |
| POST | /api/v1/estimates/{id}/submit | estimates.submit | 200 frozen revision |
| POST | /api/v1/estimates/{id}/approve | estimates.decide | 200 decision |
| POST | /api/v1/estimates/{id}/decline | estimates.decide | 200 decision |
| POST | /api/v1/estimates/{id}/revise | estimates.draft | 201 new draft revision |
| POST | /api/v1/estimates/{id}/cancel | estimates.cancel | 200 cancelled |

Create and revise propose an opaque Idempotency-Key scoped to tenant and actor, a canonical payload fingerprint and a bounded replay window (propose 24 hours). Mutations of existing records require the current base64 row version. Decision bodies identify the revision, version and required reason or evidence reference. Draft bodies carry bounded line inputs and currency, never authoritative totals. Define exact DTOs, expiry processing, cancellation authority, list filters and status codes with owner approval before implementation. No hard delete or public customer approval route is proposed. Return 400 for validation, 401 for missing session, 403 for denied permission, identical 404 for missing/foreign IDs, 409 for stale versions, state or mismatched keys, and sanitized 500 for unexpected failures.

## Write boundary and concurrency

```mermaid
sequenceDiagram
    participant U as Angular
    participant A as API
    participant D as SQL Server
    U->>A: Mutation, version and CSRF
    A->>D: Recheck session, tenant and permission
    A->>D: Check replay, order and revision version
    A->>D: Save revision, decision, history and replay
    D-->>A: Commit
    A-->>U: Result and new version
```

Use a separate tenant counter for human-readable EST- numbers with at least eight digits. Serialize allocation using the existing transaction-owned tenant lock pattern; never use MAX plus one. Do not reset or reuse numbers; gaps are acceptable. Use SQL uniqueness as the final guard. Protect source order eligibility and revision transitions in the same transaction as session authorization, history and idempotency records. Replay a matching unexpired result only after authorization; reject different payloads with the same key. Optimistic concurrency and unique constraints prevent simultaneous decisions or duplicate creates. Translate only recognized races; roll back on failure. Recheck policy for expiry and future order closure inside the protected boundary.

## Boundaries and UI

Domain owns money validation, revision transitions and invariants. Application owns DTOs, permission and tenant contracts and repository interfaces. Infrastructure owns EF mappings, scoped queries, decimal precision, locks and SQL exception translation. API owns policies, CSRF and Problem Details. Keep EF and IQueryable inside Infrastructure.

Angular would link from authorized Repair Order details to an estimate workspace. Show draft line editing, server-calculated amounts, frozen revisions and decision history. Display permissions from the session while relying on server checks. Use typed relative routes, CSRF bootstrap, identity-change cancellation, accessible dialogs and responsive tables. Preserve draft input on errors and reuse a key only for the same submission. Do not expose customer or insurer access without separately approved identity and data boundaries.

## Delivery and migration

- AC-007B — after owner decisions, additive persistence, domain, authorization and API contracts with guarded SQL and unit validation.
- AC-007C — authenticated Angular workspace using the implemented contracts.
- AC-007D — dedicated regression, concurrency, authorization and browser coverage.

Review migration upgrade and downgrade before release. Existing orders remain without estimates until explicitly created. Never backfill prices, consent or ownership. Downgrade could destroy financial and decision history and requires backup and reconciliation. No migrations or database operations are performed by this design story.

### Illustrative calculation policy

For discussion only, assume USD, two minor digits, exclusive tax, per-line rounding away from zero and a discount before tax. A labor line of 1.5 hours at 80.00 gives 120.00. A 10.00 line discount leaves a taxable base of 110.00. At 8% the tax is 8.80 and the line total is 118.80. Persist the original quantity, rate, discount, tax rate, basis, rounding rule and policy version with the submitted revision. A different tax policy or currency requires owner approval and a new revision. This example is not a tax or pricing policy.

Treat fees as distinct typed lines and discounts as explicit inputs with a defined allocation rule. Validate discount bounds and taxable amounts, avoid negative totals, and persist line and tax breakdowns alongside the aggregate. Prove that recalculation from the frozen inputs matches the stored results. Specify supported scales and overflow bounds before accepting traffic.

### State and evidence boundaries

Recommended, pending owner approval: expire 14 days after submission in UTC. Evaluate expiry against the server clock on a protected decision write. If a background expiry process is later introduced, it must use the same version checks and append one event. Whether an approved revision can expire, be withdrawn or be superseded remains an owner decision. A decision should record the employee, verified customer consent reference, UTC time, revision identifier and evidence method. Store evidence in access-controlled storage with a retention policy, never in ordinary logs. A staff-recorded reference alone does not establish customer consent.

For concurrent revise and approve, lock or version-check the estimate aggregate and recheck the current revision inside the transaction. Only one conflicting transition may commit. A stale decision returns 409 and must be reviewed again. A replay returns the original authorized result without recording a second decision. A change to the order must never silently rewrite a frozen revision.

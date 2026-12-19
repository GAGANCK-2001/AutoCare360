# AC-009A — Inventory management architecture

**All designs, routes and grants are proposals pending owner approval.** This is documentation only. Read the [decision brief](INVENTORY_DECISION_BRIEF.md), [requirements](INVENTORY_MANAGEMENT_REQUIREMENTS.md) and [authorization matrix](AUTHORIZATION_MATRIX.md#ac-009a-proposed-inventory-permissions).

## Current boundaries

The modular monolith separates Domain, Application, Infrastructure and API, with an authenticated Angular workspace. [RepairOrder](../src/AutoCare360.Domain/Service/RepairOrder.cs) exposes Open status, intake snapshot and row version; no execution or closure API exists. [Estimate](../src/AutoCare360.Domain/Estimates/Estimate.cs) stores decimal pricing snapshots and revision decisions. A Part line has a description, quantity and price, with no catalog foreign key. [InsuranceClaim](../src/AutoCare360.Domain/Claims/InsuranceClaim.cs) binds submissions to estimate revisions. None of these establishes stock movements, purchase orders or inventory valuation. [Authorization](AUTHORIZATION_AND_TENANT_ISOLATION.md) derives tenant and actor from the validated session and rechecks permissions inside protected writes. No inventory permission is registered in [RoleCatalog](../src/AutoCare360.Domain/Users/Role.cs).

## Proposed model

```mermaid
erDiagram
    TENANT ||--o{ PART : owns
    TENANT ||--o{ STOCK_LOCATION : owns
    PART ||--o{ STOCK_BALANCE : tracked_in
    STOCK_LOCATION ||--o{ STOCK_BALANCE : holds
    STOCK_BALANCE ||--o{ STOCK_MOVEMENT : records
    REPAIR_ORDER ||--o{ STOCK_RESERVATION : holds
    STOCK_BALANCE ||--o{ STOCK_RESERVATION : reserves
    STOCK_RESERVATION o|--o{ STOCK_MOVEMENT : references
```

Propose Part with tenant, normalized SKU, description, base unit, active flag and version. StockLocation identifies tenant and workshop; the current initial workshop model can be extended without assuming global stock. StockBalance has one row per tenant/part/location with bounded decimal quantities and a row version. StockReservation links a balance and same-tenant order, quantity, state and version. StockMovement is append-only with type, quantity, balance, actor, server UTC time, reason and optional order/reservation and reversal reference. Keep an explicit movement-to-order link for issue and return. An idempotency record binds tenant, actor, operation, key, payload fingerprint and result.

Use tenant-consistent composite foreign keys and restricted deletes, unique tenant/normalized SKU and tenant/part/location keys, and unique replay keys. Validate all related IDs within the session tenant. Prevent deletion of referenced parts and locations; deactivate only when permitted. Do not silently backfill Estimate lines or infer physical stock from legacy descriptions. Define precision and quantity bounds with the owner before migration. Future supplier, PO, lot and serial models require separate approval.

## Transaction and integrity design

The application service orchestrates commands; the domain enforces movement and quantity rules. Infrastructure owns EF queries, SQL locking and provider exception translation. Keep EF types inside Infrastructure. In a protected write transaction recheck the session, permission, location and order, then lock or version-check the balance and reservation. Recompute availability from persisted state. Commit balance, reservation, movement, audit and replay together. Use database uniqueness and a serialized balance update or optimistic retry to prevent overselling. Bound retries and return 409 when a stale version or insufficient stock persists. Never use a client-supplied actor, tenant or authoritative balance.

Propose adjustment requests and independent Workshop Manager approval before posting. Record both actors and recheck the balance version on approval. Overlapping roles cannot approve their own request.

Receipts add on-hand. Reservations increase reserved without reducing on-hand. Issue reduces both; release reduces reserved only. A return increases on-hand and is bounded by net issued quantity. Damage quarantines usable stock; write-off reduces the appropriate physical balance. Transfers, if approved, need paired atomic entries, consistent lock ordering and no cross-tenant movement. Treat corrections as compensating movements. Negative stock is rejected by default; any exception needs a separate approved policy. No financial journal or invoice is produced.

## Proposed HTTP surface

Routes and names are illustrative pending approval. Mutations require the existing antiforgery protection, server-side permission checks, version tokens for mutable balances and idempotency keys for retryable movements.

| Method | Proposed route | Permission and purpose |
|---|---|---|
| GET | /api/v1/inventory/parts | inventory.read, paginated catalog |
| POST | /api/v1/inventory/parts | inventory.catalog, create catalog entry |
| GET | /api/v1/inventory/locations | inventory.read, scoped locations |
| GET | /api/v1/inventory/balances | inventory.read, filtered balances |
| POST | /api/v1/inventory/receipts | inventory.receive, post receipt |
| POST | /api/v1/inventory/adjustments | inventory.adjust, request reasoned correction |
| POST | /api/v1/inventory/adjustments/{id}/approve | inventory.adjust-approve, independently approve and post |
| POST | /api/v1/repair-orders/{id}/stock-reservations | inventory.reserve, reserve available stock |
| POST | /api/v1/inventory/reservations/{id}/release | inventory.reserve, release hold |
| POST | /api/v1/inventory/reservations/{id}/issue | inventory.issue, issue to order |
| POST | /api/v1/inventory/issues/{id}/returns | inventory.return, return unused stock |
| GET | /api/v1/inventory/movements | inventory.history, scoped audit history |

Specify pagination bounds, stable sorting, request DTOs and version encoding in the approved implementation contract. Use 201 and Location for created movements, 200 for reads, structured 400 for invalid input, 401/403 for session or permission failures, identical 404 for missing or foreign resources and 409 for conflicting state, stale versions or mismatched replay keys. Sanitize unexpected 500 responses. Do not expose costs or sensitive references through broad read models. No procurement or transfer API is assumed approved.

## Integration with commercial records

An approved Estimate remains immutable and does not reserve or consume stock. A future optional catalog reference on a new revision would identify the tenant part while preserving description, quantity and priced inputs. A change to scope or price requires the existing revision and reapproval flow. Do not mutate historical revisions or Claims snapshots. Order-linked reservations require an eligible order; issue needs an approved work-execution transition that the current Open-only order does not provide. Clarify this gate before implementing issue. Customer, insurer and Claims views receive no inventory data by default.

## Authorization and audit

The [proposed matrix](AUTHORIZATION_MATRIX.md#ac-009a-proposed-inventory-permissions) grants only operational inventory roles. Workshop Managers may read, reserve and independently approve adjustments in the proposal. Inventory Managers request corrections without approving their own work. Technicians require assignment and minimal part-request contracts before any access. Enforce location scope in addition to tenant scope once location assignments exist. Record actor, UTC, reason, source, quantity and correlation without logging sensitive input. Restrict history reads and retain records pending a reviewed retention and disposal policy. Do not assume accounting or legal compliance.

## Angular and validation

Add a permission-aware workspace only after the API is approved. Display server-calculated balances, units and movement history. Use typed relative HTTP calls, CSRF, stable retry keys, version checks and identity-change cancellation. Preserve form input on failures and refresh stale balances on conflict. Never calculate authoritative availability in the browser. Test quantity boundaries, duplicate receipts, concurrent reservations, rollback, tenant isolation and reference restrictions. Use synthetic browser fixtures and separately guarded fresh SQL integration databases. No database writes or migrations occur in AC-009A.

## Decision boundary

The [decision brief](INVENTORY_DECISION_BRIEF.md) recommends quantity-only balances without cost capture, supplier master or purchase orders. Defer valuation, taxes, transfers and external disclosures. All proposed grants and routes remain pending owner approval.

## Open risks

Agree units and precision, stock count reconciliation, location custody, expiry, work authorization, supplier approval, financial valuation and data retention before expanding scope. Validate SQL isolation and lock contention under load. External supplier, insurer and customer integrations remain separate designs. See the requirements for the proposed delivery sequence.

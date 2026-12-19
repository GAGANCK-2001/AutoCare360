# AC-009A — Inventory management requirements

**Design proposal only, pending owner approval.** Every new rule and permission below is a recommendation for review. No inventory APIs, stock records, permissions or UI are enabled by this document. See the [decision brief](INVENTORY_DECISION_BRIEF.md) for recommended defaults, impacts and risks, and the [architecture](INVENTORY_MANAGEMENT_ARCHITECTURE.md) and [proposed grants](AUTHORIZATION_MATRIX.md#ac-009a-proposed-inventory-permissions).

## Existing boundary

The [Repair Order](REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md) supports conversion and reads, and currently has only Open status. It carries intake and customer/vehicle references. [Estimates](ESTIMATE_IMPLEMENTATION.md) contain server-priced labor, part and fee lines in revisions. A Part line is a commercial snapshot, not a stock item or reservation. Approval does not issue stock or authorize work. [Claims](CLAIMS_IMPLEMENTATION.md) reference an approved estimate revision and record insurer decisions; they do not manage stock or payments. The [tenant security design](AUTHORIZATION_AND_TENANT_ISOLATION.md) requires active sessions, named permissions and tenant-scoped reads and writes. Inventory Manager and Technician are catalogued roles without inventory grants. No stock, supplier, purchasing, warehouse or accounting implementation exists in the current domain.

## Recommended first-release scope

| Area | Proposal and rationale | Owner decision or limit |
|---|---|---|
| Catalog | Tenant-owned part records with internal SKU, description, base unit and optional manufacturer/part number. Search by SKU or description. Keep supplier part numbers separate. | Confirm SKU normalization, manufacturer identity and unit taxonomy. |
| Locations | Track balances by tenant, workshop and stock location. Start with one workshop and named bins or a default bin; keep location identity explicit. | Confirm whether multiple workshops or bins are needed at launch and who can transfer. |
| Receiving | Record a receipt against a part/location with quantity, reference and reason. Only posted receipts increase stock. | Purchase orders and supplier integrations are deferred; decide how to verify deliveries. |
| Reservations | Reserve available quantities against an Open same-tenant Repair Order. Display held quantity and release unused holds explicitly. Approval alone never reserves stock. | Confirm who requests and authorizes holds and whether expiry is needed. |
| Issue and return | Issue against an existing reservation to the order, reducing on-hand and reserved together. Return unused issued stock with a reference to the issue. | Order execution is not implemented. Define the operational trigger and authorization before enabling issue. |
| Adjustments | Record signed corrections with reason and actor; use compensating entries, never rewrite posted history. Require independent Workshop Manager approval before posting adjustments or write-offs. | Define approval thresholds, stock counts, write-offs and damaged-stock disposition. |
| Transfers | No implicit cross-workshop movement. Propose an atomic source/destination transfer in one tenant, with paired ledger entries. | Defer multi-workshop transfers until custody, in-transit and receiving rules are approved. |
| Procurement | Track an optional bounded internal delivery reference on receipts. Show low-stock suggestions from an explicitly configured location threshold. | Supplier master, purchase orders, approvals, incoming commitments and integrations are separate stories. |
| Valuation | Quantities and movement history first. Do not infer accounting value from estimate rates or receipt prices. | Choose valuation, currency, tax, financial posting and reporting rules with accounting owners. |
| Access | Restrict stock operations to named tenant grants. No automatic customer, insurer or claims access. | Technician assignment and limited part-request workflow need a separate policy. |

## Quantity definitions

- **On hand** is posted physical stock at a location, including damaged stock still held there.
- **Damaged** is the portion on hand quarantined from use. Write-off removes it through an audited movement.
- **Reserved** is usable stock held for an order. **Allocated** is proposed as the order-linked portion of reserved stock, not a second subtraction. Initially every reservation is order-linked.
- **Available** = on hand minus damaged minus reserved. Reject operations that make any balance negative or reserved plus damaged exceed on hand.
- **On order** represents outstanding supplier commitments only after a future purchasing model exists. Do not include it in available stock or display a fabricated value.

The decision brief recommends quantity-only tracking, one default location initially, independent adjustment approval and no purchase-order workflow. Issue remains gated on an approved work-execution trigger. Confirm these definitions before implementation, especially whether allocation differs from reservation. Base units use bounded decimal quantities; a unit change after posting requires a separate conversion design. Reject duplicate normalized SKUs per tenant; manufacturer numbers alone are not unique. Alternates require explicit compatibility approval. Lot and serial tracking, expiry and recall handling are deferred until identification and traceability requirements are defined.

## Proposed workflow and acceptance criteria

1. A permitted operator creates a catalog part and receives stock into an authorized location. A duplicate normalized SKU conflicts. A receipt retry with the same key and payload returns the original movement.
2. A permitted operator reserves available stock for a same-tenant Open order. Insufficient stock conflicts; concurrent reservations cannot oversell. An Estimate revision may eventually reference a part ID and quantity, but its frozen commercial snapshot stays unchanged.
3. Issue, release and return are separate explicit movements. A return cannot exceed net issued quantity. Damage and write-off require reasons. Reversals preserve the original record and reference it.
4. A permitted reader sees location balances and history. Foreign and missing IDs yield the same 404 after authorization. Missing sessions return 401, denied actions 403, malformed input 400, stale versions and business conflicts 409, unexpected errors sanitized 500.
5. Stock changes, movement history, reservation state and idempotency result commit together. Failed operations leave no partial changes. Replays are authorized again and mismatched keys conflict.

## Open decisions and release gates

All recommendations remain pending owner approval. Owner review is required for location scope, SKU normalization, units and conversion, alternates, lot/serial needs, stock-count and negative-stock exceptions, reservation expiry, issue trigger, returns and transfer custody. Supplier onboarding, purchase approval limits, currency, taxes, costing method, financial valuation, retention and reporting are unresolved. Decide whether part details may be disclosed to customers or insurers and under what consent; Claims must not inherit inventory access. Define assignment and field-level restrictions before granting technicians access. Legal retention, privacy, disposal and audit access need independent review. These proposals establish no legal, tax or accounting compliance.

## Incremental delivery

- AC-009B proposal: catalog, locations, guarded stock movements and reservation persistence with tenant constraints, permissions and concurrency tests. Approve exact issue and return contracts first.
- AC-009C proposal: permission-aware Angular workspace using server balances and typed APIs.
- AC-009D proposal: dedicated unit, simulated browser and opt-in isolated SQL regression tests. Normal CI stays database independent.
- Separate future stories: procurement, multi-location transfers, serialized/lot stock, valuation and external integrations after owner decisions.

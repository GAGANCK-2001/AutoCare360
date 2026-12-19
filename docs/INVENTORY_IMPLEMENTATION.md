# AC-009B — Inventory API and persistence

The first-release project baseline is implemented as a quantity-only foundation. See the [requirements](INVENTORY_MANAGEMENT_REQUIREMENTS.md), [architecture](INVENTORY_MANAGEMENT_ARCHITECTURE.md) and [decision brief](INVENTORY_DECISION_BRIEF.md). The authenticated workspace is described below. Purchasing, transfers, issue, return, valuation and accounting posting remain deferred.

## Access and scope

Inventory Manager grants cover catalog, receipt, reservation and correction requests. Workshop Managers read stock and history, reserve and independently approve corrections. Neither role can approve its own request. Other roles receive no implicit access. The current employee model has tenant roles without workshop assignments, so inventory requires exactly one workshop for the tenant and uses its single default location. Ambiguous or missing workshop scope fails closed. Multi-workshop access and location assignments require a separate design.

All writes require the authenticated session, named permission, CSRF header and a URL-safe 16–128 character Idempotency-Key. Replay is scoped to tenant and actor; identical payloads return the stored result and mismatches conflict. Keys and results are retained until a retention policy is approved. Actor and tenant are server-derived. Read and write routes are under /api/v1/inventory.

## API

| Method | Route | Permission / body |
|---|---|---|
| GET | /parts | inventory.read; pageNumber, pageSize, search |
| GET | /location | inventory.read; default location |
| GET | /orders | inventory.reserve; paginated minimal Open order lookup |
| GET | /reservations | inventory.reserve; paginated location reservations |
| GET | /balances | inventory.read; pageNumber, pageSize |
| GET | /movements | inventory.history; pageNumber, pageSize |
| GET | /adjustments | inventory.history; pageNumber, pageSize |
| POST | /parts | inventory.catalog; sku, description, unit |
| POST | /receipts | inventory.receive; partId, locationId, quantity, reference |
| POST | /balances/{id}/reservations | inventory.reserve; orderId, locationId, quantity, version |
| POST | /reservations/{id}/release | inventory.reserve; locationId, version |
| POST | /balances/{id}/adjustments | inventory.adjust; locationId, quantity, damaged, reason, version |
| POST | /adjustments/{id}/approve | inventory.adjust-approve; locationId, version of adjustment |

Writes return 200 with the affected objects. Version values are base64 SQL row versions. Page size is 1–100. Validation returns 400, authentication/permission failures 401/403, missing or foreign resources 404, conflicts 409 and unexpected failures sanitized 500. A request does not post a correction until a different manager approves it against the unchanged balance version. A damaged adjustment changes both physical and damaged quantity; ordinary adjustments change physical quantity only. Reservations reduce availability; release restores it. Estimate approval never reserves stock.

## Persistence and safety

The additive migration adds stock tables, composite tenant foreign keys, unique SKU/location/balance keys, balance checks and a workshop alternate key. Existing data is not backfilled. Transactions serialize tenant stock writes and commit replay, balance and history together. Quantities use decimal(19,4) and are bounded for storage; final unit taxonomy and operational precision require owner review. Never infer prices, costs or tax from Estimate lines. Downgrade drops all inventory data and the added workshop key. It is not lossless. Back up and rehearse a separately approved restore or forward repair before any production migration.

## Validation

From the repository root run the Release build and tests, then the offline model check.

```powershell
dotnet build src/AutoCare360.sln -c Release
dotnet test src/AutoCare360.sln -c Release --no-build
dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
```

The opt-in SQL harness creates a new GUID-named local SQL Express catalog, verifies the instance and live API SQL session, applies migrations only there, and retains it. It checks replay, permissions, concurrent reservations, release, approval and persisted history. It never resets existing catalogs.

```powershell
dotnet run --project tests/Integration/Inventory/Inventory.Validation.csproj -c Release -- --create-fresh
```

## Interview notes

The application contract avoids EF types. The repository scopes queries by tenant and location, and a protected transaction rechecks the session and permission. A row version detects stale edits; a SQL application lock serializes competing stock commands. Composite foreign keys prevent cross-tenant references. The ledger preserves posted movements while compensating entries correct mistakes.

## Remaining decisions

Issue and return await an authorized work-execution trigger. Location custody, emergency approval coverage, thresholds, SKU/unit policy, retention, disclosure, legal/privacy review, tax and valuation remain open. No legal, tax or accounting compliance is asserted. Production employee access remains gated by the existing release process.

## AC-009C Angular workspace

Open Inventory with `inventory.read`. Inventory Managers can register parts, record receipts and request corrections. Both inventory and workshop managers can reserve and release stock. A Workshop Manager with `inventory.adjust-approve` can approve a different employee's request. The server rechecks permissions and versions. Catalog editing is unavailable because the API only supports registration.

The workspace uses the default location and displays server-provided quantities. The minimal order and reservation lookups require `inventory.reserve` and expose only same-tenant Open orders or location reservations. No general Repair Order permissions are granted. Receipt references are limited to 100 characters. Corrections require a reason and balance version. Failed submissions retain input and identical retries retain their idempotency key. Refresh after a conflict to obtain a current version.

The screenshots use synthetic intercepted responses.

![Inventory parts](screenshots/ac-009c/parts.png)
![Inventory adjustments](screenshots/ac-009c/adjustments.png)

Run `npm run test:ci`, `npm run test:e2e` and `npm run build` from `src/AutoCare360.Web`. Browser tests are simulated and do not establish SQL persistence. The existing guarded SQL harness remains opt-in. Dedicated Inventory regression coverage is documented below.

The typed service bootstraps CSRF before mutations. RxJS switchMap cancels obsolete reads and identity changes clear the workspace. Row versions protect against stale writes; idempotency keys protect uncertain retries. Authorization remains authoritative on the server.

## AC-009D regression testing

See the [Inventory regression guide](INVENTORY_REGRESSION.md) for coverage, targeted commands and SQL safety boundaries.

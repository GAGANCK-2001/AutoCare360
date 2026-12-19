# AC-006B — Repair Order conversion implementation

## Scope and contract

The backend converts a CheckedIn Service Request to one Open Repair Order. No standalone create, update, delete, execution or approval endpoints are enabled. The source becomes Converted and is immutable. The order retains tenant, source, customer and vehicle references and snapshots intake type, source, priority, concerns, ordered items, notes and odometer with unit.

| Method | Route | Permission | Response |
|---|---|---|---|
| POST | /api/v1/service-requests/{id}/convert | repair-orders.convert | 201 with Location and order |
| GET | /api/v1/repair-orders/{id} | repair-orders.read | 200 or 404 |
| GET | /api/v1/repair-orders?pageNumber=1&pageSize=10 | repair-orders.read | 200 paginated order details |

POST requires the authenticated antiforgery header, a 16–128 character URL-safe Idempotency-Key and JSON containing the source's base64 row version, for example `{"version":"<source version>"}`. A matching retry by the same tenant and actor returns the original 201 and Location for 24 hours. A different source or version with the same key conflicts. After expiry, a converted source still cannot create another order. Validation returns 400, missing or foreign resources 404, stale or ineligible requests 409, missing authentication 401 and missing permission 403. Unexpected failures use the existing sanitized 500 handler.

List defaults to page 1 and size 10, with size 1–100 and descending tenant order number. Pages beyond the result set are empty. DTOs include order and source identifiers and numbers, customer and vehicle IDs, status, intake, creator, creation time and order version. No order editing contract is implemented.

## Transaction and security

The existing OperationalWrite boundary rechecks the live session and permission inside a serializable transaction. The repository takes a transaction-owned tenant application lock, checks the scoped source and replay, validates ownership and source version, allocates a tenant counter, saves the order and source history, then saves the replay. The boundary commits only on success. A failed operation rolls back both saves and the counter. SQL unique indexes protect tenant number and source ID; the composite source foreign key also binds the customer and vehicle. Existing restricted source references continue to protect parent deletion. Only recognized conversion uniqueness or concurrency failures become conflicts.

Administrator, Workshop Manager and Service Advisor receive read and convert grants. Other roles remain denied. Tenant identity is taken from the validated session. Read queries are scoped explicitly and by EF filters.

## Migration and rollback

The additive AddRepairOrderConversion migration creates RepairOrders, RepairOrderItems, RepairOrderCounters and RepairOrderConversionReplays, and adds a composite unique source key. Existing status values remain unchanged. No existing request is automatically converted. The source relationship enforces matching tenant, customer and vehicle through the existing restricted request relationships.

The Down migration drops all four new tables and the added key. It loses order snapshots, number counters and replay records while leaving Converted requests and their history in place. It is not a lossless rollback. Back up and reconcile converted requests, links and numbering before any production downgrade. No migration is applied to a development or production database by this story.

## Validation and local SQL suite

Run the opt-in suite from the repository root after building the Release API.

```powershell
dotnet build src/AutoCare360.sln -c Release
dotnet run --project tests/Integration/RepairOrders/RepairOrders.Validation.csproj -c Release -- --create-fresh
```

It creates a uniquely named local SQLEXPRESS catalog, verifies the instance and catalog, checks the loopback API's live SQL session before writes, applies migrations only to that catalog and retains it. Synthetic accounts and records are generated per run. The suite covers replay, concurrent conversion, tenant isolation, snapshots, history, parent restrictions, rollback and a composite foreign key. It is deliberately outside normal database-independent CI.

## Interview notes

`OperationalWriteBoundary.ExecuteAsync` owns the transaction and rechecks authorization. `RepairOrderRepository.ConvertAsync` performs the allocation and persistence within that boundary. `ServiceRequest.MarkConverted` protects the state transition in the domain. The unique source index prevents duplicate orders even if application-level checks race. Row versions detect stale edits, while the replay key handles an uncertain HTTP outcome.

## Open decisions

Split orders, remote conversion, correction and retention policy, technician assignment and field access, lifecycle transitions beyond Open, and editable order fields remain unapproved. Future UI and dedicated regression work belong to later stories. No estimates, labor, parts or billing are included.

## AC-006D regression coverage

From `src/AutoCare360.Web`, run:

```powershell
npm run test:ci
npm run test:e2e -- repair-order-workflows.spec.ts
npm run test:e2e
```

The Repair Order service tests verify relative routes, pagination parameters, CSRF bootstrap, version body and idempotency header, error propagation and identity-change cancellation. Component tests cover detail links, stale responses, pagination, safe errors and conversion eligibility, retry and navigation. Playwright uses intercepted synthetic responses and blocks unexpected requests. Its Chromium-only runs do not establish SQL persistence.

The opt-in SQL suite is run from the repository root after the Release build:

```powershell
dotnet run --project tests/Integration/RepairOrders/RepairOrders.Validation.csproj -c Release -- --create-fresh
```

The harness creates and retains a new GUID-suffixed `AutoCare360_AC006B_Integration_` catalog on local SQLEXPRESS. It verifies the instance, catalog and live API SQL session before migrations and fixtures. It checks authorization, ineligible states, replay, concurrent conversion, rollback, duplicate source constraints, scoped reads, snapshots and history. Normal CI does not connect to SQL Server. Existing databases are never reset or cleaned.

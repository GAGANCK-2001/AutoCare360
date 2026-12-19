# AC-009D — Inventory regression coverage

The database-independent .NET suite checks explicit role grants, endpoint policies, SKU and quantity validation, atomic balance changes, independent approvals, movement immutability, scoped EF queries, tenant foreign keys, unique keys and row versions. EF metadata checks do not prove that SQL Server enforces constraints.

Angular HTTP tests verify relative routes, pagination, CSRF bootstrap, payloads, versions, replay keys and error propagation. Workspace tests exercise stale reads, failed submissions, retry keys, permissions and identity changes. Chromium tests use synthetic intercepted responses for receipt, reservation, release, adjustment and permission workflows. The shared fixture blocks unexpected API and off-origin requests.

From the repository root run:

```powershell
dotnet test src/AutoCare360.sln -c Release
dotnet test tests/AutoCare360.Domain.Tests --filter FullyQualifiedName~InventoryRegressionTests
dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
```

From `src/AutoCare360.Web` run:

```powershell
npm ci
npm run test:ci
npm run test:e2e
npm run test:e2e -- inventory-regression.spec.ts
npm run build
npm audit
npm audit --omit=dev
```

## SQL scope

The existing opt-in [guarded SQL harness](../tests/Integration/Inventory/Program.cs) creates and retains a fresh GUID-named database, verifies the SQL instance and live API SQL session, and checks real constraints, replay, concurrent reservations, approval and rollback. Run it only with explicit local SQL authorization using the command in the [implementation guide](INVENTORY_IMPLEMENTATION.md). Normal CI does not access SQL Server. Simulated browser results cannot establish database persistence or concurrency.

## Interview notes

A unit test exercises `StockBalance.Apply` without SQL and checks that a rejected change leaves quantities intact. An EF metadata test inspects composite tenant keys and restricted deletes. The guarded SQL harness exercises actual database constraints and competing requests. Playwright intercepts HTTP to verify the UI sends the expected version and idempotency key. CI runs these database-independent checks for every pull request.

Chromium is the only browser covered. Real location custody, issue/return, procurement, valuation and legal retention remain outside this story.

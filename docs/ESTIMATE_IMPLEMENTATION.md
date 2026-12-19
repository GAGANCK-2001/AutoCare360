# AC-007B — Estimate API implementation

## Scope

The backend implements the approved first-release defaults in the [decision brief](ESTIMATE_DECISION_BRIEF.md). Tenant-specific currency, tax rates, discount limits, consent verification procedures, approved-estimate cancellation and legal retention periods require owner configuration or further decisions. No customer, technician or insurer access is enabled. No work authorization, invoice, inventory or order lifecycle changes occur.

## Configuration

Estimate writes that calculate prices require an explicit operator-managed policy for the authenticated tenant. Supply configuration through a secure environment-specific provider, keyed by the tenant GUID in D format. The following names describe the required fields, not production values.

```text
EstimatePricing:Tenants:<tenant-guid>:Currency
EstimatePricing:Tenants:<tenant-guid>:MinorUnits
EstimatePricing:Tenants:<tenant-guid>:TaxRate
EstimatePricing:Tenants:<tenant-guid>:MaxDiscountRate
EstimatePricing:Tenants:<tenant-guid>:Version
```

Environment variables use double underscores between segments. Currency is a three-letter uppercase code, minor units 0–4, rates fractions between 0 and 1 with at most six decimal places, and version a nonblank identifier. Use invariant decimal notation. Missing or invalid policy returns a safe 503 for pricing operations. A policy change requires updating the draft before submission. No live tax lookup or legal compliance determination is provided. The opt-in test harness supplies synthetic values only.

## API

All routes require a valid employee session and the named permission. Mutations require the existing antiforgery header. Tenant and actor come from the session.

| Method | Route | Permission |
|---|---|---|
| POST | /api/v1/repair-orders/{id}/estimates | estimates.draft |
| GET | /api/v1/estimates?pageNumber=1&amp;pageSize=10 | estimates.read |
| GET | /api/v1/estimates/{id} | estimates.read |
| PUT | /api/v1/estimates/{id}/draft | estimates.draft |
| POST | /api/v1/estimates/{id}/revise | estimates.draft |
| POST | /api/v1/estimates/{id}/submit | estimates.submit |
| POST | /api/v1/estimates/{id}/approve or /decline | estimates.decide |
| POST | /api/v1/estimates/{id}/cancel | estimates.cancel |

Create takes a lines array with type (Labor, Part or Fee), description, quantity, unitRate and discountRate. Currency and tax are taken from the tenant policy. Create and revise require a URL-safe 16–128 character Idempotency-Key. Draft update and revise take version and draft containing lines. Submit takes version. Decisions take version and revisionId, plus evidence with reference, method (InPerson, Phone or Written) and verifiedAtUtc. Decline and cancel also require a reason. Evidence references identify independently verified records held in an approved controlled system. The API validates format and time; staff must follow the approved verification procedure. Never include documents or secrets in the reference.

Create returns 201 with Location. Revision returns 201; other mutations return 200. Reads return 200. Validation returns 400, authentication 401, permission 403, missing or foreign resource 404, stale state or key conflict 409, unavailable pricing policy 503 and unexpected failures sanitized 500. Lists accept page sizes 1–100. There is no hard-delete endpoint.

## Calculation and concurrency

The server uses decimal arithmetic. It rounds each gross line, line discount and tax to configured minor units with midpoint away from zero. Net is gross minus discount, tax is calculated on net, and totals are summed after rounding. Snapshots retain inputs, policy version, currency, rates, calculation rule and line results. History exposes revision and evidence method/time without exposing the controlled reference. Submitted revisions cannot be edited. A replacement revision requires full approval. Expiry is 14 days after submission in UTC and decisions at or after the deadline conflict. Reads derive Expired from the deadline; there is no background expiry event or scheduler.

The protected write boundary rechecks the session and permission. A transaction-owned tenant lock serializes allocation and replay, row versions protect state transitions, and unique indexes guard the order and number. A matching key replays for 24 hours; a different payload conflicts. The order, revision, events, counter and replay commit together.

## Migration and rollback

The additive migration creates Estimates, EstimateRevisions, EstimateEvents, EstimateCounters and EstimateReplays. No historical order is backfilled. The downgrade drops all five tables, destroying financial snapshots, decisions, audit history and replay data. It is not lossless. Back up and reconcile records with the owner before any production rollback. No development or retained database is migrated by the test procedure.

## Validation and interview notes

From the repository root

```powershell
dotnet build src/AutoCare360.sln -c Release
dotnet test src/AutoCare360.sln -c Release
dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
dotnet run --project tests/Integration/Estimates/Estimates.Validation.csproj -c Release -- --create-fresh
```

The opt-in SQL harness creates a GUID-named local SQLEXPRESS catalog, verifies the instance, exact catalog and live API session before migrations or fixture writes, and retains the catalog. Normal CI is database-independent.

The domain calculates immutable price snapshots. Application validates commands, Infrastructure persists tenant-scoped records in the protected transaction, and the API enforces named policies. A row version detects stale edits; an idempotency key identifies a retried creation. The two mechanisms protect different failure modes.

## AC-007C — Angular workspace

Open **Estimates** from the authenticated navigation, or open a repair order and select **View order estimates**. The workspace lists estimates, shows revision snapshots and history, and permits draft editing, submission, replacement revisions and recording verified decisions according to the session's named permissions. Submitted revisions are read-only. The API permits one estimate per repair order. There is no order-filtered estimate endpoint, so the order view scans paginated results sequentially until it finds the order. A future server-side filter would improve large-tenant performance.

The typed service uses relative API routes and the existing antiforgery bootstrap. Create and revision retries retain their idempotency key for an unchanged payload; version tokens protect updates. The UI displays server-calculated amounts and the policy snapshot. Pricing and tax come from the configured tenant policy described above. A 503 requires operator configuration. The evidence verification time is entered in local browser time and sent as UTC. The server records the actor and decision timestamp. Staff must independently verify consent using an approved process. The UI cannot verify evidence or settle legal retention and approved-estimate cancellation policies.

Synthetic browser workflow screenshots

![Draft estimate](/docs/screenshots/ac-007c/01-draft.png)
![Approved estimate](/docs/screenshots/ac-007c/02-approved.png)

Run the focused browser smoke test from `src/AutoCare360.Web` with `npm run test:e2e -- e2e/estimate-workspace.spec.ts`. It intercepts synthetic responses and does not contact SQL Server. Set `AC007C_SCREENSHOTS=1` to regenerate screenshots locally. Dedicated Estimate regression expansion remains a separate story.

Interview note — The service sends the API's row version with each state change. The idempotency key protects a retry of the same create or revision request, while the version prevents overwriting a newer state. Permission checks in the UI improve usability; the API and protected write transaction remain authoritative.

## AC-007D — Regression testing

The database-independent suite covers decimal rounding and limits, tenant policy validation, lifecycle and expiry boundaries, consent validation, permission and CSRF enforcement, and Angular HTTP and workspace behavior. Synthetic Chromium fixtures exercise draft editing, submission, revisions, decisions, retries, permission restrictions and tenant changes. Browser responses are simulated; SQL persistence and concurrency require the separate opt-in suite.

From the repository root:

```powershell
dotnet test src/AutoCare360.sln -c Release --filter "FullyQualifiedName~Estimate"
dotnet build src/AutoCare360.sln -c Release
# Opt-in only: creates and retains a new GUID-named local SQL Express catalog
dotnet run --project tests/Integration/Estimates/Estimates.Validation.csproj -c Release -- --create-fresh
Set-Location src/AutoCare360.Web
npm run test:ci
npm run test:e2e -- e2e/estimate-regression.spec.ts
npm run test:e2e -- e2e/estimate-workspace.spec.ts
```

The SQL harness checks the local SQLEXPRESS instance, verifies the new catalog is absent before creation, and checks the live API process's SQL session before migrations and fixtures. It retains the database. It verifies replay and concurrent decisions, foreign-key rejection, rollback, audit attribution and number allocation. Do not point it at a development or retained catalog. CI never runs SQL integration tests. The browser suite uses Chromium and synthetic responses; it does not prove real browser-to-SQL behavior or legal compliance.

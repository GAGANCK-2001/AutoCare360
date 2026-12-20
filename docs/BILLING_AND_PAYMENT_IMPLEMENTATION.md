# AC-011B — Billing and Payment backend

## AC-011D regression coverage

Run the database-independent checks from the repository root.

```powershell
dotnet test src/AutoCare360.sln -c Release
Push-Location src/AutoCare360.Web
npm run test:ci
npm run test:e2e -- e2e/billing-workflows.spec.ts
npm run build
Pop-Location
```

`BillingRegressionTests` covers approved rounding and policy snapshots, invalid mappings, immutability, allocation bounds and numbering. Angular tests cover permissions, errors, retry keys and duplicate submission protection. Chromium tests use intercepted synthetic responses for draft, issue, payment, reversal, permissions, mobile and pending submissions. They do not establish SQL behavior.

For real SQL races, build the Release API and run the guarded `Billing.Validation` command below. It creates and retains a new GUID catalog, checks SQL Express and the live API session, and validates concurrent issue/replay, multiple allocations, overpayment rejection, independent reversal, audit counts and source links. It never reuses a retained catalog. The suite currently exercises a parts-only order; labor-to-task mapping, fees, and broad multi-order numbering require further dedicated fixtures. Jurisdiction-specific invoice fields, tax, privacy and retention remain production review gates.

## AC-011C workspace

Open Billing from the authenticated dashboard or visit `/billing`. Billing readers can review invoices, exact source mappings and server-calculated amounts. Draft and issue permissions expose confirmation actions. Payment readers can view allocations; accountants can record partial payments and request full reversals. A different employee must reverse a payment. Payment references are controlled identifiers, never card or bank details. Failed forms retain their values and identical retries reuse the request key. Refreshing a stale form requires confirmation and discards its input. The server remains authoritative for permissions, versions and amounts.

The workspace uses relative API routes and the existing antiforgery bootstrap. It does not charge or refund funds, create credit notes or establish legal invoice compliance. Jurisdiction-specific invoice fields, tax rules, retention, privacy and operational reversal approval remain production review gates.

### Guarded SQL validation

Run from the repository root after building the Release API:

```powershell
dotnet build src/AutoCare360.sln -c Release
dotnet run --project tests/Integration/Billing/Billing.Validation.csproj -c Release -- --create-fresh
```

The harness generates a fresh `AutoCare360_AC011C_Integration_<guid>` catalog on local SQLEXPRESS, checks the instance and absence before creation, verifies the live API SQL process and guards every EF connection. It applies migrations only to that catalog, creates synthetic fixtures and retains the catalog. It verifies source mapping, concurrent replay, issue, stale versions, cross-tenant denial, payment reversal and SQL audit state. No existing catalog is reset or deleted. Browser tests use intercepted synthetic responses and require no SQL Server.

The first-release backend records externally received payments; it does not process payments, post accounting entries, refund funds or issue credit notes. The [design](BILLING_AND_PAYMENT_ARCHITECTURE.md) and [journey](VEHICLE_SERVICE_WORKFLOW.md) define the scope. Vehicle delivery and service history remain separate.

## Contracts

All routes are under /api/v1. Reads require the named permission. Writes require a validated session, antiforgery token, URL-safe 16–128 character Idempotency-Key and protected transaction. Except creation, send the current base64 version. Tenant and actor come from the session.

| Method | Route | Permission |
|---|---|---|
| GET | /billing/eligible-orders?pageNumber=1&pageSize=10 | billing.read |
| POST | /repair-orders/{id}/invoices | billing.draft |
| GET | /invoices and /invoices/{id} | billing.read |
| PUT | /invoices/{id}/draft | billing.draft |
| POST | /invoices/{id}/issue | billing.issue |
| POST | /invoices/{id}/payments | payments.record |
| GET | /invoices/{id}/payments | payments.read |
| POST | /invoices/{id}/payments/reverse | payments.reverse |

Create takes revisionId and executionVersion from the eligible-order result. Draft refresh takes version. Issue takes version. Payment takes version, amount, currency, reference, method (Cash, BankTransfer or Other) and receivedAtUtc. Reverse takes version, paymentId and reason. Only a different employee may reverse a payment. Payment references are controlled identifiers, never card or bank credentials. A payment applies to one invoice and may be partial. Excess is rejected. A reversal compensates the full recorded allocation without deleting it. No gateway or settlement verification is provided.

Proposed first-release grants are Workshop Manager for billing.read/draft/issue and Accountant for billing.read and payments.read/record/reverse. Other roles receive no implicit grant. A reversal requires a different accountant. Server policies and the protected write boundary recheck the current session and permission. Missing or foreign resources return 404, validation 400, conflicts 409 and unexpected failures sanitized 500.

## Source mapping and limits

The invoice requires a Closed execution with independent inspection after its current authorization, the current Approved Estimate revision and matching acceptance. One invoice per order is permitted. Each approved line needs one completed task. Labor is supported only when a single labor line and one matching labor record establish the quantity. Parts require linked task issues less their specific returns to equal the approved quantity. Fees, corrections, prior authorization scope and ambiguous quantities block issuance. Existing labor records do not link to tasks; matching quantity alone is an explicit narrow assumption requiring owner confirmation. A stable labor-to-task mapping is required for broader use. No inferred billing for unsupported scope.

The frozen snapshot retains revision, authorization, execution, inspection sequence, task/record/stock IDs, decimal line amounts and policy. Issue creates tenant-scoped foreign-key source links and assigns an INV- number from a serialized counter. The approved Estimate's rounded amounts are preserved without repricing. Issued snapshots are not edited. The implementation uses the approved policy snapshot; changes to jurisdiction policy, legal invoice fields, correction/credit rules, retention and independent review require production approval.

## Persistence and rollback

The additive AddBillingAndPayments migration creates billing tables only. Existing records are not backfilled. Downgrade drops invoices, source links, payments, reversals, counters, events and replay records. It destroys financial evidence and cannot safely restore numbering. Stop writers, preserve a reviewed backup and reconcile before any production rollback. Do not apply migrations to development or retained databases during validation.

Tenant-scoped transaction locks coordinate source and stock checks and number allocation. Row versions protect updates, unique keys guard order, number and payment reference, and replay binds the actor and command fingerprint. Matching retries return the saved result. Changed payloads conflict. The replay retention period remains a production decision.

## Validation

```powershell
dotnet build src/AutoCare360.sln -c Release
dotnet test src/AutoCare360.sln -c Release
dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release
```

Database-independent tests cover financial rules, grants, source relationships and bounds. Real SQL constraint, lock and rollback verification requires a separately guarded fresh integration catalog and live API session verification. No SQL writes or migration application were performed for this story. Jurisdiction-specific invoice, tax, retention, privacy and legal review remain production gates.

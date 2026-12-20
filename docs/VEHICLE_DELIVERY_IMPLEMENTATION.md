# AC-012B — Vehicle Delivery backend

The backend records a physical handover. It does not collect money, approve work, change the Repair Order state, or publish Service History. The Angular workspace remains future work.

## API

All routes require a validated employee session and the named permission. Only Workshop Managers receive these grants. Write routes require the existing antiforgery header and an Idempotency-Key of 16–128 URL-safe characters. Tenant and actor come from the session.

| Method | Route | Permission |
|---|---|---|
| GET | /api/v1/vehicle-deliveries/eligible?pageNumber=1&pageSize=10 | vehicle-delivery.read |
| GET | /api/v1/vehicle-deliveries?pageNumber=1&pageSize=10 | vehicle-delivery.read |
| GET | /api/v1/vehicle-deliveries/{id} | vehicle-delivery.read |
| POST | /api/v1/vehicle-deliveries | vehicle-delivery.prepare |
| POST | /api/v1/vehicle-deliveries/{id}/complete | vehicle-delivery.complete |
| POST | /api/v1/vehicle-deliveries/{id}/cancel | vehicle-delivery.cancel |

Prepare takes orderId, sourceVersion from the eligible page and optional plannedPickupUtc. Complete takes version and handover with category (Customer or Representative), method (InPerson, Phone or Written), reference, verifiedAtUtc, odometer, unit (Km or Mi), condition and items. Cancel takes version and reason. Responses include source identifiers, state, row version and history. No identity document is stored. References must be bounded controlled identifiers. Verification time must be UTC and not in the future. The recorded employee is the actor. Intake units must match and odometer cannot decrease.

Eligibility requires an Open order, Closed execution, independent inspection after authorization, the current approved and accepted estimate revision, the matching issued invoice with zero outstanding, and no pending claim. Claim approval does not settle a balance. No override exists. Recheck at completion and reject source-version changes. Completed and Cancelled are terminal; one delivery per order, including cancelled records. Cancelled preparation cannot be reused. A completed handover blocks subsequent estimate, claim and payment reversal changes until a compensating correction workflow is approved.

Writes run inside the existing serializable session and permission boundary. Lock order is estimates, work, stock, billing, claims, delivery, scoped to tenant. Billing already takes the first four locks; claim writes now take estimates before claims. A reversal winning first changes the invoice version and balance, so completion fails. Completion winning first prevents reversal. The same estimate lock coordinates revision changes. Replays bind tenant, actor and command fingerprint and are checked after authorization. SQL uniqueness and restricted composite foreign keys protect ownership and parent records. Stale or ineligible requests return 409, foreign or missing IDs 404, invalid input 400 and unexpected errors sanitized 500.

## Migration and rollback

AddVehicleDeliveries creates three tables for deliveries, events and replays. No legacy rows are changed or backfilled. Downgrade drops all three and loses handover and audit evidence. Stop writers, retain a reviewed backup and reconcile before any production rollback. Never apply migrations to development or retained catalogs during validation.

## Validation

Run dotnet test src/AutoCare360.sln -c Release and dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release.

After building the Release API, run dotnet run --project tests/Integration/VehicleDelivery/VehicleDelivery.Validation.csproj -c Release -- --create-fresh. The opt-in harness checks local SQLEXPRESS, creates a GUID-named catalog only if absent, verifies the API SQL session and guards every EF connection before migration and synthetic writes. It retains the catalog. It exercises payment/eligibility, replay, permission, validation and the completion/reversal race. Normal CI does not require SQL Server.

For interview discussion, the row version detects stale writes while transaction-owned application locks serialize changes spanning multiple aggregates. Both are needed because the delivery row alone cannot protect a payment balance. Source versions identify the readiness snapshot without disclosing payment details.

Recipient verification procedures, legal sufficiency, privacy, jurisdiction-specific invoice and tax rules, retention, and compensating corrections remain production review gates. This implementation does not establish compliance or enable production employee access.
## AC-012C — Angular workspace

The authenticated Vehicle delivery workspace lists deliveries and eligible orders, opens details and history, prepares a Ready record, and confirms completion or cancellation. Navigation requires `vehicle-delivery.read`; each write control requires its corresponding prepare, complete or cancel permission. The API remains authoritative for readiness, actor, tenant, versions and permissions.

The eligible response contains source identifiers and a source version, not a detailed readiness breakdown. The server rechecks readiness on completion. Pickup and verification inputs use local browser time and are sent as UTC. Handover references are controlled identifiers, not identity documents. A conflict preserves the form and requires a deliberate reload; retrying the same uncertain submission reuses its idempotency key. Completed and Cancelled records are read-only.

Run `npm run test:ci` and `npm run test:e2e -- e2e/delivery-workflows.spec.ts` from `src/AutoCare360.Web`. Browser tests use synthetic intercepted responses and Chromium; they do not test SQL persistence. Run `npm run build -- --configuration production --output-path dist/ci` for an independent production build. The guarded AC-012B SQL suite remains the source of SQL evidence; this workspace story performs no SQL writes or migrations.

Recipient verification procedures, legal sufficiency, privacy, jurisdiction-specific invoice and tax rules, retention and compensating corrections remain production review gates. No customer portal, payment override or Service History is provided.

The previous checked-in wwwroot bundles lacked the vehicle-deliveries route. Regenerated the tracked production bundles so the API serves the new workspace; their SHA-256 hashes match the independent production build, including the license file.

## AC-012D regression coverage

Run `dotnet test src/AutoCare360.sln -c Release`, then `npm run test:ci` and `npm run test:e2e -- e2e/delivery-regression.spec.ts` from `src/AutoCare360.Web` for focused browser checks. The .NET tests cover handover bounds, terminal transitions, permission metadata, tenant-consistent restricted relationships and the minimal readiness DTO. Angular tests cover cancellation of stale reads, permission gates, preserved input, retry keys and conflict handling. Chromium uses synthetic intercepted responses and does not prove SQL persistence.

The guarded SQL harness checks exact fresh catalog and live API SQL session before migration and synthetic writes. After building the Release API, run `dotnet run --project tests/Integration/VehicleDelivery/VehicleDelivery.Validation.csproj -c Release -- --create-fresh --source-race`; repeat with `--source-first` and `--complete-before-source` for ordered outcomes. Each run creates and retains a new isolated catalog. A revision winning first blocks completion; completion winning first blocks revision changes. The prior AC-012B evidence covers payment reversal races using `--complete-first` and `--reverse-first`. Normal CI is SQL-independent. These checks do not replace production review of recipient verification, legal and privacy sufficiency, invoice/tax rules, retention and compensating corrections.

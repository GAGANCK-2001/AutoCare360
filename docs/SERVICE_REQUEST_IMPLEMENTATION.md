# AC-005B — Service Request backend

## Scope and assumptions

The backend implements intake before Repair Order creation. These are project assumptions pending client review. No Repair Order, diagnosis, estimate, inventory, claims or billing functionality is introduced. Angular is unchanged.

Requests are tenant owned, numbered with a non-resetting tenant counter (SR- plus at least eight digits). Gaps are acceptable. Multiple open requests per vehicle are allowed. Requests are retained and cancelled, never hard-deleted. Checked-in edits are limited to notes and odometer. Cancellation requires a reason, including after check-in. Only Administrator, Workshop Manager and Service Advisor receive the five service-request permissions.

## API

All routes require a validated tenant session and the corresponding named permission. Mutations require antiforgery. Tenant and actor come from the session. Test-only authentication remains disabled by default.

| Method | Route | Permission suffix | Success |
|---|---|---|---|
| POST | /api/v1/service-requests | write | 201 + Location |
| GET | /api/v1/service-requests | read | 200 |
| GET | /api/v1/service-requests/{id} | read | 200 |
| PUT | /api/v1/service-requests/{id} | write | 200 |
| POST | /api/v1/service-requests/{id}/schedule | schedule | 200 |
| POST | /api/v1/service-requests/{id}/check-in | check-in | 200 |
| POST | /api/v1/service-requests/{id}/cancel | cancel | 200 |

Create requires an opaque Idempotency-Key of 16–128 URL-safe characters. The same tenant, employee, key and normalized payload replay the original 201 outcome within 24 hours. A changed payload returns 409. Expired keys can create a new request. Generate a new random key for each intended creation, and retain it for retries.

Example create body using synthetic reference IDs

```json
{
  "customerId": "00000000-0000-0000-0000-000000000001",
  "vehicleId": "00000000-0000-0000-0000-000000000002",
  "type": "Diagnostic",
  "source": "WalkIn",
  "priority": "Normal",
  "reportedConcerns": "Warning light reported",
  "items": ["Inspect warning light"],
  "notes": null,
  "odometer": null,
  "odometerUnit": null
}
```

Details include an opaque base64 version and history. PUT accepts version and the intake fields. Schedule accepts version and localAppointment as an offset-free ISO local date-time. The configured workshop IANA zone converts it to UTC; ambiguous and nonexistent times are rejected. A workshop without a configured zone cannot schedule. Trusted provisioning accepts an optional validated zone. Check-in accepts version; cancel accepts version and reason. Updates cannot change customer, vehicle, number or status.

List accepts pageNumber, pageSize, search, status, type, source, priority, customerId, vehicleId, appointmentFromUtc, appointmentToUtc, sortBy and sortDirection. Default is createdAtUtc descending, with ID as tie-break. Sort fields include requestNumber, appointmentUtc, priority and status. Response contains items and pagination metadata. Invalid inputs return 400 Validation Problem Details; missing or foreign resources return 404; invalid transitions, stale versions and conflicting keys return 409. Missing session and permissions return 401 and 403. Unexpected errors are sanitized.

## Persistence and safety

The additive AddServiceRequestManagement migration creates request, item, history, counter and replay tables and adds a nullable workshop time zone. It adds restricted composite customer and vehicle foreign keys using the existing staged customer unique index and a new vehicle unique index. These two foreign keys and the vehicle index are deliberately managed in migration SQL operations to preserve nullable legacy ownership. The EF snapshot does not represent those SQL-managed constraints. Review them when generating future migrations. No legacy ownership is inferred.

Creation runs within the existing authorized serializable write boundary. A transaction-owned SQL application lock serializes allocation and replay decisions per tenant. Unique indexes remain the final authority. Rowversion protects updates; status and edit history persist in the same transaction. Parent deletion is rejected for retained requests, including cancelled ones. Downgrade drops the new tables and time-zone column and loses their data. Use a reviewed backup and recovery plan before any production migration.

## Validation

The opt-in harness creates only a fresh local SQLEXPRESS catalog named AutoCare360_AC005B_Integration and refuses an existing database. It verifies the SQL instance and catalog on each connection and the API process’s live SQL session before HTTP mutations. Run from the repository root after a Release build

```powershell
dotnet build src/AutoCare360.sln -c Release
dotnet run --project tests/Integration/ServiceRequests/ServiceRequests.Validation.csproj -c Release -- --create-fresh
```

The catalog is retained. Repeating this command against an existing catalog refuses to write. The validation run used synthetic tenants, employees, customers and vehicles. It verified migration, authorization, antiforgery, replay, concurrent numbering, stale versions, lifecycle and restricted deletion. The first run exposed an EF child tracking issue; new history entries are now explicitly inserted. A subsequent guarded run with new synthetic fixtures passed. No development database was modified.

Ordinary CI runs database-independent .NET and Angular/Playwright regressions. The SQL harness requires local SQL Server and is opt-in. Frontend service-request integration remains AC-005C; dedicated browser regression coverage remains AC-005D. Business approval, retention and production release gates remain open.

## Interview notes

In ServiceRequestRepository.CreateAsync, sp_getapplock uses a transaction-owned lock keyed by tenant. This serializes counter allocation and idempotency checks. The unique index still protects the database from conflicting writers. In MutateAsync, the supplied version is compared with the stored rowversion and EF checks the original version on update. The domain Schedule and Cancel methods enforce transitions before recording history. Composite foreign keys enforce tenant and vehicle ownership even if an application check races with deletion.

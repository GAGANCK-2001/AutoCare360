# AC-005C — Angular Service Request workspace

## Workspace

Open **Service requests** from the authenticated navigation, or use the customer and vehicle row links to filter by ownership. The workspace supports server-side search, filters, sorting and pagination. Open a request number for details and history. Create selects a customer and then a vehicle from that customer's server-filtered list. Existing requests retain their owner and vehicle.

New and Scheduled requests support intake edits. CheckedIn requests permit notes and odometer corrections. Schedule and reschedule, check-in and cancellation use dedicated operations. Cancellation requires a reason and retains the record. Cancelled requests are read-only. Actions follow the session's permission grants; the API independently enforces authorization and tenant scope.

## Contracts and safeguards

The typed service calls the AC-005B routes under `/api/v1/service-requests`. Create uses a random Idempotency-Key retained for retries of the same payload. A changed payload gets a new key. Updates and commands send the opaque version returned by the API. Mutations refresh antiforgery through `/api/v1/auth/csrf`, using Angular's configured XSRF header. Requests are cancelled on workspace identity changes. Conflicts preserve the form and ask the operator to reload before retrying.

The schedule endpoint expects an offset-free local date-time and converts it using the configured workshop IANA time zone. Scheduled appointments display the returned zone and UTC instant in that zone. The API does not expose a workshop settings endpoint or the configured zone before a first appointment. The dialog therefore labels input as workshop local time and displays a known prior appointment zone when available. Missing configuration and ambiguous or invalid daylight-saving times are rejected by the server. A future approved read contract could make the configured zone visible before scheduling.

## Verification

From `src/AutoCare360.Web` run `npm run test:ci`, `npm run test:e2e` and `npm run build`. Run `dotnet build src/AutoCare360.sln -c Release` and `dotnet test src/AutoCare360.sln -c Release` from the repository root.

The screenshots below are actual Chromium renders with intercepted synthetic API responses, with no SQL connection. They illustrate the UI and do not establish SQL persistence.

![Service request workspace](screenshots/ac-005c/service-requests.jpg)

![Create intake](screenshots/ac-005c/service-request-create.jpg)

The local synthetic browser smoke check exercised listing, create, scheduling, check-in, checked-in edit restrictions and cancellation. Dedicated automated Service Request regression coverage is planned for AC-005D. SQL-backed validation remains the guarded AC-005B procedure and was not rerun for this frontend story. No migrations or database writes are required for the checks above.

## Interview notes

`ServiceRequestService.create` sends an idempotency key so an uncertain network outcome can be retried safely with the same payload. `ServiceRequestsComponent` uses RxJS `switchMap` to cancel stale searches and vehicle lookups. The version supplied to `update` and lifecycle commands lets the server reject stale writes with 409. A disabled control improves usability while server-side authorization and ownership checks remain authoritative. The API accepts local appointment input and resolves the workshop zone on the server, avoiding dependence on the browser's own time zone.

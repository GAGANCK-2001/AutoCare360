# AC-006C — Angular Repair Order workspace

## Workflow

Open Repair orders from the authenticated navigation. The list shows server-paginated orders in the API's fixed descending order. Change the page size or move between pages. Select an order number to view its intake, source, customer and vehicle references. The detail dialog supports direct links through `/repair-orders?orderId=...` and browser refresh.

In Service requests, a CheckedIn row offers Convert when the session has `repair-orders.convert`. Confirm the source, customer and vehicle before submitting. A successful conversion shows the order number and opens its details when `repair-orders.read` is granted. Converted requests are read-only.

## API contract and safeguards

The typed client uses GET `/api/v1/repair-orders` with `pageNumber` and `pageSize`, GET `/api/v1/repair-orders/{id}`, and POST `/api/v1/service-requests/{id}/convert` with the source version and an Idempotency-Key. The mutation bootstraps CSRF through the existing authentication service endpoint. The existing interceptor cancels operational requests when identity changes.

The API does not support search, filters, configurable sorting or order history. The list therefore exposes only pagination and the detail view shows the intake snapshot. Service Request history remains available in its existing detail dialog. There are no standalone order creation, edit or deletion controls.

The client retains the key for the same request version during the workspace lifetime. Network and server failures leave the confirmation open for a safe retry. A 409 requires refreshing the request before another confirmation. A converted or missing request cannot be resubmitted through the dialog. Server authorization and tenant isolation remain authoritative.

## Screenshots

These are actual Chromium renders using intercepted synthetic responses. They do not demonstrate SQL persistence.

![Repair order listing](screenshots/ac-006c/repair-orders.png)

![Order details](screenshots/ac-006c/order-details.png)

![Conversion confirmation](screenshots/ac-006c/conversion.png)

## Validation and interview notes

From `src/AutoCare360.Web` run `npm run test:ci`, `npm run test:e2e` and `npm run build`. The targeted browser suite is `npm run test:e2e -- repair-order-workflows.spec.ts`. No SQL access is needed.

`RepairOrderService.convert` sends the version and key after CSRF bootstrap. The version identifies the state the employee reviewed, while the key identifies the submission for replay. These solve different concurrency problems. The component uses the existing session grants to present actions, and the server independently checks authorization. `switchMap` cancels superseded list and detail requests. The authentication interceptor cancels requests when the workspace identity changes.

Order search, additional filters, history and lifecycle editing require separately approved API contracts. No backend or schema changes are included.

# AC-006A — Repair Order conversion requirements

**Status:** Proposed design for owner review. No Repair Order APIs, entities or migrations are implemented by this story.

## Current state

ServiceRequest has New, Scheduled, CheckedIn and Cancelled states, tenant-scoped numbers, intake details, customer and vehicle IDs, history and a SQL row version. CheckedIn permits notes and odometer corrections; cancellation requires a reason. The current API provides create, read, update, schedule, check-in and cancel operations. It has no conversion operation or Converted state. Customer and vehicle deletion is already restricted by service-request references. See the [requirements](SERVICE_REQUEST_REQUIREMENTS.md), [backend guide](SERVICE_REQUEST_IMPLEMENTATION.md) and [Angular guide](SERVICE_REQUEST_ANGULAR.md).

## Proposed workflow

1. An authorized employee opens a CheckedIn request in the current tenant. The workspace shows the current intake and a Convert action only when the employee has the conversion permission.
2. The employee confirms the source and submits its current version and a newly generated idempotency key. The server rechecks tenant, permissions, state, version and customer/vehicle ownership.
3. One transaction creates an Open Repair Order, allocates its number, records the source link and conversion history, and moves the request to Converted. The order stores its own intake snapshot. The response identifies the new order.
4. The workspace opens the order if the employee can read it. An uncertain response is retried with the same key and payload. A stale or already-converted request is refreshed without creating another order.

## Decisions for review

| Proposal | Rationale and open question |
|---|---|
| Only CheckedIn can convert | Check-in confirms physical intake. New, Scheduled and Cancelled cannot convert. Owner to confirm whether remote work needs an exception. |
| One order per request, permanently | A unique tenant/source relationship prevents duplicates. Multiple requests per vehicle remain allowed. Owner to confirm whether split orders are needed later. |
| Converted is terminal for the request | Preserve history and link the order. No request edits or cancellation after conversion. Order changes belong to the order. Owner to confirm correction policy. |
| Copy intake, retain references | Copy type, source, priority, concerns, requested items, notes and odometer with unit. Retain customer/vehicle IDs and source number. Do not copy contact details unnecessarily. Snapshot values are intake, not diagnosis, labor or approved work. |
| Open is the initial order state | The order is ready for future planning. Assignment, work progress, completion, invoicing and order cancellation require separate lifecycle decisions. |
| Tenant-scoped number | Use RO- followed by at least eight decimal digits from a serialized tenant counter. Numbers never reset; gaps are acceptable. Do not use MAX plus one. |
| Explicit permission grants | Administrator, Workshop Manager and Service Advisor may read, convert and update within their tenant. Other roles are denied until assignment and field access rules are approved. See the [matrix](AUTHORIZATION_MATRIX.md). |
| Retain history and references | No hard delete of orders or converted requests. Customer and vehicle deletion remains blocked while referenced, even after future closure. Owner to define retention and legal erasure policy. |
| No standalone order creation initially | Conversion provides traceability. Direct orders and retrospective imports need separate approval and contracts. |

## Acceptance criteria for implementation

- A valid conversion creates exactly one order in the same tenant, with the specified intake snapshot and immutable source link. Request state, version and history change atomically.
- A repeated identical submission returns the original result within the idempotency window. Concurrent requests cannot create two orders. A different payload using the same key or a stale version returns 409.
- Noneligible states return 409; invalid input returns 400; missing or foreign resources return 404 after authorization; unauthenticated and unauthorized requests return 401 and 403 respectively. Failures leave no partial order or history.
- Existing request operations continue to work. Converted requests cannot be edited or cancelled. Referenced customers and vehicles cannot be deleted.
- The UI shows only authorized actions, preserves input and retry identity on recoverable errors, and never exposes another tenant's data.

## Failure and scope boundaries

Unexpected failures return sanitized 500 responses. A lost response is not proof of failure. Refresh the request to discover its conversion state; access to order details requires read permission. No estimates, inspection, parts, labor, claims, invoices or payments are included. No order deletion or full repair execution workflow is proposed here.

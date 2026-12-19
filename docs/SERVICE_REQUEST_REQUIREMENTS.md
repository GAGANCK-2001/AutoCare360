# AC-005A — Service Request requirements

Status: proposal for business review. AC-005A defines a design only. No approval of the proposed rules, grants or rollout is implied. See the [architecture](SERVICE_REQUEST_ARCHITECTURE.md) for contracts and implementation details.

## Purpose and boundary

A Service Request records a customer's request for maintenance, repair or inspection of a specific vehicle before a Repair Order exists. Capture what the customer reports in their own terms. A reported noise or warning light is not a technician diagnosis. Diagnosis, labor, estimates, parts, claims, invoicing and Repair Orders are outside AC-005. No placeholder Repair Order ID is stored.

## Workflows

- A service advisor records a walk-in, telephone call or scheduled appointment for an existing customer and their vehicle.
- A request can cover routine maintenance, mechanical repair, accident-related repair or diagnostic inspection. Capture multiple concerns or requested services as separate entries when useful.
- A future appointment can be scheduled and rescheduled. Arrival can be recorded directly from New for a walk-in.
- Cancel before conversion with a reason. Retain the record and status history for traceability. No hard-delete endpoint is proposed.
- Multiple open requests for one vehicle are allowed. A similar request may be shown as a warning in a future UI, but is not rejected automatically.

## Proposed data and validation

| Field | Rule |
|---|---|
| Tenant, actor | Derived from the verified session. Never accepted as client authority. |
| Customer and vehicle | Required, nonempty IDs. Vehicle must belong to that customer in the same tenant. Foreign and missing IDs have the same 404 response. |
| Request number | Server-generated, immutable and unique within the tenant. No client-supplied number. |
| Type | Required enum: Maintenance, MechanicalRepair, AccidentRepair, Diagnostic. |
| Source | Required enum: WalkIn, Telephone, Appointment. Source describes intake, not status. |
| Priority | Normal (default), High, Urgent. Define escalation rules with the business before release. |
| Reported concerns | Required nonblank text, maximum 2,000 characters. Optional additional requested items, at most 20 with 200 characters each. Trim input; reject blank items. Items are intake descriptions, not priced work. |
| Appointment | Optional UTC instant for New, required for Scheduled. Appointment-source requests may be New until scheduling. Reject past appointments on scheduling. Preserve the original IANA time zone used for display and reject invalid or ambiguous local times in the UI. |
| Check-in | Set by server on check-in, UTC, never client-editable. |
| Odometer | Optional nonnegative integer with required unit km or mi when present. Both absent or both present. |
| Notes | Optional, maximum 2,000 characters. Avoid sensitive or diagnostic content in logs. |
| Audit | Created/updated UTC and employee IDs from session; status history records actor, time and transition. |
| Cancellation | Required nonblank reason, maximum 500 characters, on cancel only. |
| Version | Opaque concurrency token returned to the client and required for mutations. |

Enums, lengths and defaults are proposed limits. Validate atomically in the domain and at the API boundary. Do not accept undefined enum values or silently truncate. Dates are stored in UTC. Appointment time zone ownership and daylight-saving display rules need workshop confirmation.

## Lifecycle

```mermaid
stateDiagram-v2
    [*] --> New
    New --> Scheduled: schedule
    Scheduled --> Scheduled: reschedule
    New --> CheckedIn: walk-in check-in
    Scheduled --> CheckedIn: check-in
    New --> Cancelled: cancel with reason
    Scheduled --> Cancelled: cancel with reason
    CheckedIn --> Cancelled: cancel with reason
    CheckedIn --> Converted: future AC-006 only
    Cancelled --> [*]
    Converted --> [*]
```

New and Scheduled permit ordinary edits. CheckedIn permits notes and odometer corrections only; retain audit history. Cancelled is read-only. Converted is reserved for a future approved Repair Order workflow and cannot be set in AC-005. Cancellation after check-in is proposed for abandoned intake and requires a reason. A checked-in record cannot be rescheduled. Reject invalid transitions with 409. Every successful command records history and advances the version in one transaction.

## Permissions

| Permission | Administrator | Workshop Manager | Service Advisor | Technician / Claims Officer / Inventory Manager / Accountant |
|---|:---:|:---:|:---:|:---:|
| service-requests.read | Yes | Yes | Yes | No |
| service-requests.write | Yes | Yes | Yes | No |
| service-requests.schedule | Yes | Yes | Yes | No |
| service-requests.check-in | Yes | Yes | Yes | No |
| service-requests.cancel | Yes | Yes | Yes | No |

These are proposed grants, not active catalog entries. Deny unknown permissions. Existing Customer and Vehicle grants remain unchanged. Selecting references requires the relevant read permissions; do not broaden access implicitly. Authorization and tenant scope must be rechecked inside the write boundary.

## Acceptance and business decisions

Acceptance includes valid creation, ownership rejection, tenant isolation for all operations, permission denial, unique numbers under concurrent creation, valid and invalid transitions, cancellation retention, search and pagination, stale update conflicts and protected parent deletion. The Angular workspace must support accessible keyboard navigation and clear loading, empty and error states.

Business approval is still needed for cancellation after check-in, editable checked-in fields, multiple concerns and item limits, numbering format and gaps, duplicate submission policy, appointment time zones and priority definitions, and role grants. Future technician access needs assignment and minimum-data rules. Existing historical ownership must never be inferred. No client approval is implied by this proposal.

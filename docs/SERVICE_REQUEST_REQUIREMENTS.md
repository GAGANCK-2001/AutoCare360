# AC-005A — Service Request requirements

Status: proposed project design decisions for owner review. These decisions do not constitute client approval or authorize rollout. See the [architecture](SERVICE_REQUEST_ARCHITECTURE.md).

## Purpose and boundary

A Service Request records a customer's request for maintenance, repair or inspection of a specific vehicle before a Repair Order exists. Record customer-reported concerns in their own terms. A warning light is not a technician diagnosis. Diagnosis, labor, estimates, inventory, claims, invoicing and Repair Order implementation are outside AC-005.

Walk-in, telephone and appointment intake support maintenance, mechanical repair, accident-related repair and diagnostic inspection. Multiple requested items may describe intake needs. Create always starts New. Schedule separately for a future appointment or check in directly for a walk-in.

## Decision register

All rows are proposed project assumptions pending owner review. The rationale explains the initial release choice.

| Topic | Proposed decision | Rationale | Status |
|---|---|---|---|
| Cancellation after check-in | Allow with cancel permission and a required reason. Cancelled is terminal. | Preserve abandoned intake and accountability. | Assumption |
| Editing | New and Scheduled allow intake edits with write permission. Scheduling changes use schedule. CheckedIn allows only notes and odometer corrections with write permission and an audit entry. Cancelled is read-only. | Protect the intake history after arrival. | Assumption |
| Number | `SR-00000001` using a tenant counter, minimum eight digits, growing without truncation. Never reset or reuse. Gaps are acceptable. | Human-readable within a tenant; no dependence on year or time zone. | Assumption |
| Duplicate submission | Require an opaque random Idempotency-Key on create, scoped to tenant and employee. Retain replay for 24 hours. Same key and normalized payload replays the result; a different payload conflicts. | Protect retries without forbidding legitimate repeat visits. | Assumption |
| Time zones | Store UTC instants and the workshop IANA zone used for scheduling. Resolve local input in that zone; reject nonexistent times and require an explicit offset choice for ambiguous times. | Preserve the intended appointment across daylight-saving changes. | Assumption |
| Priority | Normal by default, High for time-sensitive work, Urgent for a reported immediate safety concern requiring prompt review. Administrator, Workshop Manager and Service Advisor may assign or change it with write permission. | Small intake vocabulary; priority is not a diagnosis or a guarantee of service. | Assumption |
| Roles | Administrator, Workshop Manager and Service Advisor receive the five service-request permissions below. Other roles receive none. | Least privilege for intake. | Assumption |
| Multiple open requests | Allow multiple for one vehicle. A future advisory warning may flag similar requests. | Separate concerns and visits may overlap. | Assumption |
| Retention | Retain requests and history, including cancelled requests. No hard delete. Referenced customers and vehicles cannot be deleted. | Preserve operational traceability. | Assumption |
| Conversion | AC-005 has no conversion endpoint or Repair Order reference. AC-006 may record a real order link, actor and UTC time atomically when conversion is approved. | Avoid fictional orders or premature coupling. | Assumption |

Owner questions remain on post-check-in cancellation and corrections, retention and lawful erasure, priority escalation, numbering display and gaps, replay retention, workshop time zone configuration and proposed grants. Resolve these before production release. Existing legacy ownership must never be inferred.

## Validation

| Field | Proposed rule |
|---|---|
| Tenant and actor | Derive from the verified session. Never accept client authority. |
| Customer and vehicle | Required nonempty IDs. Vehicle must belong to the selected customer in the current tenant. Missing or foreign references return 404. Immutable after create. |
| Request number | Server-generated, immutable, unique per tenant. |
| Type | Maintenance, MechanicalRepair, AccidentRepair or Diagnostic. |
| Source | WalkIn, Telephone or Appointment. Describes intake. |
| Priority | Normal, High or Urgent. Defaults to Normal. |
| Reported concerns | Required nonblank text, up to 2,000 characters. Up to 20 optional item descriptions of 200 characters each. Trim and reject blank items. |
| Appointment | Set through schedule or reschedule only. Future UTC instant and valid workshop IANA zone required. Appointment source may remain New until scheduled. |
| Check-in | Server sets UTC time on check-in. |
| Odometer | Optional nonnegative integer and km or mi together. |
| Notes | Optional, up to 2,000 characters. |
| Audit | Server sets employee and UTC timestamps. Record changes and transitions with actor, time and changed field names, without sensitive text in logs. |
| Cancellation | Required nonblank reason, up to 500 characters, on cancel only. |
| Version | Opaque rowversion returned to client, required for updates and commands. |

Validate atomically, reject undefined enums and do not silently truncate. Proposed limits remain subject to review.

## Lifecycle and permissions

```mermaid
stateDiagram-v2
    [*] --> New
    New --> Scheduled: schedule
    Scheduled --> Scheduled: reschedule
    New --> CheckedIn: check-in
    Scheduled --> CheckedIn: check-in
    New --> Cancelled: cancel with reason
    Scheduled --> Cancelled: cancel with reason
    CheckedIn --> Cancelled: cancel with reason
    CheckedIn --> Converted: future AC-006 only
    Cancelled --> [*]
    Converted --> [*]
```

New and Scheduled allow intake edits. CheckedIn permits only notes and odometer corrections with audit entries. Cancelled is immutable. Commands require the corresponding permission and current version. Invalid transitions and stale versions return 409. Successful changes record history and advance the version in one transaction. Converted is reserved for AC-006 and cannot be set in AC-005.

| Permission | Administrator | Workshop Manager | Service Advisor | Technician | Claims Officer | Inventory Manager | Accountant |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| service-requests.read | Yes | Yes | Yes | No | No | No | No |
| service-requests.write | Yes | Yes | Yes | No | No | No | No |
| service-requests.schedule | Yes | Yes | Yes | No | No | No | No |
| service-requests.check-in | Yes | Yes | Yes | No | No | No | No |
| service-requests.cancel | Yes | Yes | Yes | No | No | No | No |

These grants are proposed, not active catalog entries. Deny unknown permissions and keep existing Customer and Vehicle grants unchanged. Reference selection also requires relevant read permissions. Recheck authorization and tenant scope at the write boundary. Future technician access requires a separate assignment and minimum-data policy.

## Story acceptance

- AC-005B validates all fields, transitions and permissions, enforces ownership and restricted deletion, generates unique numbers under concurrency, handles idempotent replay and stale versions, and verifies SQL persistence in a guarded isolated database.
- AC-005C provides accessible listing, intake, details, history, scheduling, check-in and cancellation with permission-aware actions, correct time-zone input and conflict recovery.
- AC-005D adds deterministic simulated browser regressions and opt-in guarded SQL/API tests for isolation, concurrency, persistence, lifecycle and parent deletion. Normal CI stays database-independent.

No public client approval or production release authorization is implied.

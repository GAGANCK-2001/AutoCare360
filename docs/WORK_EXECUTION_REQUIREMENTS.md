# AC-010A — Workshop Work Execution requirements

**Design proposal pending owner approval.** No new state, grant or endpoint is enabled by this document. AC-010B remains pending approval. See the [decision brief](WORK_EXECUTION_DECISION_BRIEF.md), [architecture](WORK_EXECUTION_ARCHITECTURE.md) and [authorization matrix](AUTHORIZATION_MATRIX.md#ac-010a-proposed-work-execution-permissions).

## Current boundary

A [Repair Order](../src/AutoCare360.Domain/Service/RepairOrder.cs) is created Open from a checked-in request with an intake snapshot. Its current enum has only Open. [Estimates](../src/AutoCare360.Domain/Estimates/Estimate.cs) record revision-specific customer decisions through staff verification. [Claims](CLAIMS_MANAGEMENT_REQUIREMENTS.md) record insurer responses separately. [Inventory](INVENTORY_IMPLEMENTATION.md) supports reservations and release, not issue or return. No current API authorizes execution, technician access or billing.

## Proposed first-release workflow

1. A Workshop Manager assigns one active same-tenant technician to an Open order. Record assignment, actor and UTC time. Reassignment ends the old assignment and removes its access.
2. The manager verifies the current Approved Estimate revision and its recorded customer acceptance before explicitly authorizing its exact scope. A claim approval is independent and is neither customer consent nor payment. Record the authorization and its revision, actor, evidence reference and time. Owner must approve the verification procedure and exceptions.
3. The assigned technician starts work against that authorization. Starting a task permits an explicit issue of reserved parts only after a fresh server check of task, assignment, authorization, balance and reservation. Propose manager-controlled issue in the first release. Starting alone does not consume stock. Each issue reduces on-hand and reserved together and records the task and reservation.
4. The technician records task progress, inspection findings, elapsed labor, odometer and bounded notes. Pause with reason; resume only with current authorization. Pause on changed or withdrawn scope until a new approved revision and authorization are recorded. Managers append reasoned corrections referencing the original entry; technicians may request corrections. No billing rate is implied.
5. The technician requests completion. A different manager inspects and approves completion after checking required tasks, labor entries, issued/returned parts, released unused holds and current customer authorization. Claims may remain pending; their effect on closure needs owner approval. Close retains history and references. No invoice or payment is produced.
6. Cancel before or during work only by a manager with reason. Stop work, reconcile issued items through authorized returns and release unused reservations before terminal cancellation. Do not delete history. Reopening is deferred.

## Proposed lifecycle

```mermaid
stateDiagram-v2
  [*] --> Ready
  Ready --> InProgress: authorized start
  InProgress --> Paused: reason
  Paused --> InProgress: recheck authorization
  InProgress --> AwaitingInspection: request completion
  AwaitingInspection --> InProgress: inspection rejects
  AwaitingInspection --> Completed: independent inspection
  Completed --> Closed: manager closure
  Ready --> Cancelled: reconcile and cancel
  Paused --> Cancelled: reconcile and cancel
```

These are proposed execution states linked to the order. Decide whether to expose them as an execution state or extend the order status; retain the existing Open contract until a migration and compatibility plan are approved. In-progress cancellation first pauses work. Completed and closed work is not silently reopened.

## Acceptance criteria

| Scenario | Expected outcome |
|---|---|
| No current approved customer revision | Start rejected with 409; no issue or progress committed |
| Unassigned or foreign technician | Deny access; foreign and missing resources both 404 after permission checks |
| Competing assignment or start | One version wins; stale requests return 409 without partial changes |
| Repeated issue key | Same payload replays; changed payload conflicts; no double decrement |
| Insufficient reservation or duplicate return | 409, unchanged balances and ledger |
| Scope changes after approval | Block affected work until a new revision and customer approval are verified |
| Completion with unresolved tasks or unreconciled stock | 409 with safe actionable reason |
| Inspection by completing technician | Reject independent approval; preserve work |
| Invalid fields or missing session | Structured 400 or 401; insufficient permission 403 |

## Decision register

| Topic | Proposed default and rationale | Owner decision |
|---|---|---|
| Authority | Exact current Approved customer revision plus explicit staff authorization; Claims never authorizes work. Prevent scope drift. | Blocking: exceptions, verified consent procedure, revoked approval handling |
| Roles | Manager assigns, authorizes, issues, inspects and closes; assigned technician records work and requests completion. Separate inspection from work. | Blocking: delegation, independent inspection and overlapping roles |
| Labor | Record actual duration and actor without prices; no implied billable time. | Blocking: minimum entry and correction rules; billing policy deferred |
| Parts | Explicit versioned issue against a hold; return only against net issued, release unused holds. | Blocking: authorized issuer and reconciliation rules; transfers deferred |
| Evidence | Bounded notes and controlled references only, no uploads. Minimize sensitive data. | Blocking: allowed evidence and access; retention and legal review required |
| Mobile | Responsive online forms with explicit conflict recovery; no offline writes. | Offline synchronization, notifications and reporting deferred |
| Closure | Require completed tasks, inspection, authorized scope and reconciled stock. | Blocking: whether unresolved Claims prevent closure; billing remains separate |

Technicians see only assigned work and minimal vehicle identification, with no contact, pricing, Claims, insurer or payment data. The server checks each resource and permission. Retention, legal holds, erasure, reporting access and mobile device policies require owner and privacy review. No legal or accounting compliance is asserted.

The [decision brief](WORK_EXECUTION_DECISION_BRIEF.md) records proposed defaults, risks and blocking owner decisions. Reassignment requires a reason and outstanding work to stop. Technicians can request corrections without editing posted records. No work begins from insurer approval or payment.

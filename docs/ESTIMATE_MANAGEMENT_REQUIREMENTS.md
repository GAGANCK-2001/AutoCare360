# AC-007A — Estimate management requirements

**Status — recommended, pending owner approval.** No estimate functionality, permissions, schema or release approval is introduced by this document. See the [architecture](ESTIMATE_MANAGEMENT_ARCHITECTURE.md) and [permission proposals](AUTHORIZATION_MATRIX.md#ac-007a-proposed-estimate-permissions).

## Existing boundary

A converted Service Request creates one tenant-scoped Open Repair Order with customer and vehicle references and an intake snapshot. The order exposes read and conversion only. It has no implemented work, closure, estimate or approval lifecycle. The [conversion guide](REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md) and [Angular guide](REPAIR_ORDER_ANGULAR.md) describe the current behavior. Estimate lines would describe proposed charges, not inventory reservations, completed work or invoices.

## Proposed first-release workflow

1. An authorized employee opens an Open Repair Order and creates a draft estimate from its reference. Intake concerns may be shown for context. Do not infer diagnosis, prices or approved work from requested items.
2. The employee enters itemized charges and a currency. The server validates and calculates a preview. The employee saves a draft and submits a frozen revision for review.
3. An authorized reviewer records a decision with evidence of the customer decision if required. Initial proposal is staff-assisted recording of verified consent; this is not a customer login or proof of consent by itself. The owner must approve the evidence and identity procedure before enabling approval.
4. A decline records a reason. A correction creates a new revision, preserving the prior snapshot and decision. Material changes require a new approval. An approved estimate does not automatically authorize work, create an invoice or update inventory.
5. The workspace shows the current revision and history. Expiry or cancellation prevents further approval of that revision. The server validates every transition against current state and version.

## Decision register

All choices below are recommended, pending owner approval. See the [decision brief](ESTIMATE_DECISION_BRIEF.md) for defaults, design impacts and risks.

| Topic | Initial proposal and reason | Owner decision needed |
|---|---|---|
| Draft and revise | Administrator, Workshop Manager and Service Advisor may draft and revise within the tenant. Revisions retain the commercial history. | Recommended, pending owner approval: the same roles submit. Confirm separation of duties. |
| Submit and decide | Same staff may submit; Manager and Administrator may record approval or decline with evidence. Staff recording a decision is distinct from the customer making it. | Recommended, pending owner approval: Administrator and Workshop Manager record verified acceptance or decline. Confirm approval limits and independent review. |
| View | Same three roles may read. Technician, customer and insurer access is deferred. | Define assignment, identity, field redaction and consent before granting access. |
| Customer consent | Require verified customer consent before Approved; initially record a reference to independently verified consent through an approved staff process. | Recommended, pending owner approval: record a controlled reference to independently verified offline consent, method, time and employee. Confirm verification and legal requirements. No customer portal is approved. |
| Multiplicity | One estimate record per Repair Order with sequential immutable submitted revisions. | Recommended, pending owner approval: supplements are replacement revisions with a visible delta and full reapproval. Competing options remain deferred. |
| Changes | Changed lines, tax, discount or currency require a new revision. Prior approval applies only to its exact revision. | Define whether any nonfinancial corrections preserve approval and how active work is affected. |
| Lifecycle | Draft → Submitted → Approved or Declined. Submitted may expire or be cancelled; Draft may be cancelled. Revision creates a new Draft. | Recommended, pending owner approval: 14 days from submission in UTC; only Administrator and Workshop Manager may cancel drafts or submitted revisions with a reason. Treatment of approved revisions remains open. |
| Pricing | Itemize labor hours/rates, parts quantities/unit prices, fees, discounts and tax basis. Calculate server-side with decimal arithmetic. | Recommended, pending owner approval: one configured currency, tax-exclusive prices, line discounts before tax, per-line rounding away from zero to currency minor units. Confirm jurisdiction and precision. |
| Partial approval | Defer partial approvals. A revised estimate can omit declined work and be resubmitted. | Decide whether partial decisions and supplements need separate approvals. |
| Notifications | Show status in the workspace; no external notifications initially. | Decide channels, delivery evidence and consent for messaging. |
| Retention | Retain revisions and decisions with actor, time and reason. No hard delete. | Recommended, pending owner approval: no user hard delete; define retention, lawful erasure, access and evidence storage before release. |
| Order changes | Recheck order eligibility on writes. Preserve the source reference and snapshot; do not silently recalculate or invalidate decisions. | Define invalidation when order context changes and behavior on future closure. Orders currently only support Open. |
| Claims | Insurer estimates and claims negotiation are deferred. | Decide separate insurer permissions, data sharing and approval authority. |

## Proposed lifecycle and validation

| State | Allowed operations |
|---|---|
| Draft | Edit with write permission; submit after validation; cancel with reason. |
| Submitted | Read frozen revision; approve or decline with decision permission and evidence; cancel with reason or expire under server policy. |
| Approved / Declined / Expired / Cancelled | Read history; create a new Draft revision with write permission if policy permits. No in-place edits to a frozen revision. |

The server determines expiry using UTC and an approved policy. A submitted revision must have at least one valid line, a supported currency, positive quantities, nonnegative prices and valid discount/tax inputs. Enforce bounded decimal precision and lengths, reject nonfinite or out-of-range values and overflow, and reject client-supplied totals as authoritative. Define exact limits and rounding with the owner before implementation. Require a reason for decline and cancellation and evidence for approval. Tenant, actor, numbers and timestamps come from the server.

## Acceptance criteria and failure cases

- Authorized staff can draft against an existing same-tenant Open order, review server-calculated item totals, submit a frozen revision and record an authorized decision with evidence.
- A revision retains inputs, calculation policy and results sufficient to reproduce its totals. Changing financial content creates a new revision and never transfers approval automatically.
- Foreign and missing order/estimate IDs are indistinguishable after authorization. Invalid input returns structured 400, missing session 401, denied action 403, missing resource 404 and stale version or invalid transition 409.
- A retry with the same key and payload returns the original result within the approved window; mismatched reuse conflicts. Concurrent writes cannot allocate duplicate numbers or approve stale revisions. Failure leaves no partial revision or history.
- The UI preserves input on recoverable failures, refreshes on conflict and never exposes another tenant's data. Unknown errors use sanitized Problem Details.
- Customer, technician and insurer portals, parts reservation, repair execution, invoice generation and payment are outside this story and the proposed first release.

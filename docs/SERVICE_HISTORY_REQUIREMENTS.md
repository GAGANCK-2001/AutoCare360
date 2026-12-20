# AC-013A — Service History requirements

**Design proposal only.** Service History is the final stage of the [vehicle service workflow](VEHICLE_SERVICE_WORKFLOW.md). No history API, permission or UI is implemented. The [architecture](SERVICE_HISTORY_ARCHITECTURE.md) describes a proposed staff-only read model.

## Purpose and scope

An authorized employee can find a vehicle in the active tenant and review its finalized service visits, newest handover first. Each entry identifies the source Repair Order and completed Vehicle Delivery. Source modules retain ownership of all records. History cannot edit, delete, approve, settle or deliver anything.

The vehicle ID, not registration or customer name, identifies the vehicle. The existing Vehicle has a CustomerId and tenant ownership; Repair Order retains CustomerId and VehicleId from intake. Current vehicle updates do not implement ownership transfer. Do not infer historical ownership from the current customer, merge histories across tenants, or expose prior customer contact details. A future transfer needs an approved ownership timeline and disclosure policy. Until then use same-tenant vehicle scope and display no customer identity in the timeline. Missing or foreign IDs return the same 404 after authorization. Unmapped legacy records remain excluded.

## Visibility and eligibility

Propose a new `service-history.read` permission for Workshop Managers only, pending owner approval. No implicit grant to Administrator, Advisor, Technician, Claims Officer, Inventory Manager or Accountant. Existing module permissions remain independent. A history grant permits only the minimal summary below; source detail requires its own existing permission and resource checks. No customer or insurer portal or export in the first release.

| Source | Proposed timeline rule |
|---|---|
| Repair Order | Open is the only current status. Include its reference only when the matching delivery is Completed; do not invent a closed order state. |
| Work Execution | Require the matching Closed execution and independent inspect-approve after authorization, before close. Show inspected completion summary, not technician notes or actor details. |
| Estimate | Require the delivery's exact approved, accepted revision and matching work authorization and issued invoice. Show revision reference only; exclude draft, declined, cancelled and superseded revisions as independent visits. |
| Billing / Payment | Require matching Issued invoice with zero outstanding after reversals for finalized delivery. Show issued reference and settled-at-handover indicator only when supported by verified sources; no amounts, methods, payment references or credentials. |
| Claims | No pending claim for handover. No claim detail or outcome by default; claim approval is not payment. Any future outcome summary requires separate disclosure approval. |
| Vehicle Delivery | Completed only, with server completion time. Ready and Cancelled are not handovers. Never expose recipient verification reference, method, identity evidence or handover notes. |
| Inventory | Reconciled issued/returned movements belong to Work and Inventory. Do not expose balances, costs or supplier data; optional part summary requires separate approval. |

No draft, cancelled, reversed or superseded record creates a separate finalized visit. If a required source is missing, inconsistent or no longer verifiable, do not present the visit as finalized. Return a safe unavailable/incomplete indication without revealing restricted fields; never silently substitute the newest revision. Corrections after delivery currently require a separately approved compensating workflow. Until that exists, do not rewrite history or invent a correction state. If a later approved correction changes eligibility, surface a minimal correction indicator only with an authoritative source and preserve the original reference.

## Workflow and acceptance

1. Staff select a same-tenant vehicle or search by permitted registration. Resolve the vehicle under tenant scope; do not search customer contact or evidence fields.
2. Show bounded pages of finalized visits ordered by completion UTC descending, then unique delivery ID descending. A vehicle with no eligible visits returns an empty page.
3. Show safe source references and whether source navigation is available. Each source endpoint independently authorizes access; a reference never grants access. An authorized summary can remain visible without a link to a restricted module.
4. Invalid paging returns 400 Problem Details; no session returns 401; missing permission returns 403. Missing and foreign vehicles return identical 404. An unavailable required source returns a sanitized 503 or an explicitly incomplete page, never a false success. Retry with a fresh read.
5. A consistent read must not combine incompatible versions. Recheck source relationships and versions; report a conflict or temporary unavailability on change. Reads do not mutate source records or trigger payment, delivery or inventory actions.

## Retention and release decisions

Retain source records under each owner's policy; history has no independent deletion or retention clock. Do not create a duplicate financial or identity archive. Legal retention periods, privacy access, disclosure, ownership transfer, erasure exceptions, export authorization and audit retention require owner and jurisdiction-specific review. Do not infer compliance. No bulk export or hard-delete endpoint is proposed. Source deletion must respect existing restricted relationships; never cascade deletion for history. A future export needs separate permission, purpose, redaction and audit. Record access audit only through an approved minimal mechanism, excluding raw query terms and sensitive data. Production employee access remains subject to existing release gates.

## Delivery acceptance

Implement only after approval of visibility and role grants. Tests should prove tenant isolation, exact source binding, deterministic paging, no sensitive fields, consistent missing/foreign behavior and safe handling of stale sources. Verify the read model never grants source-module access. Service History is staff operational context, not customer disclosure or a legal record export.
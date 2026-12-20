# AC-012A — Vehicle Delivery requirements

**AC-012B implements the backend baseline.** Production review gates remain open. Delivery records physical handover. It does not authorize repairs, settle a payment, decide a claim or create customer-facing service history. See the [architecture](VEHICLE_DELIVERY_ARCHITECTURE.md) and [full journey](VEHICLE_SERVICE_WORKFLOW.md).

## Current contracts and proposed eligibility

The Repair Order remains Open; its separate Work Execution reaches Closed after independent inspection. An inspect-approve event precedes close, with authorization and stock reconciliation checked by Work Execution. Billing creates an immutable Issued invoice from approved scope and records allocations and reversals. An invoice may have an outstanding balance. Claims decisions are separate from customer consent and payment. None of these contracts records physical delivery.

The backend enforces one delivery record per order. A manager prepares a Ready record only for a same-tenant Open order with Closed execution, current exact-revision authorization and successful independent inspection, and one Issued invoice matching that execution and revision. Recheck at handover. Require zero outstanding after reversals by default. Pending Claims and unpaid balances block handover; no override is implemented. A future explicit exception needs a separately approved permission, reason and evidence; until defined, block handover. A claim approval is not settlement. A closed execution is not proof of customer receipt.

## Proposed workflow

1. A Workshop Manager selects an eligible order. Show vehicle and minimal customer identity, inspection and billing readiness, outstanding balance and exact source references. Record an optional planned pickup UTC time with workshop time zone shown. Scheduling is a plan, not handover.
2. Verify the recipient against the tenant's customer/vehicle relationship. For an authorized representative, record relationship category and controlled authorization reference after independent staff verification. Record verification method, UTC time and employee. Do not store identity documents or secrets. Exact verification procedure is an owner release decision.
3. At pickup, recheck all eligibility and identity evidence. Record final odometer and unit, condition summary, and bounded lists of keys, documents and items handed over. Record actual server UTC time and actor. Odometer below the recorded intake value requires correction or reviewed exception; propose rejecting it initially. Record exceptions to condition with a reason, not silent edits.
4. Complete once. Preserve the handover snapshot and source versions. A failed or cancelled preparation retains history and never marks a vehicle delivered. A manager may cancel Ready with a reason. Completed and Cancelled are terminal; corrections need a future reviewed compensating workflow.

## Acceptance and failures

| Scenario | Proposed outcome |
|---|---|
| Eligible order and verified recipient | Complete once with immutable handover evidence and history |
| Inspection absent, rejected, superseded or work not Closed | Conflict; no delivery |
| Invoice missing, draft, mismatched or outstanding after reversal | Conflict; no delivery |
| Missing verification, invalid odometer or oversized fields | Structured validation error; preserve input |
| Wrong tenant or missing ID | Same 404 after permission checks |
| Missing permission or invalid session | 403 or 401; no write |
| Concurrent completion, stale version or changed source | 409; reload, no duplicate handover |
| Matching idempotency retry | Return original authorized result; changed payload conflicts |
| Unexpected failure | Sanitized 500; atomic rollback |

## Owner decisions

The proposed manager-only workflow needs approval for role grants, representative verification, pickup scheduling, evidence methods, item and odometer units, corrections and retention. Decide whether outstanding balances or pending Claims can ever be overridden and by whom. Tax, invoice, privacy, consent and legal retention requirements remain jurisdiction-specific review gates. No legal or payment compliance is asserted. Service History later consumes separately authorized, finalized records under its own visibility and retention rules.
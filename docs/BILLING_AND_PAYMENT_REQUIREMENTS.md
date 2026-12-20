# AC-011A — Billing and Payment requirements

**Design proposal for owner review.** No invoice, payment, delivery or service-history capability is implemented by this story. See the [architecture](BILLING_AND_PAYMENT_ARCHITECTURE.md) and [vehicle journey](VEHICLE_SERVICE_WORKFLOW.md).

## Workflow and eligibility

1. An authorized billing employee selects a Repair Order with a completed independent Work Execution inspection. The server verifies the exact approved execution scope and reconciled stock before offering a draft. Recommend requiring execution Closed for first issue, since closure already requires released holds and current authorization. A Repair Order itself remains Open in the current model. A Claims decision is not payment or customer authorization. Pending-Claims closure policy remains an unresolved release gate.
2. Draft from the inspected execution and its exact Approved Estimate revision. Show source references, approved quantities and prices, actual recorded labor and net issued parts. Never bill intake requests, reservations, unapproved revisions, correction requests, or unperformed work as consumption. Proposed first release bills approved scope only where completion and source quantities can be reconciled unambiguously. Block missing mappings or overages for review. No automatic labor rate from elapsed time.
3. An authorized employee reviews lines and calculated amounts. The server validates the current source versions and configured currency/tax policy on issue, assigns a tenant-scoped invoice number and freezes the snapshot. Issue is distinct from payment, delivery and accounting posting.
4. Record externally received payments with a controlled reference and method, amount, currency and received UTC time. Allocate explicitly to an issued invoice. This records evidence of receipt and does not charge a card or verify bank settlement. Show outstanding balance and allocation history. Partial payments are allowed. Reject allocation above the outstanding amount; retain excess as unapplied credit only if an approved handling workflow exists. Recommend rejecting excess in the initial invoice-only workflow.
5. Correct issued financial records through separately authorized reversal or credit-note entries, never by editing or deleting issued invoices or payments. A failed payment has no settled allocation. Reverse a previously recorded payment with a reason and compensating entries. Refund only against verified net received amounts, with independent authorization and a linked reference. Credit notes reduce invoice liability; refunds return money and are separate operations. Defer both write workflows until their approval and legal rules are approved.

## Proposed rules and acceptance

- Tenant scope applies to every source, invoice, allocation and read. Missing and foreign IDs are indistinguishable after permission checks. Require active session, named permission and transaction-time recheck. No implicit access for administrators, technicians, claims staff or customers.
- Use decimal quantities and amounts, never floating point. Reproduce each line from quantity, unit rate, discount, tax input and policy version. Follow the Estimate policy's per-line gross, discount, net and tax rounding for the original approved amounts. Capture currency and minor units. Reject mixed currencies and missing policy. Any separate taxable fee or changed price requires approved scope, not an arbitrary invoice adjustment.
- Record labor against approved labor lines only where completed tasks map to them. Existing labor records do not establish billable hours, rates or corrections. Propose approved quantity capped by completed, unambiguous task scope; block variable labor billing until units, corrections and rules are approved.
- Net parts means issue minus linked returns, mapped to the approved part line. Do not bill reserved or released quantities. Reconcile immutable movements and compensating work records. Fees have no execution consumption record today. Require explicit reviewed mapping before inclusion; do not silently charge all fees.
- Approved Estimate supplements replace the current revision. Preserve prior authorizations and completed work. If work spans revisions, reconcile line identity and quantities explicitly; current line indexes alone cannot establish identity across revisions. Block issuance until a reviewed mapping is available.
- Draft edits use version checks. Issue and payment recording use idempotency keys bound to tenant, actor, operation and payload. Concurrent issue must not duplicate an invoice. Concurrent payments must not overallocate. A repeated matching request returns the original result; a changed payload or stale version conflicts.
- Preserve issued snapshots, payment allocations, reversals and attributed UTC events. No user hard delete. Restrict sensitive payment references and avoid card, bank credential or evidence contents in logs. Retention, erasure, legal holds and disposal require owner and jurisdiction-specific review.
- Vehicle Delivery may later consume a separately authorized billing readiness projection. Payment is not proof of delivery. Service History may later consume finalized work and delivery records under separate visibility rules. Neither is implemented here.

## Failure and review cases

Return structured validation errors for invalid amounts, missing references or unsupported currency; deny unauthorized actions; return not-found for inaccessible resources; conflict on stale versions, duplicate issuance, over-allocation or unreconciled scope. Unexpected failures have sanitized responses. A lost response requires retry with the same key or read-back, never a second payment entry.

Owner decisions include who may draft, issue, record or reverse payments and authorize credits; whether payment or insurer settlement is required for delivery; rounding and jurisdiction-specific tax policy; approved labor and fee mapping; invoice legal fields, numbering obligations, retention, privacy and refunds. No legal, tax, accounting or payment processing compliance is asserted.

## Acceptance for later implementation

- Given a closed, independently inspected execution with current approved scope and reconciled sources, an authorized user can draft and issue one reproducible invoice. Otherwise no invoice is issued.
- Issued amounts and history remain unchanged when source records change. Duplicate and concurrent commands cannot duplicate numbers, invoices or allocations.
- Partial payment updates outstanding balance exactly; invalid, failed, duplicate and overpayment attempts cannot settle the invoice incorrectly.
- Corrections preserve original financial history with attributable compensating records. Cross-tenant access and unauthorized operations fail closed.
- Tests must cover rounding boundaries, revisions, returns, concurrency, replay, reversal and isolation. SQL tests require fresh guarded databases and verified live sessions in a separately approved implementation story.

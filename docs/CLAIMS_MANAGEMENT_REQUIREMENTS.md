# AC-008A — Insurance Claims Management requirements

**Design proposal pending owner approval.** All new rules, permissions, routes and data structures in this story are proposals. No claim workflow, insurer access or production release is approved by this document. See the [architecture](CLAIMS_MANAGEMENT_ARCHITECTURE.md) and [permission matrix](AUTHORIZATION_MATRIX.md#ac-008a-proposed-claims-permissions).

## Current boundary

The existing `Domain/Claims/Claim.cs` is a small domain class with customer ID, vehicle ID, positive claimed amount and a Submitted default. It has no tenant ownership, Repair Order or Estimate reference, currency, insurer, evidence, transition methods or concurrency protection. No Claims controller, repository, EF mapping or Angular workspace was found. Its enum values are not an approved lifecycle. Review reuse or replacement before persistence; do not expose this class as a tenant-safe aggregate.

Service Requests convert from CheckedIn to Converted into one Open Repair Order. Orders currently support conversion and reads only. Estimates are tenant-scoped per order, with sequential revisions, server pricing and recorded customer decisions. A customer-approved estimate is not an insurer approval, authorization to repair, a payment or an invoice. No insurer portal, insurer identity, integration, document store or claims permissions are currently implemented. Operational authentication remains gated for production.

## Proposed first-release workflow

1. A tenant employee opens an Open Repair Order. A Claims Officer or Workshop Manager with the proposed grant checks the order and an existing submitted or approved estimate revision. Create a claim draft with an incident summary, insurer name/reference and policy reference if required. A draft is internal and sends nothing externally.
2. Assign a tenant-scoped claim number on creation. Show the source order and exact estimate revision, currency and amount as a frozen reference. Keep insurer reference separate from the internal number. A customer or vehicle may have multiple incidents; flag possible duplicates for review, never merge automatically.
3. Record independently verified customer consent and permitted disclosure scope before recording manual submission to an insurer. An authorized employee records submission channel, time and controlled evidence reference. No documents or data are sent by the application in this release.
4. Record an insurer decision against that submission and revision, with controlled evidence reference, decision time, authorized amount and reason where applicable. Distinguish the insurer's decision from the staff member recording it. Do not treat a decision as payment or customer consent.
5. Close with a reason after a terminal outcome. Correct a draft in place with version checks. Proposed post-submission corrections use a new submission snapshot and audit trail, with previous decisions retained. Reopening requires a manager grant and reason; whether it is permitted and which states can reopen need owner approval.

The proposed initial workflow assumes one active claim per order and insurer incident reference where available, with explicit duplicate review. Exact uniqueness and multiple-insurer handling require owner approval before schema design. A claim is never created automatically from an order or estimate.

## Decision register

Every row is **recommended, pending owner approval**.

| Topic | Proposal and rationale | Owner question / risk |
|---|---|---|
| Eligibility | Require an Open same-tenant order and a specific submitted or approved estimate revision. This provides a traceable priced basis without implying consent. | Are unpriced incidents or closed orders eligible? Must the estimate be customer-approved before disclosure? |
| Actors | Claims Officer drafts and records insurer responses; Workshop Manager reviews, closes and reopens. Administrator manages grants but receives no claims access by default. | Who can approve internal submissions, what limits or separation of duties apply, and is admin access needed? |
| Number | Separate tenant counter, CL- plus at least eight digits, never reset or reuse; gaps acceptable. | Confirm format and business numbering expectations. |
| Lifecycle | Draft → Submitted → UnderReview → Approved, PartiallyApproved or Rejected → Closed. Proposed correction creates a new immutable submission; no silent edits. | Are partial decisions, disputes, withdrawals and reopening needed in the first release? What counts as final? |
| Incident | Capture incident date, short factual description, insurer and optional external claim reference, policy reference, adjuster reference and deductible with currency when needed. Minimize personal data. | Define mandatory fields, collection basis, policy confidentiality and adjuster contact handling. |
| Consent | Staff record independently verified disclosure consent, method, UTC time, scope, exact revision and controlled evidence reference. No evidence documents in ordinary fields. | Who verifies identity and authority, how is consent withdrawn, and what disclosures are lawful? |
| Amounts | Snapshot the estimate revision and server totals. Record requested and insurer-approved amounts separately in the same currency, with explicit deductible treatment. Never derive payment or invoice balances. | Define covered components, taxes, deductible allocation, rounding and approval ceilings. |
| Supplements | A changed estimate requires a new submission snapshot and fresh consent where needed. Preserve prior decisions; no automatic transfer of approval. | Are additive supplements or disputes separate claims? Define work authorization after partial decisions. |
| Documents | Initially store controlled references only. Defer uploads until scanning, access, encryption and retention controls are approved. | Required document types, size limits, malware process, storage region and deletion obligations remain open. |
| Retention | No user hard delete. Preserve history and references until an approved retention and erasure process exists. | Legal retention periods, legal holds, privacy rights and destruction of external evidence need jurisdiction-specific review. |
| Notifications | Show status in the workspace; no external messaging initially. | Approve channels, recipients, disclosure scope and delivery evidence. |
| Integration | Manual insurer communication only. No portal or automated insurer exchange. | Insurer identity, contracts, APIs, credentials, consent and data transfer rules require separate approval. |

## Proposed validation and failures

Require valid same-tenant references and current versions, bounded text and explicit currency with decimal amounts. Require a reason for rejection, closure, correction or reopening. Validate incident dates against an agreed policy; do not invent jurisdiction rules. Reject unsupported transitions, stale decisions, missing disclosure evidence and amounts outside the approved snapshot or policy. Never accept client actor, tenant, computed totals or audit timestamps as authority.

Use structured 400 for invalid fields or antiforgery, 401 for missing session, 403 for denied action, identical 404 for missing and foreign IDs after authorization, and 409 for stale versions, duplicate keys with different payloads or invalid transitions. Unexpected failures return sanitized 500 Problem Details. Missing required policy should fail closed with a safe configuration error. Failed operations leave no partial records. A lost response requires an idempotent retry or authorized refresh.

## Proposed acceptance criteria

- Authorized staff can create a same-tenant draft against an eligible order and exact estimate revision; concurrent retries produce one result and one audit trail.
- Unauthorized roles cannot view, search, mutate or retrieve evidence. Foreign IDs and counts do not reveal another tenant.
- Submission requires scoped consent evidence; decisions bind to the submitted revision and preserve prior amounts and history. An estimate change never silently changes a claim.
- Version and state checks reject stale or conflicting actions. Number allocation, state, event and replay persist atomically.
- No claim action changes the Repair Order, customer consent, inventory, invoices or payments. Retained references prevent unsafe parent deletion.
- The workspace displays authorized actions, status, references, amounts and history, preserves input on failure and clears state on identity change.
- Document uploads, external integrations and release remain blocked until owner decisions and security/privacy validation are complete.

## Delivery sequence

AC-008B would implement approved backend contracts, additive persistence and guarded SQL tests. AC-008C would add the authenticated Angular workspace. AC-008D would add dedicated regression and security tests. Each depends on explicit approval of unresolved rules; no implementation, migration or deployment is part of AC-008A.

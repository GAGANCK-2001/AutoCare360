# AC-008A — Insurance Claims Management requirements

**First-release project workflow approved for AC-008B.** Legal and operational decisions remain open. See the [decision brief](CLAIMS_DECISION_BRIEF.md), [architecture](CLAIMS_MANAGEMENT_ARCHITECTURE.md) and [permission matrix](AUTHORIZATION_MATRIX.md#ac-008a-proposed-claims-permissions). See the [implementation](CLAIMS_IMPLEMENTATION.md) for delivered scope.

## Current boundary

`Domain/Claims/Claim.cs` is a minimal class with customer ID, vehicle ID, positive claimed amount and a Submitted default. It has no tenant ownership, order or estimate reference, currency, insurer, evidence, transitions or concurrency protection. The legacy class remains unmapped. AC-008B adds a separate Claims controller, repository and EF mapping. Angular Claims remains deferred. Its enum is not an approved lifecycle. Review its evolution and inventory any legacy data before persistence.

Service Requests convert from CheckedIn to Converted into an Open Repair Order. Orders currently support conversion and reads only. Estimates are tenant-scoped per order, with sequential revisions, server pricing and recorded customer decisions. Customer approval is not insurer approval, permission to repair, payment or an invoice. Operational authentication remains gated for production.

## First-release workflow

1. A Claims Officer or Workshop Manager manually creates one draft for an Open same-tenant order and its current Approved estimate revision. Derive customer and vehicle from the order. Capture a factual incident summary and date, insurer reference and only necessary policy information.
2. Staff independently verify customer disclosure consent outside the app. Record recipient, scope, method, verified UTC time and controlled evidence reference for the exact revision. Submit records the disclosure event; the app sends nothing.
3. A Workshop Manager other than the submitter records internal review. An authorized employee records a verified insurer response against the submitted revision. Full approval or rejection is proposed. Rejection requires a reason. Partial outcomes and disputes remain outside the first release.
4. Close a decided claim with a reason. A correction or supplement before closure creates a replacement submission with a current Approved revision and fresh consent. Preserve prior decisions and require review again. Closed claims remain read-only; reopening is deferred.
5. Show history and separate requested and insurer-decided amounts. No action changes order execution, customer consent, inventory, billing or payments.

## Decision register

| Topic | Approved project default | Unresolved |
|---|---|---|
| Eligibility and multiplicity | One claim per Open order, including closed claims; require current Approved estimate revision. | Unpriced incidents, multiple insurers and split claims. |
| Roles | Claims Officer and Workshop Manager manage drafts and submissions; manager independently reviews and closes; both record verified responses. | Assignment limits, independent review and monetary limits. |
| Amounts | Snapshot server totals and currency; full approval matches requested total. No payment calculation. | Partial approvals, taxes, deductible allocation and disputes. Do not misrepresent partial responses. |
| Number and states | CL- plus at least eight digits per tenant, no reuse; gaps allowed. Draft → Submitted → UnderReview → Approved or Rejected → Closed. | Business numbering and any reopening policy. |
| Consent and amendments | Record verified disclosure scope, recipient, revision and evidence reference. Replacement submissions need fresh consent and review. | Identity verification, withdrawal and work already authorized. |
| Documents | Controlled reference only, maximum 100 restricted ASCII characters. No file transfer. | File types, size limits, scanning, storage and access policy before uploads. |
| Retention | No user hard delete. Restricted history and operator-led disposition after approved review. | Legal periods, holds, erasure, backups and external evidence disposal. |
| Communications | Manual external communication; in-app status only. | Insurer contracts, portals, notifications and delivery evidence. |

The [brief](CLAIMS_DECISION_BRIEF.md) explains rationale, design impact and risks for each decision. These project defaults do not establish legal or insurer requirements.

## Validation and acceptance proposals

- Enforce same-tenant order and revision relationships, current versions and permission checks inside writes. Missing and foreign IDs yield the same 404 after authorization.
- Atomically allocate the number, persist the claim, audit event and replay. Matching retries within 24 hours return the original result; mismatched keys or stale transitions return 409.
- Reject missing consent, invalid references, unsupported states and incomplete decisions with structured 400. Return 401/403 for session/permission failures and sanitized 500 for unexpected errors.
- Preserve submitted snapshots and decisions. Never silently change a claim after an estimate revision. Do not grant external access or expose evidence content.
- Preserve form input on recoverable errors and clear workspace data on identity changes. Test tenant isolation, concurrent transitions, replay and rollback before release.

## Delivery sequence

AC-008B would implement only an approved backend and additive persistence with guarded SQL validation. AC-008C would add the authenticated Angular workspace. AC-008D would add dedicated regression and security tests. Production access, uploads, legal retention and integrations require separate approval.

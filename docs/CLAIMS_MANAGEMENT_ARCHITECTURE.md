# AC-008A — Insurance Claims Management architecture

**Proposal pending owner approval.** Read the [requirements](CLAIMS_MANAGEMENT_REQUIREMENTS.md) and [authorization matrix](AUTHORIZATION_MATRIX.md#ac-008a-proposed-claims-permissions). Nothing in this document enables an endpoint, grant, migration or external integration.

## Existing architecture

The modular monolith separates Domain, Application, Infrastructure and API; Angular uses typed services and cookie sessions with antiforgery. The server derives tenant and actor from the verified session. Named policies protect reads and writes recheck the session and permission inside the protected transaction. See [tenant isolation](AUTHORIZATION_AND_TENANT_ISOLATION.md) and [sessions](AUTHENTICATION_SESSIONS.md).

Repair Orders have a restricted source request, customer and vehicle relationship and Open status. Conversion is the only order creation route. Estimates have one aggregate per order, sequential revisions, row versions, tenant numbering and replay records. Submitted price snapshots retain currency, policy, line inputs and totals. The current Estimate API supports staff-recorded customer decisions; these are not insurer decisions. See [orders](REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md), [estimates](ESTIMATE_IMPLEMENTATION.md) and [requests](SERVICE_REQUEST_IMPLEMENTATION.md).

The existing `Domain/Claims/Claim.cs` is a minimal, unscoped class. No Claims persistence mapping or operational API was found. Its Submitted default and simple status enum must not be treated as approved transitions. Review its evolution and any data inventory before an additive migration; do not infer ownership or backfill unknown records.

## Proposed relationships

```mermaid
erDiagram
    TENANT ||--o{ REPAIR_ORDER : owns
    REPAIR_ORDER ||--o| ESTIMATE : references
    ESTIMATE ||--|{ ESTIMATE_REVISION : versions
    REPAIR_ORDER ||--o{ CLAIM : scopes
    ESTIMATE_REVISION ||--o{ CLAIM_SUBMISSION : snapshots
    CLAIM ||--|{ CLAIM_SUBMISSION : versions
    CLAIM_SUBMISSION ||--o{ CLAIM_DECISION : records
    CLAIM ||--o{ CLAIM_EVENT : audits
    CLAIM ||--o{ CLAIM_DOCUMENT_REFERENCE : references
```

These are conceptual relationships. Current estimates are unique per order. Multiple claims or submissions require the separate decisions in the requirements. A proposed Claim holds TenantId, Id, numeric sequence, RepairOrderId, state, row version and server timestamps. Derive customer and vehicle from the order. Store incident fields, insurer/policy references and adjuster details only as approved and necessary. A submission holds its exact estimate and revision IDs, immutable price snapshot or immutable revision reference, currency, requested amount and consent metadata. Decisions reference the submission, actor, UTC time, approved amount, outcome, reason and controlled evidence reference. Events append action, actor, time, version and changed field names without sensitive field values. Avoid storing secrets or evidence documents in logs.

Use tenant-consistent restricted composite foreign keys for order, estimate, revision, employee, submission, decision and document references. Enforce that the estimate belongs to the same order and revision to that estimate. If customer/vehicle IDs are stored, enforce the same order pairing. Unique tenant/number, tenant/claim/sequence and tenant/actor/replay-key constraints are required. A proposed active-claim uniqueness rule needs owner agreement before a filtered index is designed. Never assign legacy ownership automatically. Prevent deletion of referenced parents through restricted relationships. No user hard-delete endpoint.

## Proposed lifecycle

```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> Submitted
    Submitted --> UnderReview
    UnderReview --> Approved
    UnderReview --> PartiallyApproved
    UnderReview --> Rejected
    Approved --> Closed
    PartiallyApproved --> Closed
    Rejected --> Closed
    Closed --> UnderReview: proposed reopen with reason
```

All transitions are proposals. A correction or supplement creates a new immutable submission under the same claim only if approved by the owner. Preserve old decisions and consent; require revalidation and fresh consent for the new disclosure. Define whether a partial decision can be superseded and how disputes are tracked before implementation. No state changes order execution, customer approval, billing or payment.

## Proposed HTTP contract

Routes and permissions below require approval. Use the existing same-origin authenticated cookie, antiforgery on mutations, named policies and Problem Details. Tenant and actor never come from the request body.

| Method | Route | Proposed permission | Result |
|---|---|---|---|
| POST | /api/v1/repair-orders/{id}/claims | claims.create | 201 with Location and draft; Idempotency-Key |
| GET | /api/v1/claims?pageNumber=1&pageSize=10 | claims.read | 200 scoped page |
| GET | /api/v1/claims/{id} | claims.read | 200 detail and permitted history |
| PUT | /api/v1/claims/{id}/draft | claims.write | 200 draft with new version |
| POST | /api/v1/claims/{id}/submit | claims.submit | 200 frozen submission |
| POST | /api/v1/claims/{id}/review | claims.review | 200 UnderReview |
| POST | /api/v1/claims/{id}/decisions | claims.decide | 200 recorded insurer outcome |
| POST | /api/v1/claims/{id}/submissions | claims.write | 201 replacement submission; Idempotency-Key |
| POST | /api/v1/claims/{id}/close | claims.close | 200 closed with reason |
| POST | /api/v1/claims/{id}/reopen | claims.reopen | 200 reopened with reason |

Create proposes estimate revision ID, incident date/summary, insurer name and policy reference; optional fields await approval. Draft updates contain version and editable fields. Submit includes version and controlled consent evidence. Decisions include version, submission ID, outcome, amount, currency, evidence reference and reason. Close/reopen include version and reason. Do not accept authoritative totals. Define exact DTOs, allowable fields, pagination bounds, filters and evidence visibility during AC-008B review. No delete, document upload, insurer-facing or payment routes proposed for the first release.

Return 400 for invalid input or CSRF, 401 for no session, 403 for missing permission, 404 for missing or foreign resources after authorization, 409 for stale state/version or key mismatch, and sanitized 500 for unexpected failures. Use generic messages and correlation IDs; do not leak SQL, policy numbers, evidence, or foreign existence.

## Persistence and concurrency

Keep EF and SQL-specific exception translation inside Infrastructure. Application owns commands, DTOs and repository interfaces. Domain owns state transitions and amount invariants. API owns binding, authorization, CSRF and safe errors. Scope SQL reads, counts and writes to the authenticated tenant. Recheck session, grant, order eligibility, revision ownership and consent inside the existing protected write boundary. Never trust a query parameter as tenant authority.

Use a separate tenant counter under a transaction-owned lock, unique tenant/number and no MAX plus one. Gaps are acceptable. Propose a 24-hour replay keyed by tenant, actor and opaque Idempotency-Key with canonical payload fingerprint and result reference. A matching authorized retry returns the prior result; mismatched payload conflicts. Beyond the replay window check existing claims and permanent uniqueness rules before retrying. Allocate, save the claim, append history and store replay in one transaction. Row versions and exact submission checks protect transitions. Concurrent decision versus correction must allow only one to commit; roll back on failure and translate only recognized conflicts.

Migration design must inspect the unused legacy class and any actual database mappings before introducing new tables. No existing records are assigned tenants automatically. Back up and reconcile before any future downgrade; dropping claim snapshots, decisions and audit records is not lossless. Do not apply migrations in AC-008A.

## Consent, documents and privacy

Record a controlled reference, evidence method, verified UTC time, actor, scope and exact revision for independently verified disclosure. Staff recording is not customer authentication. Limit access to minimum necessary fields and verify consent before any external disclosure. No automatic sharing, insurer integration or customer/insurer login is proposed.

Initially keep only controlled document references, with classification and access checks; never accept arbitrary file paths or URLs. Before uploads, approve allowed types and size limits, content inspection, quarantine and malware scanning, encrypted transport and storage, key management, authorized download and access auditing. Never serve unscanned files or expose public URLs. Define retention, legal holds, erasure and evidence destruction with the owner and appropriate legal/privacy advisers. No legal compliance is asserted.

## Angular workflow

Add permission-aware Claims navigation and an order entry point only after approval. Use typed relative API calls, CSRF bootstrap, version and stable retry keys. Show the linked revision, status, amounts and authorized history. Provide draft, submission, decision and closure forms only for permitted states. Explain conflicts and preserve input; refresh explicitly. Cancel pending requests and clear data on identity change. Use accessible forms, focus management and responsive tables. Server enforcement remains authoritative.

## Validation and delivery

Test tenant isolation on list, detail, writes and document references; test foreign IDs, role denial, CSRF, numbering, replay, concurrent decisions, rollback and immutable snapshots. Use synthetic browser fixtures with blocked unexpected traffic. Opt-in SQL tests must verify a fresh catalog, exact instance and live API SQL session before writes. Keep normal CI database-independent. Implement backend, Angular and dedicated regression suites in separate approved stories. External notifications, uploads, insurer portals, payment and billing require separate security and owner review.

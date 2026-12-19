# AC-008A — Insurance Claims Management architecture

**AC-008A design baseline approved for AC-008B.** See the [implementation](CLAIMS_IMPLEMENTATION.md) for actual routes and persistence. No external integrations are enabled. See the [decision brief](CLAIMS_DECISION_BRIEF.md), [requirements](CLAIMS_MANAGEMENT_REQUIREMENTS.md) and [authorization matrix](AUTHORIZATION_MATRIX.md#ac-008a-proposed-claims-permissions).

## Existing boundaries

The modular monolith separates Domain, Application, Infrastructure and API. Angular uses typed services and cookie sessions with antiforgery. The server derives tenant and actor from the verified session. Named policies protect reads and writes recheck session and permission inside a protected transaction. See [tenant isolation](AUTHORIZATION_AND_TENANT_ISOLATION.md), [sessions](AUTHENTICATION_SESSIONS.md), [orders](REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md) and [estimates](ESTIMATE_IMPLEMENTATION.md).

Repair Orders have restricted source, customer and vehicle references and Open status. Estimates are unique per order and have sequential revisions, row versions, tenant numbering and replay records. Customer approval of an estimate is distinct from insurer approval. The legacy `Domain/Claims/Claim.cs` is unscoped and remains unmapped. AC-008B adds a separate tenant-scoped InsuranceClaim and operational API. No legacy ownership is inferred.

## Relationship design

```mermaid
erDiagram
    TENANT ||--o{ REPAIR_ORDER : owns
    REPAIR_ORDER ||--o| ESTIMATE : has
    ESTIMATE ||--|{ ESTIMATE_REVISION : versions
    REPAIR_ORDER ||--o| CLAIM : has
    CLAIM ||--o{ CLAIM_SUBMISSION : versions
    ESTIMATE_REVISION ||--o{ CLAIM_SUBMISSION : snapshots
    CLAIM_SUBMISSION ||--o{ CLAIM_DECISION : records
    CLAIM ||--o{ CLAIM_EVENT : audits
    CLAIM ||--o{ CLAIM_EVIDENCE_REFERENCE : references
```

Claim holds tenant, order, numeric sequence, status, version and server timestamps. Derive customer and vehicle from the order. Store minimal incident and insurer references. A submission holds the exact estimate/revision, immutable amount and currency snapshot, disclosure scope, recipient and controlled consent reference. Decisions link the submission and record outcome, amount, currency, controlled insurer evidence, reason, server actor and UTC time. Events contain action, actor, time and changed field names without sensitive values. Do not accept client totals or audit actors.

Use restricted composite tenant foreign keys for order, estimate, revision, actor, submission and evidence. Enforce that the estimate belongs to the same order and the revision to that estimate. Unique tenant/order and tenant/number keys enforce one claim per order. Use unique tenant/claim/sequence and tenant/actor/replay-key constraints. No automatic legacy backfill or hard deletion.

## Lifecycle design

```mermaid
stateDiagram-v2
    [*] --> Draft
    Draft --> Submitted
    Submitted --> UnderReview: independent manager review
    UnderReview --> Approved: verified full response
    UnderReview --> Rejected: verified rejection
    Approved --> Closed
    Rejected --> Closed
    Submitted --> Submitted: replacement submission
    UnderReview --> Submitted: replacement submission
    Approved --> Submitted: replacement submission
    Rejected --> Submitted: replacement submission
```

A replacement requires a current approved estimate revision, fresh consent and a new review. Preserve previous submissions and decisions. Closed is terminal. Partial outcomes, disputes, reopening and deductible allocation are deferred pending owner decisions. Do not convert an unsupported insurer response into approval.

## HTTP contract design

| Method | Route | Proposed permission | Result |
|---|---|---|---|
| GET | /api/v1/claims/eligible-orders | claims.create | Minimal scoped order and approved revision lookup |
| POST | /api/v1/repair-orders/{id}/claims | claims.create | 201 draft and Location, Idempotency-Key |
| GET | /api/v1/claims?pageNumber=1&pageSize=10 | claims.read | 200 scoped page |
| GET | /api/v1/claims/{id} | claims.read | 200 detail and permitted history |
| PUT | /api/v1/claims/{id}/draft | claims.write | 200 updated draft |
| POST | /api/v1/claims/{id}/submit | claims.submit | 200 frozen submission |
| POST | /api/v1/claims/{id}/review | claims.review | 200 UnderReview |
| POST | /api/v1/claims/{id}/decisions | claims.decide | 200 recorded outcome |
| POST | /api/v1/claims/{id}/submissions | claims.amend | 201 replacement submission, Idempotency-Key |
| POST | /api/v1/claims/{id}/close | claims.close | 200 Closed |

Create takes revision ID and bounded incident/insurer fields. Mutations of existing claims take the current version. Submit and replacement require controlled consent evidence for the exact revision and recipient. Decision includes submission ID, outcome, evidence reference and reason for rejection. Currency and amount are derived from the submission. Close requires a reason. No reopen, delete, upload, download, insurer or payment routes are proposed for this release. See the implementation guide for actual DTOs and lookup behavior.

Return structured 400 for validation or CSRF, 401 for missing session, 403 for missing permission, identical 404 for missing or foreign resources after authorization, 409 for stale versions, invalid transitions or mismatched keys, and sanitized 500 for unexpected failures. Do not expose SQL, policy references, evidence or foreign existence.

## Persistence and security

Scope reads, counts and writes to the session tenant. The minimal eligible-order lookup requires claims.create and must not grant general order or estimate access. Recheck session, permission, order eligibility, revision ownership, consent metadata and independent reviewer inside the write transaction. The application cannot verify the underlying consent by itself.

Use a separate locked tenant counter with unique numbers. Store a canonical fingerprint and result for 24 hours keyed by tenant, actor and idempotency key. Replay only after authorization. Commit number allocation, claim, submission, event and replay together. Row versions protect transitions and SQL uniqueness arbitrates races. Roll back failures and translate only recognized conflicts. Keep EF types and SQL exception handling in Infrastructure.

Controlled evidence references are at most 100 ASCII letters/digits or hyphen, underscore or dot. Restrict access by tenant and claim, classify references, and audit access without logging their values. No file bytes or external URLs. Future uploads require approved file types and byte limits, content inspection, quarantine, malware scanning, encrypted transport and storage, managed keys and authorized retrieval. Retention, legal holds, erasure, backups and external evidence disposal require owner and legal/privacy review. No compliance determination is made.

## Angular and validation

Use permission-aware navigation, typed relative calls, CSRF bootstrap, version tokens and stable retry keys. Show exact revisions, status and history. Preserve inputs on error, refresh explicitly after conflicts, cancel requests and clear state on identity change. Use accessible responsive forms. Test permission denial, cross-tenant reads and writes, evidence, replay, concurrency and rollback with synthetic fixtures. Guard opt-in SQL against fresh catalogs and live API sessions; normal CI remains database-independent. Separate backend, UI and regression stories require approval.

# AC-008B — Claims API and persistence

The approved first-release project workflow is implemented for authenticated tenant staff. This is not legal approval or a statement of regulatory compliance. Production employee access remains gated. See the [decision brief](CLAIMS_DECISION_BRIEF.md), [requirements](CLAIMS_MANAGEMENT_REQUIREMENTS.md), [architecture](CLAIMS_MANAGEMENT_ARCHITECTURE.md) and [authorization matrix](AUTHORIZATION_MATRIX.md).

## Contract

All routes are under `/api/v1`. Session identity supplies tenant and actor. Mutations require the existing antiforgery cookie/header and a current base64 row version except creation. Create and replacement require a 16–128 character URL-safe `Idempotency-Key`. Retry the identical request with the same key within 24 hours. Replays are scoped to tenant and actor and reauthorized.

| Method | Route | Permission | Body |
|---|---|---|---|
| GET | /claims/eligible-orders?pageNumber=1&pageSize=10 | claims.create | none |
| POST | /repair-orders/{id}/claims | claims.create | revisionId, summary, incidentDate, insurer |
| GET | /claims?pageNumber=1&pageSize=10 | claims.read | none |
| GET | /claims/{id} | claims.read | none |
| GET | /claims/{id}/approved-revision | claims.amend | none |
| PUT | /claims/{id}/draft | claims.write | version, intake (same fields as create) |
| POST | /claims/{id}/submit | claims.submit | version, revisionId, consent |
| POST | /claims/{id}/submissions | claims.amend | version, revisionId, consent |
| POST | /claims/{id}/review | claims.review | version |
| POST | /claims/{id}/decisions | claims.decide | version, submissionId, outcome, evidenceReference, reason |
| POST | /claims/{id}/close | claims.close | version, reason |

Create returns 201 and Location, replacement 201, other writes 200. List returns items, pageNumber, pageSize, totalCount and totalPages. Eligible lookup returns a bounded array. Details include status, version, exact estimate/revision IDs, submissions, decisions and history. Consent contains recipient (matching insurer code), scope `Estimate`, revisionId, method (`InPerson`, `Phone` or `Written`), verifiedAtUtc and reference. References are 1–100 ASCII letters, digits, hyphens, underscores or dots, excluding dot-only path markers. Never supply URLs, file paths or documents. The employee records independently verified consent outside the app. The app does not verify identity or legal sufficiency. Decisions accept only `Approved` or `Rejected`; the server derives the full amount and currency from the submission, with zero for rejection. Rejection and closure require a reason. A different Workshop Manager reviews the submitter's work.

Validation returns 400 Problem Details, missing session 401, missing permission 403, missing or foreign resources 404, stale versions, duplicate orders, invalid transitions and mismatched keys 409. Unexpected errors return sanitized 500. No deletion, reopening, partial approval, disputes, uploads, external delivery, payments or portals are available.

## Persistence and safety

The tenant counter is serialized using a transaction-owned SQL application lock. Unique tenant/order and tenant/number indexes arbitrate duplicates. Composite foreign keys bind claims and submissions to the same tenant, order and exact revision. Row versions protect transitions. The protected write boundary rechecks the session and permission; the repository commits state, history, submissions and replay together. Replacements retain prior decisions and require fresh consent and review. No change is made to Repair Order execution or billing.

The additive migration creates six Claims tables and an alternate key on Estimates. The old unscoped domain Claim has no EF mapping; read-only inventory of the local development catalog found no Claims, Claim or InsuranceClaims tables visible. No ownership is inferred and no legacy rows are backfilled. Verify inventory and permissions in each target environment before deployment. Downgrade drops Claims tables, including evidence references, decisions, history and counters. It is destructive and cannot restore data or safe numbering by itself. Stop writes, preserve and reconcile a reviewed backup, and plan restoration before any production rollback. No migration was applied to development or retained databases.

## Validation

Run `dotnet test src/AutoCare360.sln -c Release` and `dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release`. After a Release build, opt in to SQL validation with `dotnet run --project tests/Integration/Claims/Claims.Validation.csproj -c Release -- --create-fresh`. The harness requires local SQLEXPRESS Windows authentication, creates a GUID-named catalog only after verifying absence, checks the live API SQL session and retains the database. It never resets or deletes a catalog. A failed run may leave a partial isolated catalog for inspection.

The SQL harness exercises actual HTTP, replay, independent review, decision races, replacement, persistence and rollback using synthetic data. Normal CI remains SQL independent. Existing Angular and browser suites are regression checks; the [Claims workspace](CLAIMS_WORKSPACE.md) uses intercepted synthetic responses for browser verification. Run `npm run test:ci`, `npm run test:e2e` and `npm run build` in `src/AutoCare360.Web`.

## Release gates and interview notes

Legal retention, privacy review, insurer obligations, operational identity and consent verification, evidence access procedures and production employee access remain open. No insurer exchange is implemented. A transaction-owned application lock serializes tenant claim numbering and replay; SQL unique keys and row versions remain final safeguards. Composite keys prevent a valid foreign ID from being attached to another tenant. The immutable submission records the exact approved estimate rather than a mutable total. `OperationalWriteBoundary` rechecks the current session and named permission inside the transaction. An independently reviewed insurer response is distinct from customer estimate approval.

AC-008D adds Claims domain, EF model, HTTP service, component and intercepted browser regressions. See the workspace guide for commands. The approved-revision lookup is restricted to the claim tenant and does not grant general Estimate access. No schema changes are required.

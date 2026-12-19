# AC-008C — Claims workspace

The authenticated [Claims workspace](/claims) uses the [Claims API](CLAIMS_IMPLEMENTATION.md). Navigation and actions follow server-provided permissions. Claims Officers and Workshop Managers can manage drafts and submissions; only a different Workshop Manager can review a submission. Managers close decided claims. Administrators receive no implicit Claims permissions. The server rechecks authorization and tenant scope on every write.

## Workflow

1. Open Claims and choose Create claim. Page through eligible Open orders. Each result identifies the current approved revision and server amount and currency.
2. Select an order, enter the incident date, summary and insurer reference, then save the draft. Retry an uncertain create with the same payload and key.
3. Open the claim to edit a draft or submit. Record independently verified consent for the named insurer and exact revision, including method, local verification time and controlled reference. The browser converts the time to UTC. Verification occurs outside the application.
4. A different manager records independent review. Authorized staff then record a full approval or rejection with controlled insurer evidence; rejection requires a reason. A manager can close with a reason.
5. A replacement before closure requires the current approved revision ID and fresh consent. Previous submissions and decisions remain visible. Refresh after a conflict and review the latest state before retrying.

The claim-scoped GET /api/v1/claims/{id}/approved-revision returns the current approved revision for the claim order to callers with claims.amend. Foreign, missing or ineligible claims return 404. The amendment form loads this lookup; the write still rechecks eligibility and version. Claims staff receive no general Estimate access. Draft editing also loads the current approved revision.

## Screenshots

Captured in loopback Chromium with synthetic intercepted responses. No real customer data or database was used.

![Create a claim](screenshots/ac-008c/01-create.png)

![Claim detail and history](screenshots/ac-008c/02-detail.png)

![Mobile layout](screenshots/ac-008c/03-mobile.png)

## Technical notes

`ClaimService` uses relative URLs and bootstraps antiforgery before mutations. Its requests stop on identity changes. The workspace cancels superseded reads and retains form values after errors. Create and replacement retries reuse a key while the payload is unchanged. Version tokens come from the last loaded server response; conflicts require a refresh. Actor and action timestamps come from the server.

For interviews, distinguish authentication from authorization. An Angular permission check controls presentation; the API enforces permissions and independent review inside the protected write boundary. A row version detects stale writes, while an idempotency key identifies a repeated create or replacement. An intercepted browser test verifies UI behavior against simulated responses and cannot establish SQL isolation or legal consent.

## Limits

No uploads, downloads, portals, external insurer delivery, notifications, partial decisions, disputes, reopening, payments or deletion. Legal retention, privacy review, insurer obligations, operational identity/consent verification and production employee access remain release gates. The UI records staff assertions and does not establish legal sufficiency. AC-008D adds dedicated regression coverage.

## AC-008D regression testing

Run dotnet test src/AutoCare360.sln -c Release. In src/AutoCare360.Web run npm run test:ci, npm run test:e2e and npm run build. Target browser tests with npm run test:e2e -- e2e/claims-workflows.spec.ts. Synthetic fixtures intercept API traffic and block unexpected destinations. SQL validation is opt-in using the guarded Claims harness in CLAIMS_IMPLEMENTATION.md; it creates a fresh catalog and retains it. Browser tests do not verify SQL constraints. The SQL suite exercises persistence, replay, races, rollback and tenant boundaries. The lookup grants minimal revision information through the claim, while the write remains authoritative.

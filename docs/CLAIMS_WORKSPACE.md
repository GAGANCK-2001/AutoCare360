# AC-008C — Claims workspace

The authenticated [Claims workspace](/claims) uses the [Claims API](CLAIMS_IMPLEMENTATION.md). Navigation and actions follow server-provided permissions. Claims Officers and Workshop Managers can manage drafts and submissions; only a different Workshop Manager can review a submission. Managers close decided claims. Administrators receive no implicit Claims permissions. The server rechecks authorization and tenant scope on every write.

## Workflow

1. Open Claims and choose Create claim. Page through eligible Open orders. Each result identifies the current approved revision and server amount and currency.
2. Select an order, enter the incident date, summary and insurer reference, then save the draft. Retry an uncertain create with the same payload and key.
3. Open the claim to edit a draft or submit. Record independently verified consent for the named insurer and exact revision, including method, local verification time and controlled reference. The browser converts the time to UTC. Verification occurs outside the application.
4. A different manager records independent review. Authorized staff then record a full approval or rejection with controlled insurer evidence; rejection requires a reason. A manager can close with a reason.
5. A replacement before closure requires the current approved revision ID and fresh consent. Previous submissions and decisions remain visible. Refresh after a conflict and review the latest state before retrying.

The API does not expose the current approved revision lookup for an order that already has a claim. For a replacement or draft revision change, obtain the approved revision ID through an authorized workflow. Claims staff do not receive general Estimate access. The API validates the exact revision and tenant. Draft amounts are visible in the eligible-order picker and submitted amounts in claim history.

## Screenshots

Captured in loopback Chromium with synthetic intercepted responses. No real customer data or database was used.

![Create a claim](screenshots/ac-008c/01-create.png)

![Claim detail and history](screenshots/ac-008c/02-detail.png)

![Mobile layout](screenshots/ac-008c/03-mobile.png)

## Technical notes

`ClaimService` uses relative URLs and bootstraps antiforgery before mutations. Its requests stop on identity changes. The workspace cancels superseded reads and retains form values after errors. Create and replacement retries reuse a key while the payload is unchanged. Version tokens come from the last loaded server response; conflicts require a refresh. Actor and action timestamps come from the server.

For interviews, distinguish authentication from authorization. An Angular permission check controls presentation; the API enforces permissions and independent review inside the protected write boundary. A row version detects stale writes, while an idempotency key identifies a repeated create or replacement. An intercepted browser test verifies UI behavior against simulated responses and cannot establish SQL isolation or legal consent.

## Limits

No uploads, downloads, portals, external insurer delivery, notifications, partial decisions, disputes, reopening, payments or deletion. Legal retention, privacy review, insurer obligations, operational identity/consent verification and production employee access remain release gates. The UI records staff assertions and does not establish legal sufficiency. Dedicated Claims regression expansion is deferred to AC-008D.

# Super Administrator work-in-progress checkpoint

This feature branch is incomplete. `PlatformIdentity:LocalWorkspaceEnabled`
remains false by default. Do not enable it for normal use, merge or deploy this
checkpoint. The final authenticated normal-host SQL/Keycloak browser flow has
not passed. No normal application migration or synthetic Keycloak access grant
was applied as part of this checkpoint.

Implemented UI: selected-garage lists/details, customer and vehicle CRUD,
vehicle service history, service-request creation/scheduling/check-in/cancel/
conversion, inventory part/receipt/reservation/release/adjustment/approval,
estimate creation/draft/revision editing and submission/decision/cancellation.
The UI changes remain separate from the currently served employee assets.

Remaining forms, each requiring HTTP and browser validation:
- Claim forms cover intake/draft, disclosure consent, submission/amendment,
  review, decision and closure. The isolated approved-revision SQL/audit and
  cross-garage tests and synthetic browser journey passed. Authenticated
  normal-host claim validation remains outstanding.
- Work initialization, technician assignment, customer authorization/revocation,
  execution transitions, tasks, records/corrections, stock issue/return/release,
  completion request, inspection and closure/cancellation.
- Billing readiness selection, invoice draft/refresh/issue, payment and reversal
  forms now have Angular contract coverage. The new invoice payment lookup
  (audit code 431) still needs isolated SQL and browser validation.
- Delivery readiness selection, preparation/scheduling, handover completion and
  cancellation.

Then integrate served assets and validate normal-host composition, SQL sessions,
assignment authorization, antiforgery, expected-garage headers, cross-tab writes,
revocation, replay, rollback and the complete real-Keycloak operational journey.
Recheck backup freshness, migration data preconditions, writer/lock state and
recovery immediately before any authorized database upgrade or grant. Both exact
intended local targets and the previously confirmed identity still need final
verification. The two legacy customers remain unassigned; no ownership mapping
has been established.

Validation at this checkpoint: 603 database-independent .NET tests, 266 Angular
tests and the synthetic garage-selection browser test passed. An isolated Angular
production build passed with an initial-bundle budget warning. Earlier isolated
TestServer/SQL stale-tab and rollback runs and real-Keycloak authentication tests
are documented in PLATFORM_SUPERADMIN_ACTOR_DESIGN.md. These are narrower than
the final normal-host end-to-end acceptance gate.

Build synthetic browser assets without overwriting the employee output:

    cd src/AutoCare360.Web
    npm run build -- --output-path=../../artifacts/platform-workspace-build
    cd ../..
    node tests/Integration/AngularAuth/platform-selection-browser.cjs

`artifacts/`, local setup, credentials and the pre-existing angular.json analytics
change are intentionally excluded from this checkpoint.

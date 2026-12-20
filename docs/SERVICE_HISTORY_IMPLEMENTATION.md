# AC-013B — Service History implementation

## Contract

`GET /api/v1/vehicles/{id}/service-history?pageNumber=1&pageSize=10` requires an active employee session and `service-history.read`. The project grant is Workshop Manager only. It does not grant access to the referenced source modules. Source routes independently authorize and scope every request.

The response contains `items`, `pageNumber`, `pageSize` and `totalCount`. Each item contains only `deliveryId`, `completedAtUtc`, `orderId`, `executionId`, `estimateId`, `revisionId` and `invoiceId`. Missing and foreign vehicles return the same 404. Invalid paging returns 400; absent sessions and grants return 401 and 403 respectively. Read conflicts return 409, unavailable SQL sources 503, and unexpected errors are sanitized.

## Projection and consistency

The Infrastructure reader joins existing tenant-owned records without tracking or a new aggregate. A Completed delivery anchors each row. It checks the Open order and same-tenant vehicle/customer relationship, Closed execution, current authorization and exact approved/accepted revision, independent inspection sequence, matching issued invoice snapshot and zero outstanding balance. Pending claims exclude the visit. Payment allocations and reversals recorded by handover must reconcile to the invoice total. No claim decision is treated as settlement. The query never returns amounts, payment methods or references, recipient evidence, employee IDs, notes, contact details or audit records.

Count and page use the same SQL eligibility expression and order by completion UTC descending then delivery ID descending. A sentinel preserves the count for empty pages. Offset arithmetic uses 64-bit integers. Page size is 1–100. No shared cache is used. Source records remain authoritative. A changed current revision or inconsistent source excludes the row. No settled indicator is returned separately.

The reader checks the database's actual read-committed snapshot setting. With RCSI enabled, the single projection statement sees one committed snapshot. Otherwise it uses a read-only serializable transaction with shared range locks, which can cause contention. Deadlocks are retried once, then reported as a safe conflict. SQL failures return an unavailable response. The vehicle lookup is scoped before the projection. No database settings are changed.

## Validation

Run `dotnet test src/AutoCare360.sln -c Release` and `dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release`. The opt-in SQL harness is `dotnet run --project tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release -- --create-fresh`. It creates a unique local SQL Express catalog only after verifying the instance and absence of the catalog, checks the live API SQL session before migrations and synthetic writes, and retains the catalog. It exercises a full synthetic visit, minimal fields, authorization, foreign/missing IDs, paging and empty history. CI remains database-independent.

There is no migration, index, materialized view, export, detail endpoint or portal. Query plans and production volume need measurement before adding indexes. Read-committed snapshot availability and serializable contention require deployment review. Separate source permissions remain mandatory for navigation.

## Release gates and interview notes

Ownership transfer, disclosure, privacy, retention, legal erasure, jurisdiction-specific obligations and access auditing require owner and production review. No legal compliance is asserted. A source ID is a reference, not an authorization token. A single eligibility query keeps count and page consistent; a transaction protects the vehicle lookup and read. Parameterized SQL keeps tenant and vehicle values separate from query text.

## AC-013C workspace

Open Service history as a Workshop Manager with `service-history.read`. Vehicle lookup also requires `vehicles.read`. The picker browses the existing paginated vehicle list and filters registration numbers on the current page locally. It never sends customer names or contact information as search terms. The existing vehicle search includes customer names, so a registration-only server search is not available without a separate API change. Browse subsequent vehicle pages to find other registrations.

Select a vehicle to read the newest-first timeline. Page size choices are 10, 25, 50 and 100. The timeline shows only the seven API fields. Delivery, order, estimate and invoice links appear only with their respective read grants; the destination independently authorizes access. Execution and revision IDs are displayed without links because those workspaces do not expose a matching direct-detail route. Conflicts and unavailable sources require a deliberate fresh read. Switching vehicles cancels the previous request and clears its result; identity changes clear the workspace.

Run `npm run test:ci` and `npm run test:e2e` from `src/AutoCare360.Web`. Targeted tests are `history.service.spec.ts`, `history-workspace.component.spec.ts` and `e2e/history-workspace.spec.ts`. Browser tests use intercepted synthetic responses, not SQL or the actual API. Chromium is the only browser covered. The guarded AC-013B SQL evidence remains the persistence validation.

Ownership transfer, privacy, disclosure, access auditing, retention, legal erasure and jurisdiction-specific requirements remain production review gates.

## AC-013D regression coverage

Run `dotnet test src/AutoCare360.sln -c Release`, `npm run test:ci` and `npm run test:e2e` (the npm commands from `src/AutoCare360.Web`). For focused runs use `dotnet test tests/AutoCare360.Domain.Tests -c Release --filter FullyQualifiedName~History`, `npm run test:ci -- --include src/app/service-history/*.spec.ts` and `npm run test:e2e -- history-workspace.spec.ts`.

HTTP tests exercise the real authorization and Problem Details pipeline with a fake reader. Angular and Chromium tests use synthetic responses, including unexpected private fields, delayed requests, source permissions and safe retries. Browser requests are intercepted and off-origin requests blocked. Registration filtering covers only the currently loaded authorized vehicle page, not all vehicles.

The guarded SQL harness covers a real finalized visit, missing/foreign vehicles, invalid and large paging, exact source bindings, invalid inspection and approval events, payment mismatch and a pending claim. It can be compiled without connecting using `dotnet build tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release`. Run it only with the fresh-catalog procedure above. SQL execution is opt-in. CI does not reproduce SQL Server deadlocks or query-plan behavior; the reader's retry path still requires operational validation.

Ownership transfer, privacy, disclosure, retention, access auditing, legal erasure and jurisdiction-specific requirements remain production review gates.
A regression test reproduced a connection failure during the initial isolation check escaping the reader's unavailable mapping. The reader now translates database exceptions on that path to the same sanitized 503 as a failed projection. The test intercepts connection opening and never connects to SQL Server.

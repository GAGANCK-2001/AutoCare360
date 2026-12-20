# AutoCare360

AutoCare360 is an enterprise-style Vehicle Service & Claims Management Platform built as an interview-focused portfolio project.

## Vision

Customer registration → Vehicle registration → Vehicle check-in → Repair estimation → Insurance and approval → Repair order → Parts management → Quality inspection → Billing and payment → Vehicle delivery → Service history

See the [full vehicle service workflow](docs/VEHICLE_SERVICE_WORKFLOW.md), [Billing and Payment requirements](docs/BILLING_AND_PAYMENT_REQUIREMENTS.md) and [architecture](docs/BILLING_AND_PAYMENT_ARCHITECTURE.md).

## Service Requests

See the [backend implementation and guarded SQL validation](docs/SERVICE_REQUEST_IMPLEMENTATION.md) and [project assumptions](docs/SERVICE_REQUEST_REQUIREMENTS.md).

## Repair Order conversion design

See the [Angular Repair Order workspace guide](docs/REPAIR_ORDER_ANGULAR.md).

See the [conversion implementation and SQL validation guide](docs/REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md).

See the [proposed requirements](docs/REPAIR_ORDER_CONVERSION_REQUIREMENTS.md) and [architecture](docs/REPAIR_ORDER_CONVERSION_ARCHITECTURE.md).

## Architecture

The project starts as a modular monolith so the core domain and engineering fundamentals can be developed first. Distributed components will be introduced incrementally where they provide a real architectural benefit.

### Planned stack

- C# / .NET 10 LTS
- ASP.NET Core Web API
- SQL Server
- Entity Framework Core 10
- ADO.NET
- Redis
- Kafka / RabbitMQ
- OpenSearch
- Angular
- xUnit + Moq
- Docker
- GitHub Actions

## Repository roadmap

1. Solution foundation and domain model
2. Customer and vehicle management
3. Service requests and repair workflow
4. SQL Server persistence
5. REST API, validation, DTOs, exception handling
6. Authentication and authorization
7. Caching and concurrency
8. Event-driven notifications
9. Search and reporting
10. Automated testing
11. Docker and CI/CD
12. Optional service extraction for distributed architecture

## Engineering goals

This project is intentionally designed to demonstrate practical C#/.NET skills: OOP, generics, collections, LINQ, async programming, dependency injection, SOLID principles, design patterns, SQL, REST APIs, security, logging, testing, concurrency, messaging, caching, observability, and DevOps.

## Status

🚧 Phase 1 — solution foundation

## Build and test

Install the .NET 10 SDK version specified in `global.json` (10.0.405 or a later stable 10.0 feature band or patch accepted by `latestFeature`). Run these commands from the repository root:

```powershell
dotnet --version
dotnet restore src/AutoCare360.sln
dotnet build src/AutoCare360.sln --configuration Release --no-restore
dotnet test src/AutoCare360.sln --configuration Release --no-build
dotnet tool restore
```

A framework dependent API deployment requires the ASP.NET Core 10 runtime. For the EF Core model check and the details behind AC-001, see [Architecture](docs/ARCHITECTURE.md#net-10-modernization-ac-001).

For a fresh, guarded Windows demo with synthetic accounts, see the [local demo guide](docs/LOCAL_DEMO_GUIDE.md).

For this machine, the [persistent local Development setup](docs/LOCAL_DEMO_GUIDE.md#persistent-local-development-under-validation) uses `MSI\SQLEXPRESS / AutoCare360` at `https://localhost:55643`. The database upgrade, initial administrator sign-in and restart have been verified. It requires a local password blocklist and does not assign legacy customers to a tenant. Production blocklist approval remains a release gate.

## Web application

The frontend is an Angular standalone application in `src/AutoCare360.Web`. It is built with TypeScript and writes its production files to the ASP.NET Core API's `wwwroot` directory.

Angular 22 requires a supported Node.js release (22.22.3 or newer in the 22.x line, or 24.15.0 or newer). Install dependencies and build the frontend assets:

```powershell
cd src/AutoCare360.Web
npm ci
npm run build
```

Then start the API with the persistent Development command in the local guide. It serves both the Angular application and API at `https://localhost:55643`; no frontend server is required. Angular routes such as `/dashboard` fall back to the built `index.html`. The optional Angular development proxy targets the same API address.

The Angular login uses the authentication API and server-side employee sessions when guarded local Development or test configuration is explicitly enabled. Authentication is disabled by default, and external employee access remains subject to the release gates in `docs/RELEASE_READINESS.md`.

### Frontend testing (AC-002E)

Use Node.js 24.15.0 or newer on the 24.x release line, npm, and the lockfile.
Run these commands from `src/AutoCare360.Web`:

```powershell
npm ci
npm run test:ci
npm run build -- --configuration production --output-path dist/ci
npx playwright install chromium
npm run test:e2e
```

Use `npm test` for Angular watch mode. On a fresh Linux CI host, use
`npx playwright install --with-deps chromium` to also install the system dependencies.

- **Angular unit and HTTP tests.** The Angular CLI runs Vitest with jsdom.
  Angular's HTTP testing backend captures requests and supplies controlled responses.
  The tests cover the customer API contract, loading and error states, form validation
  and saves, debounce, cancellation, filter reset, pagination, and deletion handling.
  After installing dependencies, these tests run without SQL Server or internet access.
- **Simulated browser tests.** Playwright starts Angular on loopback on port 52782
  without the development API proxy. Each test intercepts API calls and uses its own
  synthetic customer data. The suite covers simulated login and logout, navigation and
  refresh, create and edit, validation and conflicts, search and pagination, stale
  customers, deletion scenarios, keyboard focus, and a mobile viewport.
- **CI.** GitHub Actions runs the frontend checks on Node.js 24 and the existing .NET
  restore, Release build, and tests in separate jobs on pushes and PRs targeting
  `main`. A failing test fails its job. Chromium traces are collected on browser
  test failures and contain synthetic fixture data only.
- **Coverage limits.** Browser coverage uses Chromium and simulated API responses.
  It does not verify ASP.NET Core SPA fallback, SQL persistence or constraints,
  or authentication. Preview login uses dummy values and does not
  verify credentials.

### Vehicle regression testing (AC-003C)

The existing commands above run the customer and vehicle suites together. To run
only the new vehicle and picker tests from `src/AutoCare360.Web`:

```powershell
npm run test:ci -- --include='**/vehicle.service.spec.ts' --include='**/vehicles.component.spec.ts' --include='**/customer-picker.component.spec.ts'
npm run test:e2e -- vehicle-workflows.spec.ts
```

- Vehicle HTTP tests verify all five methods, relative URLs, query parameters,
  request bodies and error propagation. Component tests cover form validation,
  normalization, read-only ownership, filter reset and reapply, debouncing,
  cancellation, failed submissions, retries and deletion pagination.
- The Playwright vehicle fixture extends the customer fixture with per-test vehicle
  state. It covers registration, multiple vehicles per owner, editing, duplicate
  conflicts, deletion, URL history and refresh, stale records, errors and retries,
  and keyboard and mobile workflows. Explicit request gates model delayed responses
  and browser cancellation events verify that stale requests are aborted.
- Browser API responses are synthetic. The existing loopback server has no API proxy.
  Unexpected API and off-origin requests are blocked. The .NET and frontend CI jobs
  pick up the added tests through their existing commands and remain SQL-independent.
  Chromium and mock responses cover UI behavior. Run the guarded SQL suite below
  for real persistence, constraints and concurrency.

To investigate a timeout in the existing stale-customer delete-confirmation
scenario, run the same test serially and in parallel without retries or timeout
changes:

```powershell
npm run test:e2e -- customer-workflows.spec.ts --grep 'handles a stale customer on confirm delete' --repeat-each=12 --workers=1
npm run test:e2e -- customer-workflows.spec.ts --grep 'handles a stale customer on confirm delete' --repeat-each=12 --workers=2
```

During AC-003C validation the affected scenario passed all 12 serial and 12 two-worker runs. The original timeout occurred during concurrent interactive browser verification. It was not reproduced, so its cause remains unconfirmed.

### Opt-in SQL Server integration tests

Run from the repository root in PowerShell 7 on Windows with local SQL Express.
The secured harness requires a fresh `AutoCare360_AC004D_Integration` catalog.
It refuses an existing catalog and applies migrations only after verifying the
exact local instance and database.

```powershell
dotnet build src/AutoCare360.sln --configuration Release
pwsh -NoProfile -File tests/Integration/Invoke-CustomerValidation.ps1 -CreateTenantIsolationDatabase
```

The suite uses loopback HTTPS and synthetic employees in two tenants. It checks
customer and vehicle CRUD, scoped search and totals, antiforgery, revocation,
relationship and uniqueness constraints, and explicit legacy mapping. It deletes
only the designated synthetic records from the current run and retains the
isolated catalog for inspection. Run it separately from GitHub Actions.

### Tenant and employee account foundation

See the [AC-004B account foundation](docs/ACCOUNT_FOUNDATION.md) for account lifecycle, secure provisioning, offline migration review, and test instructions.


See [AC-004C authentication and sessions](docs/AUTHENTICATION_SESSIONS.md) for the local-only authentication API, release gates, and database-independent HTTP tests.


See [AC-004D authorization and tenant isolation](docs/AUTHORIZATION_AND_TENANT_ISOLATION.md) for the secured Customer and Vehicle validation, the guarded legacy mapping procedure and the production release gates.


See [AC-004E Angular authentication](docs/ANGULAR_AUTHENTICATION.md) for session restoration, app permissions and the isolated HTTPS browser procedure.

### Service Request workspace

See [AC-005C Angular Service Request workspace](docs/SERVICE_REQUEST_ANGULAR.md) for workflows, screenshots, validation and limitations.

## Estimate management design

See the [AC-007A requirements](docs/ESTIMATE_MANAGEMENT_REQUIREMENTS.md) and [architecture](docs/ESTIMATE_MANAGEMENT_ARCHITECTURE.md) for proposed workflows, decisions and delivery scope. See the [Estimate API, Angular workspace and regression testing guide](docs/ESTIMATE_IMPLEMENTATION.md#ac-007d--regression-testing).

### Insurance Claims management

See the [Claims requirements](docs/CLAIMS_MANAGEMENT_REQUIREMENTS.md), [architecture](docs/CLAIMS_MANAGEMENT_ARCHITECTURE.md) and [proposed permissions](docs/AUTHORIZATION_MATRIX.md#ac-008a-proposed-claims-permissions). See the [Claims decision brief](docs/CLAIMS_DECISION_BRIEF.md). See the [Claims implementation guide](docs/CLAIMS_IMPLEMENTATION.md) for the approved backend workflow and release gates.

### Claims workspace

See the [AC-008C Claims workspace guide](docs/CLAIMS_WORKSPACE.md) for workflow, synthetic screenshots and release limitations.

Claims regression commands and coverage are in the [AC-008D guide](docs/CLAIMS_WORKSPACE.md#ac-008d-regression-testing).

### Inventory management design

See the [AC-009A requirements](docs/INVENTORY_MANAGEMENT_REQUIREMENTS.md), [architecture](docs/INVENTORY_MANAGEMENT_ARCHITECTURE.md) and [proposed permissions](docs/AUTHORIZATION_MATRIX.md#ac-009a-proposed-inventory-permissions). See the [decision brief](docs/INVENTORY_DECISION_BRIEF.md). All Inventory rules and grants remain pending owner approval; AC-009B is pending the decision baseline.

### Inventory backend

See the [AC-009B implementation guide](docs/INVENTORY_IMPLEMENTATION.md) for the quantity-only API, permissions, migration risks and guarded SQL tests.

### Inventory workspace

See the [AC-009C Inventory guide](docs/INVENTORY_IMPLEMENTATION.md#ac-009c-angular-workspace) for workflows, synthetic screenshots and limitations.


Inventory regression coverage and commands are in the [AC-009D guide](docs/INVENTORY_REGRESSION.md).

### Workshop Work Execution design

See the [AC-010A requirements](docs/WORK_EXECUTION_REQUIREMENTS.md) and [architecture](docs/WORK_EXECUTION_ARCHITECTURE.md). The first-release backend baseline is implemented in AC-010B.

See the [AC-010A decision brief](docs/WORK_EXECUTION_DECISION_BRIEF.md) for recommended defaults and owner decisions.

See the [Work Execution API and validation guide](docs/WORK_EXECUTION_IMPLEMENTATION.md).

### Work Execution workspace
See [AC-010C contracts and release gates](docs/WORK_EXECUTION_WORKSPACE_GAPS.md) and the [backend guide](docs/WORK_EXECUTION_IMPLEMENTATION.md).

Work Execution regression commands and database safeguards are documented in the [Work Execution implementation guide](docs/WORK_EXECUTION_IMPLEMENTATION.md#AC-010D-regression-coverage).

### AC-012B — Vehicle Delivery backend

See the [Vehicle Delivery implementation guide](docs/VEHICLE_DELIVERY_IMPLEMENTATION.md) for API contracts, readiness checks, SQL validation and rollback risks. The Angular delivery workspace is implemented in AC-012C; Service History is available through the AC-013B read API.

### AC-011B — Billing and Payment backend

See the [implementation guide](docs/BILLING_AND_PAYMENT_IMPLEMENTATION.md) for API contracts, workspace usage, permissions, validation and rollback limits. Vehicle delivery APIs are implemented in AC-012B; Service History is available through the AC-013B read API.

See [AC-011D billing regression coverage](docs/BILLING_AND_PAYMENT_IMPLEMENTATION.md#ac-011d-regression-coverage) for test commands, SQL safeguards and remaining limits.

## AC-012A — Vehicle Delivery design

See the [requirements](docs/VEHICLE_DELIVERY_REQUIREMENTS.md), [architecture](docs/VEHICLE_DELIVERY_ARCHITECTURE.md) and [full workflow](docs/VEHICLE_SERVICE_WORKFLOW.md). Vehicle Delivery and the read-only Service History workspace are implemented; production review gates remain open.

### AC-012C — Vehicle Delivery workspace

See the [Vehicle Delivery guide](docs/VEHICLE_DELIVERY_IMPLEMENTATION.md#ac-012c--angular-workspace) for workspace behavior, test commands and release gates.

### AC-012D — Vehicle Delivery regression coverage

See the [Vehicle Delivery regression guide](docs/VEHICLE_DELIVERY_IMPLEMENTATION.md#ac-012d-regression-coverage) for commands, SQL safeguards and coverage limits.

### AC-013A/B/C/D — Service History

See the [requirements](docs/SERVICE_HISTORY_REQUIREMENTS.md), [architecture](docs/SERVICE_HISTORY_ARCHITECTURE.md) and [full vehicle workflow](docs/VEHICLE_SERVICE_WORKFLOW.md). AC-013B implements the staff-only, tenant-scoped read API. See the [implementation guide](docs/SERVICE_HISTORY_IMPLEMENTATION.md). AC-013C adds the permission-aware, read-only Angular timeline. See the implementation guide for AC-013D regression commands, lookup scope and SQL validation limits.

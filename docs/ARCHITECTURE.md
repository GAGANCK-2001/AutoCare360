# AutoCare360 Architecture

## Initial architecture

AutoCare360 starts as a modular monolith.

### Modules

- Identity
- Customers
- Vehicles
- Service
- Claims
- Inventory
- Billing
- Notifications
- Audit

### Cross-cutting concerns

- Dependency Injection
- Validation
- Global exception handling
- Structured logging
- Correlation IDs
- Authentication / Authorization
- Caching
- Auditing

## Evolution path

The first implementation will keep strong module boundaries inside one deployable application. Later, selected workloads such as Notifications and Search can be extracted into independent services after the contracts, events, and operational needs are clear.

## Core workflow

Customer
→ Vehicle
→ Service Request
→ Inspection
→ Estimate
→ Approval
→ Repair Order
→ Invoice
→ Payment
→ Notification
→ Claim

## .NET 10 modernization (AC-001)

The ASP.NET Core API, Application, Domain, Infrastructure, and Domain Tests projects target `net10.0`. The API composes the application and infrastructure implementations through dependency injection. Application defines repository interfaces and depends on Domain. Infrastructure implements those interfaces and uses EF Core for SQL Server access. Domain owns the core entities and rules.

| Component | What it controls |
| --- | --- |
| SDK | Supplies the CLI, compiler, MSBuild, and targeting tools. `global.json` selects 10.0.405 or a later eligible stable 10.0 SDK. GitHub Actions reads the same file. |
| Target framework | `net10.0` defines the framework API surface each project can compile against and drives compatible package asset selection. |
| Runtime | Executes the compiled application. The framework dependent API needs the ASP.NET Core 10 shared framework and its .NET runtime. |
| NuGet packages | Supply separately versioned libraries and tools. The EF Core SQL Server provider, design-time package, and local `dotnet-ef` tool use 10.0.16. |

Backward compatibility covers source, binary, and runtime behavior. A successful build checks source and package compatibility. The existing xUnit tests cover domain behavior, and EF's model check compares the current model to the last migration snapshot without connecting to SQL Server. Live database access requires a separate integration check.

From the repository root, after restoring the local tools and building Release:

```powershell
dotnet ef migrations has-pending-model-changes --project src/AutoCare360.Infrastructure --startup-project src/AutoCare360.Api --configuration Release --no-build
```

Microsoft documents the [breaking changes in .NET 10](https://learn.microsoft.com/dotnet/core/compatibility/10), [EF Core 9](https://learn.microsoft.com/ef/core/what-is-new/ef-core-9.0/breaking-changes), and [EF Core 10](https://learn.microsoft.com/ef/core/what-is-new/ef-core-10.0/breaking-changes). EF Core 9 introduced a check for pending model changes when applying migrations. EF Core 10 can supply a default SQL client application name, which may change the name shown in SQL Server diagnostics.

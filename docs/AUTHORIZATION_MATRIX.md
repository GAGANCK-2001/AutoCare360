# AC-004A — Proposed role and permission matrix

**Status:** The seven role definitions and individual grants below are proposed and require sign-off. The design baseline supports multiple roles per employee, deny by default, and tenant isolation enforced by the backend.

See the [requirements](AUTHENTICATION_REQUIREMENTS.md) and [architecture](AUTHENTICATION_ARCHITECTURE.md).

| Proposed policy / operation | Administrator | Workshop Manager | Service Advisor | Technician | Claims Officer | Inventory Manager | Accountant |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| `workspace.read` — access tenant workspace | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| `customers.read` — browse customers and picker | ✓ | ✓ | ✓ | — | — | — | — |
| `customers.write` — create/update customers | ✓ | ✓ | ✓ | — | — | — | — |
| `customers.delete` — existing conditional hard delete | ✓ | — | — | — | — | — | — |
| `vehicles.read` — browse vehicles and owners | ✓ | ✓ | ✓ | — | — | — | — |
| `vehicles.write` — register/update vehicles | ✓ | ✓ | ✓ | — | — | — | — |
| `vehicles.delete` — existing hard delete | ✓ | — | — | — | — | — | — |
| `users.read` — list/view users in own tenant | ✓ | — | — | — | — | — | — |
| `users.manage` — create, edit, activate and deactivate | ✓ | — | — | — | — | — | — |
| `users.recover` — initiate administrator-assisted recovery | ✓ | — | — | — | — | — | — |
| `users.assign_role` — replace approved tenant role assignments | ✓ | — | — | — | — | — | — |
| `audit.read` — view scoped security audit, if exposed | ✓ | — | — | — | — | — | — |
| `account.self` — current profile, password change, logout | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |

**Legend:** ✓ proposed grant. — denied by default. Each grant requires an active tenant and session. Effective grants are the union of known grants from the employee's roles within the active tenant, subject to explicit policy restrictions such as separation of duties and privileged MFA. An empty assignment or an ungranted permission is denied. Role membership cannot authorize access across tenants. A tenant administrator is a tenant employee with extra policies. Platform bootstrap is a separately controlled operator function.

Future module policies are proposals only. They confer no access until their endpoints, resource rules, and approvals exist.

| Future policy area | Candidate grants to discuss | Resource restrictions to define |
|---|---|---|
| Service requests, repair orders and estimates | Manager and Advisor manage records. Technician can read and update assigned work with minimum vehicle data. | Assignment, location, workflow transitions, estimate approval thresholds and contact redaction. |
| Claims | Claims Officer manages claims. Manager approvals need a separate policy. | Claims assigned to the tenant and officer, minimum necessary customer fields and approval limits. |
| Inventory | Inventory Manager manages stock. Technician can request parts for assigned work. | Location, approval thresholds, stock adjustments and segregation of duties. |
| Accounting | Accountant handles invoices and payments. Manager reads approved summaries. | Approvals, refunds, exports, sensitive fields and audit retention. |

## AC-004D implementation

See the [tenant isolation implementation and evidence](AUTHORIZATION_AND_TENANT_ISOLATION.md). `workspace.read`, `account.self` and all listed operational and employee-management policies are registered in the isolated host. Audit access remains deferred.

## AC-004B catalog coverage and deferred policies

AC-004B includes all seven role codes. Its Customer, Vehicle and User grants match the corresponding rows above. Administrator has all of those grants. Workshop Manager and Service Advisor have Customer and Vehicle read and write grants. The other four roles have no grants in the AC-004B catalog. Unknown roles and permissions are denied. The account use cases enforce their grants internally, with pending account activation requiring a valid challenge and credential setup.

| Policy or capability | Planned story |
|---|---|
| `account.self` | AC-004C defines authenticated self-service for current-user information, password change and logout. The internal password-change use case is already present in AC-004B. |
| `workspace.read` | AC-004D applies the named policy at the tenant workspace boundary. AC-004C supplies the validated session. |
| `audit.read` | AC-004D defines tenant-scoped read authorization if audit viewing is approved. AC-004B only records audit events. |
| `customers.*`, `vehicles.*` and `users.*` | AC-004D applies the catalog grants and tenant isolation at the API boundary for any approved endpoints. Employee administration endpoints require separate approval. |

The future module policies above still require module-specific authorization decisions.

## Enforcement and review

- Require the named policy for every API operation, including list, search, export, and by-ID requests. Angular can hide actions using effective permissions returned by the API. It cannot enforce a permission against a direct request.
- Evaluate policy and active tenant/session state server-side. After permission is granted, load resources within the current tenant. A foreign or missing ID yields the same 404. An authenticated user who lacks the general action permission gets 403 before resource lookup.
- The vehicle form currently needs customer search. If vehicle and customer read permissions diverge, design a deliberately minimal owner-picker API before granting broader access or customer PII.
- Prevent removal or demotion of the last active tenant admin in a concurrency-safe transaction. Require recent reauthentication and, for external production, MFA for privileged grants and administrator-assisted recovery. Recovery of a privileged account uses an independently approved process. Decide whether appointing another administrator requires a second approver. If needed, use a dedicated grant policy narrower than `users.assign_role`.
- Default unknown roles and permissions to deny. Revoke affected sessions when role assignments or critical permissions change. Invalidate all affected account versions if a role's grants change. Audit each grant and recovery operation. The business owner approves role changes and nominates reviewers for periodic audit.
- Verify each allow and deny decision with table-driven policy tests. Use two tenants to verify that even a tenant administrator with the correct permission cannot query or change another tenant's records. [Microsoft policy authorization](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/policies?view=aspnetcore-10.0) · [OWASP Authorization](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html)


## AC-006A proposed Repair Order permissions

These grants are proposals for owner approval. No policy or endpoint is enabled by this document. All grants require an active tenant session and tenant-scoped resource access.

| Proposed permission | Administrator | Workshop Manager | Service Advisor | Technician | Claims Officer | Inventory Manager | Accountant |
|---|---|---|---|---|---|---|---|
| repair-orders.read | Yes | Yes | Yes | No | No | No | No |
| repair-orders.convert | Yes | Yes | Yes | No | No | No | No |
| repair-orders.write | Yes | Yes | Yes | No | No | No | No |

Technician access requires an assignment model and field-level review. Order deletion, execution transitions and approval permissions remain deferred. Conversion also requires the source to be in the active tenant and CheckedIn.

## AC-006B implementation

The API now enforces repair-orders.read and repair-orders.convert for Administrator, Workshop Manager and Service Advisor. Other roles are denied. repair-orders.write remains a proposal and is not registered because editable fields and update semantics await approval. No standalone create or delete permission is enabled.

## AC-007A proposed estimate permissions

First-release role grants are approved and registered in AC-007B. The roles below apply only within the active tenant and require an active session. Unknown permissions are denied.

| Proposed permission | Administrator | Workshop Manager | Service Advisor | Technician | Claims Officer | Inventory Manager | Accountant |
|---|---|---|---|---|---|---|---|
| estimates.read | Yes | Yes | Yes | No | No | No | No |
| estimates.draft | Yes | Yes | Yes | No | No | No | No |
| estimates.submit | Yes | Yes | Yes | No | No | No | No |
| estimates.decide | Yes | Yes | No | No | No | No | No |
| estimates.cancel | Yes | Yes | No | No | No | No | No |

Draft includes revision creation and replacement supplements. Submit freezes the revision. Decide records independently verified customer acceptance or decline, subject to controlled evidence verification. Monetary limits and separation of duties remain open. Cancel authority and treatment of approved revisions remain open. Technicians need an assignment and field-access policy, customers need an authenticated consent channel, and insurers need a separate data-sharing model. No grants are proposed for those channels in the first release. See [requirements](ESTIMATE_MANAGEMENT_REQUIREMENTS.md) and [architecture](ESTIMATE_MANAGEMENT_ARCHITECTURE.md).


## AC-008A proposed Claims permissions

**Approved project grants, registered in AC-008B.** See the [decision brief](CLAIMS_DECISION_BRIEF.md). Require an active tenant session and resource-scoped authorization. Claims staff do not receive general order or estimate access.

| Permission | Administrator | Workshop Manager | Service Advisor | Technician | Claims Officer | Inventory Manager | Accountant |
|---|---|---|---|---|---|---|---|
| claims.read | No | Yes | No | No | Yes | No | No |
| claims.create | No | Yes | No | No | Yes | No | No |
| claims.write | No | Yes | No | No | Yes | No | No |
| claims.submit | No | Yes | No | No | Yes | No | No |
| claims.amend | No | Yes | No | No | Yes | No | No |
| claims.review | No | Yes | No | No | No | No | No |
| claims.decide | No | Yes | No | No | Yes | No | No |
| claims.close | No | Yes | No | No | No | No | No |
| claims.reopen | No | No | No | No | No | No | No |

Review requires a manager different from the submitter, including when roles overlap. Decide records independently verified insurer responses and does not authorize staff to act as the insurer. Amend creates a replacement submission before closure. Reopening, external access and document transfer remain deferred. Assignment, monetary limits and separation of duties beyond independent review require owner decisions.

## AC-009A proposed Inventory permissions

**All grants are proposals pending owner approval.** See the [decision brief](INVENTORY_DECISION_BRIEF.md). No inventory permissions or routes are registered. Apply active-session, tenant and location checks to every operation, including inside write transactions. No other role receives access implicitly.

| Proposed permission | Administrator | Workshop Manager | Service Advisor | Technician | Claims Officer | Inventory Manager | Accountant |
|---|---|---|---|---|---|---|---|
| inventory.read | No | Yes | No | No | No | Yes | No |
| inventory.catalog | No | No | No | No | No | Yes | No |
| inventory.receive | No | No | No | No | No | Yes | No |
| inventory.adjust | No | No | No | No | No | Yes | No |
| inventory.adjust-approve | No | Yes | No | No | No | No | No |
| inventory.reserve | No | Yes | No | No | No | Yes | No |
| inventory.issue | No | No | No | No | No | Yes | No |
| inventory.return | No | No | No | No | No | Yes | No |
| inventory.history | No | Yes | No | No | No | Yes | No |

Workshop Managers may read, reserve and independently approve adjustments. Inventory Managers request corrections and post ordinary movements. Adjustments and write-offs require a different approver, including when roles overlap. Monetary thresholds, location scope and emergency coverage remain owner decisions before enabling those actions. Transfer and procurement permissions are deferred. Technician part requests require an assignment model and minimum-field policy; no stock access is proposed. No customer, insurer or claims access is implied. See the [requirements](INVENTORY_MANAGEMENT_REQUIREMENTS.md) and [architecture](INVENTORY_MANAGEMENT_ARCHITECTURE.md).

## AC-010A proposed Work Execution permissions

**All grants and transitions are proposals pending owner approval.** These names are not registered or enabled. Require an active tenant session and resource-level assignment checks in addition to named permissions. No implicit Administrator, Claims, customer or insurer access.

| Proposed permission | Administrator | Workshop Manager | Service Advisor | Technician | Claims Officer | Inventory Manager | Accountant |
|---|---|---|---|---|---|---|---|
| work-execution.read | No | Yes | No | Assigned only | No | No | No |
| work-execution.assign | No | Yes | No | No | No | No | No |
| work-execution.authorize | No | Yes | No | No | No | No | No |
| work-execution.progress | No | Yes | No | Assigned only | No | No | No |
| work-execution.record | No | Yes | No | Assigned only | No | No | No |
| work-execution.correct | No | Yes | No | No | No | No | No |
| work-execution.issue | No | Yes | No | No | No | No | No |
| work-execution.return | No | Yes | No | No | No | No | No |
| work-execution.inspect | No | Yes | No | No | No | No | No |
| work-execution.close | No | Yes | No | No | No | No | No |
| work-execution.cancel | No | Yes | No | No | No | No | No |

Progress permits start, pause, resume and completion request subject to assignment and authorization. Inspection requires a manager different from the completing technician and any actor whose work they inspect. Closure and cancellation require a reason and reconciliation. Decide whether managers may record on behalf of technicians and how attribution is preserved before implementation. Existing inventory.reserve does not grant issue or return. Deny unlisted permissions and recheck grants and assignment inside the protected write transaction. See the [requirements](WORK_EXECUTION_REQUIREMENTS.md) and [architecture](WORK_EXECUTION_ARCHITECTURE.md).

The [decision brief](WORK_EXECUTION_DECISION_BRIEF.md) proposes one active technician, manager-only posted corrections and independent inspection. Technician correction requests would use record access without changing posted entries. All grants remain pending approval.

## AC-012B Vehicle Delivery permissions

| Permission | Workshop Manager | Other roles |
|---|---|---|
| vehicle-delivery.read | Yes | No |
| vehicle-delivery.prepare | Yes | No |
| vehicle-delivery.complete | Yes | No |
| vehicle-delivery.cancel | Yes | No |

The protected write boundary rechecks the session and grant. Readiness is projected server-side without granting payment access. See the [implementation guide](VEHICLE_DELIVERY_IMPLEMENTATION.md).

## AC-011B financial permissions

| Permission | Workshop Manager | Accountant | Other roles |
|---|---|---|---|
| billing.read | Yes | Yes | No |
| billing.draft | Yes | No | No |
| billing.issue | Yes | No | No |
| payments.read | No | Yes | No |
| payments.record | No | Yes | No |
| payments.reverse | No | Yes | No |

The reverse grant requires an employee different from the recorder. These are project defaults pending production approval. No credit, refund, external payment or legal retention grants are enabled. See the [implementation guide](BILLING_AND_PAYMENT_IMPLEMENTATION.md).

## AC-013B Service History

service-history.read is granted to Workshop Managers only. Other roles are denied. This grant does not authorize access to source modules. See the [implementation](SERVICE_HISTORY_IMPLEMENTATION.md).

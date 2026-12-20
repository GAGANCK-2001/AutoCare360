# Vehicle service workflow

This is the full project reference journey. The sequence describes business stages, not a single state machine. Some stages overlap or have separately authorized records.

| Stage | Current owner and contract | Boundary |
|---|---|---|
| 1. Customer registration | Customers API and Angular workspace | Capture customer identity and contact details within the tenant. |
| 2. Vehicle registration | Vehicles API and workspace | Link the vehicle to its customer. |
| 3. Vehicle check-in | Service Requests API, check-in action | Record arrival and intake concerns, notes and odometer; a full inspection checklist is not a dedicated check-in contract. |
| 4. Repair estimation | Estimate API and workspace | Convert checked-in request to Open Repair Order first, then draft and submit labor, part and fee lines. Server calculates totals. |
| 5. Insurance and approval | Estimate decisions and Claims API | Record independently verified customer acceptance separately from insurer review and decision on an exact revision. Neither is payment. |
| 6. Repair order | Repair Order conversion and Work Execution | The order is created from checked-in intake before estimating. Assign a technician to the separate execution and authorize the approved scope. |
| 7. Parts management | Inventory and Work Execution | Reserve available parts explicitly; managers issue against authorized tasks, return against issues and release unused holds. |
| 8. Quality inspection | Work Execution | An independent manager approves or rejects inspection. Closure checks current authorization and released holds. |
| 9. Billing and payment | Billing and Payment API and workspace | Issue an immutable invoice snapshot and record payment allocations or reversals. No payment gateway is implied. |
| 10. Vehicle delivery | Vehicle Delivery API, AC-012B | Record physical handover after verified readiness and recipient checks. Delivery does not settle payments. |
| 11. Service history | AC-013B read API and AC-013C Angular workspace | Authorized staff can read finalized visits. |

The order in the journey describes repair execution at stage 6. The current API creates the Open order earlier because Estimates and Claims require an order reference. Work authorization remains separate from customer acceptance and insurer approval. Parts reservation is explicit and does not follow automatically from an approved estimate.

## Contract references

- [Service Request implementation](SERVICE_REQUEST_IMPLEMENTATION.md)
- [Repair Order conversion](REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md)
- [Estimate implementation](ESTIMATE_IMPLEMENTATION.md)
- [Claims implementation](CLAIMS_IMPLEMENTATION.md)
- [Inventory implementation](INVENTORY_IMPLEMENTATION.md)
- [Work Execution implementation](WORK_EXECUTION_IMPLEMENTATION.md)
- [Billing and Payment implementation](BILLING_AND_PAYMENT_IMPLEMENTATION.md)
- [Billing and Payment architecture](BILLING_AND_PAYMENT_ARCHITECTURE.md)
- [Vehicle Delivery requirements](VEHICLE_DELIVERY_REQUIREMENTS.md)
- [Vehicle Delivery architecture](VEHICLE_DELIVERY_ARCHITECTURE.md)
- [Vehicle Delivery implementation](VEHICLE_DELIVERY_IMPLEMENTATION.md)

Consent verification procedures, legal sufficiency, retention and pending-Claims closure policy remain release decisions. Service History remains a separate read-only module.

## Service History design

AC-013B implements the read-only projection; AC-013C adds the staff workspace. See the [requirements](SERVICE_HISTORY_REQUIREMENTS.md), [architecture](SERVICE_HISTORY_ARCHITECTURE.md) and [implementation](SERVICE_HISTORY_IMPLEMENTATION.md). Source modules retain ownership and independently authorize source access.

## AC-014 validation in progress

The guarded Service History harness passed using fresh catalog `AutoCare360_AC013B_Integration_bbe33797f1c04c2bbe621c9afb9b06eb`. It exercised HTTPS and SQL from synthetic seeded customer and vehicle through request, conversion, estimate approval, work authorization, parts issue, inspection, invoice, payment, completed delivery and history. It checked selected stale, duplicate, tenant, role, unpaid and pending-claim paths. The customer and vehicle were inserted as fixtures, so registration APIs were not covered by this run.

The guarded Vehicle Delivery harness passed with `--reverse-first` using fresh catalog `AutoCare360_AC012B_Integration_04d1c665f34540c9bd2b4ce919862075`. It checked a payment reversal followed by a rejected delivery completion. Both catalogs are retained.

From the repository root, reproduce with `dotnet run --project tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release -- --create-fresh` and `dotnet run --project tests/Integration/VehicleDelivery/VehicleDelivery.Validation.csproj -c Release -- --create-fresh --reverse-first`. These commands create new isolated catalogs and apply migrations. Review their guards and prerequisites before execution.

Chromium regression tests use intercepted synthetic API responses. A complete real-browser journey against SQL was not performed. Broader SQL assertions for rejected operations and customer/vehicle registration remain to be completed before AC-014 is considered validated. Privacy, recipient verification, legal sufficiency, tax, retention and other release gates remain open.
### AC-014 continuation

A new guarded Service History run passed with customer and vehicle creation through the actual HTTPS APIs before the remaining journey. It retained `AutoCare360_AC013B_Integration_e451f21fbfaa41debf7559acabd8b5e9`. The previous Service History and reversal-first runs above are reused evidence. Reproduce with `dotnet run --project tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release -- --create-fresh` after building the Release API.

A separate real Chromium run against HTTPS and SQL passed customer and vehicle registration and editing, authentication, tenant switching and security checks. Its retained catalog is `AutoCare360_AC004F_Followup_69354e5faa0447c3a63b9f14d7c34874`. Reproduce with `dotnet run --project tests/Integration/AngularAuth/AngularAuth.Validation.csproj -c Release -- --security-followup`. The printed migration count was an outdated literal. The harness has been corrected to report the actual applied count.

The browser run did not exercise the later operational workspaces. The HTTPS journey validated those stages separately. A full real-browser journey and additional before-and-after assertions for rejected operations remain outstanding. The intercepted Playwright suite is separate. Production review gates remain open.
### Combined browser attempt

A fresh combined Service History and Chromium harness attempt created and retained `AutoCare360_AC013B_Integration_3c316f3087934f8590931e5f8992ddc6`. The API refused startup before migrations or fixture writes. `SqlAuthenticationDatabase` permits the Service History catalog only when Angular serving is disabled and permits Angular serving only for its separately approved security-validation catalog. No browser journey ran in that attempt. The failed experiment was removed from the harness. A guarded hosting arrangement that satisfies both restrictions is needed before a continuous real-browser journey can be validated.
### Shared guarded catalog validation

The security-validation catalog path supports both Angular serving and the operational API. The Service History harness now generates a unique `AutoCare360_AC004F_Followup_<guid>` catalog, verifies its absence and the local SQL instance, enables the existing synthetic startup connection check, verifies the live API SQL session and checks loopback binding. The shared runtime supplies synthetic estimate pricing only for this isolated catalog. Production authentication and catalog policy were not changed.

Run `dotnet run --project tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release -- --create-fresh` from the repository root with Node and Playwright Chromium installed. The run retained `AutoCare360_AC004F_Followup_c973afff08884f0bb2f23a1d8288f613`. It passed the real HTTPS/SQL journey beginning with customer and vehicle API registration. A new SQL before-and-after assertion verified that a stale work update returned 409 without changing the work change number. The earlier reversal-first result is reused.

Real Chromium signed in as a synthetic manager, opened the Service Requests, Repair Orders, Estimates, Work Execution, Inventory, Billing and Vehicle Delivery workspaces, and displayed the completed Service History entry from the same catalog. These were workspace reads after API-created transitions. They do not establish that each transition can be completed through the UI. A continuous state-changing browser journey and the remaining SQL before-and-after rejection assertions have not been completed. Simulated Playwright results remain separate.
### AC-014 browser intake and estimate extension

A new guarded run retained `AutoCare360_AC004F_Followup_954a4b2c1c354bf6bc41acf4b2688ba5`. Real Chromium registered a synthetic customer and vehicle, created and checked in a service request, converted it to a repair order, drafted and submitted an estimate, and recorded customer acceptance for that browser-created order. The browser then opened later workspaces and displayed the separate API-created completed visit in Service History. Work authorization, stock, inspection, billing, payment and delivery mutations were not performed on the browser-created order. They remain unverified through this continuous UI flow.

Two prior attempts retained `AutoCare360_AC004F_Followup_b9a43679ff654146b1bb86c70f38bdd0` and `AutoCare360_AC004F_Followup_550d4698edad451a9f3bb9d88d5cb7ce`. They reached estimate draft but the browser locator failed. The locator was scoped to the estimate line and the later run passed. These failed attempts are not counted as successful estimate validation.

Reproduce with `dotnet run --project tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release -- --create-fresh` from the repository root, with Node and Playwright Chromium installed. The earlier API journey, SQL stale-work assertion and reversal-first result remain reused evidence. Additional before-and-after SQL checks for denied roles and tenants, incomplete inspection, unpaid invoice, pending claim and duplicate submissions remain outstanding. The production release gates remain open.
### AC-014 continuous browser run

A fresh guarded run retained `AutoCare360_AC004F_Followup_740c79a932f54e0db0e31eaa67cc94bb`. Real Chromium registered a customer and vehicle, created and checked in a service request, converted it to a repair order, drafted and submitted an estimate, and recorded acceptance. On that same order it initialized and authorized work, assigned the synthetic technician, reserved existing synthetic stock, started work, recorded and completed the part task, issued stock, and had a different manager inspect and close work. A manager drafted and issued an invoice, an accountant recorded payment, and a manager completed delivery. The Service History timeline contained the browser-created delivery, order, revision and invoice IDs. The stock catalog and receipt were synthetic records created earlier in the same run through the real API.

The guarded API checks compared work change numbers after stale, denied-role, foreign-tenant and incomplete-task requests. They also checked that an unpaid delivery preparation rejection preserved invoice values and delivery count, and that duplicate preparation did not create another delivery. A later guarded run checked pending-claim rejection before and after, preserving the claim status and delivery count. The harness changes only its current-run synthetic claim status to prepare later scenarios. The earlier reversal-first result remains reused evidence. Browser attempts before the successful run are retained as separate fresh catalogs and are not counted as passes.

Reproduce the combined run with `dotnet run --project tests/Integration/ServiceHistory/ServiceHistory.Validation.csproj -c Release -- --create-fresh` from the repository root after a Release build, with Node and Chromium installed. The process creates and retains a unique isolated catalog. Privacy, recipient verification, legal sufficiency, tax, retention and other production gates remain open.
The final combined run retained `AutoCare360_AC004F_Followup_78283181b5654dd78bc87a94cdbb8358` and passed the same continuous Chromium journey and SQL rejection checks. The prior reversal-first catalog remains separate reused evidence. The test-only setup changes the current-run synthetic claim status directly after the pending-claim check; it does not claim to validate a production claim-closure workflow.
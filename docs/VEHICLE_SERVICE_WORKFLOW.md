# Vehicle service workflow

This is the full project reference journey. The sequence describes business stages, not a single state machine. Some stages overlap or have separately authorized records. The [Billing and Payment design](BILLING_AND_PAYMENT_REQUIREMENTS.md) is proposed only.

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
| 9. Billing and payment | Future Billing and Payment module, AC-011 | Proposed invoice snapshots and externally received payment records; no current API or financial posting. |
| 10. Vehicle delivery | Future Vehicle Delivery module | Record handover and recipient under separate authorization; delivery readiness policy remains open. |
| 11. Service history | Future Service History module | Present approved historical work and delivery under separate visibility and retention rules. Existing audit records are not a customer history API. |

The order in the journey describes repair execution at stage 6. The current API creates the Open order earlier because Estimates and Claims require an order reference. Work authorization remains separate from customer acceptance and insurer approval. Parts reservation is explicit and does not follow automatically from an approved estimate.

## Contract references

- [Service Request implementation](SERVICE_REQUEST_IMPLEMENTATION.md)
- [Repair Order conversion](REPAIR_ORDER_CONVERSION_IMPLEMENTATION.md)
- [Estimate implementation](ESTIMATE_IMPLEMENTATION.md)
- [Claims implementation](CLAIMS_IMPLEMENTATION.md)
- [Inventory implementation](INVENTORY_IMPLEMENTATION.md)
- [Work Execution implementation](WORK_EXECUTION_IMPLEMENTATION.md)
- [Billing architecture](BILLING_AND_PAYMENT_ARCHITECTURE.md)

Consent verification procedures, legal sufficiency, retention and pending-Claims closure policy remain release decisions. No delivery or history workflow is implemented by this document.

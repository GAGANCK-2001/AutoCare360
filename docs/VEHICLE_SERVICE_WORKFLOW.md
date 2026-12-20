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
| 11. Service history | AC-013B read API | Authorized staff can read finalized visits. The Angular workspace remains future work. |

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

# AC-010C contract review

Resolved with two read-only endpoints:

- GET /api/v1/work-executions/technicians requires work-execution.assign. Search matches display name, capped at 100 characters. Page number starts at 1, page size is 1–100. Results contain only ID and display name of active same-tenant employees with the technician role.
- GET /api/v1/work-executions/{id}/authorization-history requires work-execution.read. Managers see their tenant's execution; technicians see only their current assignments. Missing, foreign and unassigned executions return 404. Results contain authorization ID, estimate and revision IDs, actor ID, method and verification/recording UTC times. Controlled evidence references are deliberately excluded.

History is ordered newest first. It records authorizations, not the contents of evidence documents. Revocation and scope changes appear in execution events. The existing model does not expose a technician display name in execution detail.

Release gates remain pending: consent verification procedure, legal sufficiency, retention and pending-Claims closure policy. The application does not establish legal sufficiency.

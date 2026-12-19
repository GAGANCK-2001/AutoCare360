# AutoCare360 release readiness

The development milestone verifies the scoped controls in [security validation](SECURITY_VALIDATION.md). External employee access remains disabled. A passing build or merged development PR does not authorize deployment.

| Release prerequisite | Status and required evidence |
|---|---|
| Privileged MFA | Approve the provider and factor recovery, enroll privileged users, and verify that pre-authenticated requests cannot access operational endpoints. |
| Activation and recovery | Approve verified delivery, recipient verification, expiry and incident handling. Rehearse the process without emitting credentials or challenges to logs. |
| Operator and bootstrap | Establish independently verified operator identity and approval evidence. Run an audited first-admin provisioning exercise using the transactional foundation. |
| Password blocklist | Approve source, renewal cadence, ownership and fail-closed maintenance. |
| Legacy ownership | Obtain authoritative mappings and sign-off for existing records. Quarantine unknowns and rehearse all ownership and uniqueness checks before production cutover. |
| Backups and restore | Verify backups, access controls, a timed restore rehearsal and a forward-repair plan. Restore SQL and the compatible Data Protection key ring under approved procedures. |
| Audit and incident response | Approve retention, restricted investigative access, correlation, alerting and response ownership. |
| Keys and credentials | Approve encryption at rest, per-environment storage, restricted identities, rotation and recovery. Rehearse key loss and compromise. [Microsoft key storage](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-10.0) |
| Production hosting | Approve TLS termination, trusted proxy configuration, HSTS, strict nonce-compatible CSP and same-origin cookie policy. Verify security headers at the real deployment edge. |
| Operational acceptance | Assess multi-instance throttling, load and lock contention, expiry settings, incident recovery and monitoring. Obtain explicit security and business release approval. |

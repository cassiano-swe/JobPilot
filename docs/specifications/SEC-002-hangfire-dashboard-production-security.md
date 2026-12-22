# SEC-002 — Hangfire dashboard production security

Priority: High. Status: Pending. Dependency: CP06. Review required before production; does not block subsequent development checkpoints.

## Scope
CP06 provides /hangfire only in local Development. Review production security before deployment. Production and Staging dashboard exposure remain disabled unless separately approved. The review may conclude that the dashboard should stay disabled; enabling it is not required to ship the application.

## Review and implementation if exposure is approved
- Define administrative authentication and authorization, least privilege and denial of ordinary users. Account for browser navigation, JWT-in-memory SPA authentication and middleware authorization independent of MVC fallback policies.
- Review network boundaries, TLS, trusted proxies, forwarded headers, CSRF and access to dashboard actions including retries, deletion/cancellation and manual execution.
- Review stored job arguments, exceptions, logs, retention and sensitive data exposure. Do not log or expose credentials, CVs, raw alerts or provider payloads.
- If production exposure is approved, implement explicit secure configuration, default-deny controls, auditability and tests; otherwise verify the route is not registered or reachable in production.

## Acceptance and delivery
Record the pre-production security review and owner decision. Test unauthorized and ordinary-user access, local Development restrictions, production route absence or approved administrative controls, proxy bypass and relevant operation permissions. Document deployment configuration and remaining risks. Separate owner-reviewed PR for any implementation; no production deployment or dashboard exposure without explicit approval.

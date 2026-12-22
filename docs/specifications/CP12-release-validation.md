# CP12 — release-validation
Dependencies: see BACKLOG.md.
## Scope and HTTP contract
Full tests, fresh/upgrade migrations, security, HTTPS plan, backup/deletion, license inventory, pilot checklist.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
Two authorized sources and daily discovery or documented blocker; LEGAL-001 and owner approval before commercial distribution. Record SEC-002 dashboard security review before production; dashboard must remain disabled in production unless separately approved and secured. TECH-003 is not a production release blocker.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

## Business deletion policy
Apply the project soft-delete rules in AGENTS.md and architecture.md: active-only access, database-enforced active uniqueness, explicit relationship semantics, and migration, ownership and concurrency tests.

Apply the TECH-002 identity/version contract to mutable business entities: atomic owner-scoped versioned writes, decimal-string HTTP versions, safe conflict classification and concurrency tests.

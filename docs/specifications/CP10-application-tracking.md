# CP10 — application-tracking
Dependencies: see BACKLOG.md.
## Scope and HTTP contract
GET /api/applications and statistics; POST status; manual confirmation, explicit transitions and atomic history.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
Invalid transitions, duplicate submission, owner-scoped counts.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

## Business deletion policy
Apply the project soft-delete rules in AGENTS.md and architecture.md: active-only access, database-enforced active uniqueness, explicit relationship semantics, and migration, ownership and concurrency tests.

Apply the TECH-002 identity/version contract to mutable business entities: atomic owner-scoped versioned writes, decimal-string HTTP versions, safe conflict classification and concurrency tests.

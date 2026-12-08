# CP01 — candidate-profile
Dependencies: see BACKLOG.md.
## Scope and HTTP contract
CRUD /api/candidate-profile; unique JWT owner, validate bounded fields.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
400 invalid, 409 duplicate, 404 missing, ownership tests.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

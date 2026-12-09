# CP00 — project-bootstrap
Dependencies: see BACKLOG.md.
## Scope and HTTP contract
Rename solution/projects/namespaces/config; remove percentage demo; preserve auth and LICENSE; verify env filename; CI and branch protection if supported.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
Existing tests, compose health, no unintended SuperApp references.
The repository must contain a single active application structure. No duplicated legacy SuperApp projects or obsolete project directories are allowed.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

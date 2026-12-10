# CP11 — frontend
Dependencies: see BACKLOG.md.
## Scope and HTTP contract
Angular features for profile, resume, search, matches, drafts and tracking; reuse guards and update protected route matcher.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
Build, browser tests, loading/error/empty states, manual workflow.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

## Business deletion policy
Apply the project soft-delete rules in AGENTS.md and architecture.md: active-only access, database-enforced active uniqueness, explicit relationship semantics, and migration, ownership and concurrency tests.

For versioned records, preserve the returned decimal-string version and identity in PUT and DELETE. On 409, refresh and let the user reconcile edits; never silently overwrite or convert Int64 versions to JavaScript numbers.

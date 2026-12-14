# CP03 — search-profile
Dependencies: see BACKLOG.md.
## Scope and HTTP contract
CRUD /api/search-profiles; activate/deactivate; validate score, salary currency/period and age.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
Ranges, pagination, ownership, active flag.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

## Business deletion policy
Apply the project soft-delete rules in AGENTS.md and architecture.md: active-only access, database-enforced active uniqueness, explicit relationship semantics, and migration, ownership and concurrency tests.

Apply the TECH-002 identity/version contract to mutable business entities: atomic owner-scoped versioned writes, decimal-string HTTP versions, safe conflict classification and concurrency tests.

## Mandatory resume association
Each SearchProfile references exactly one Resume owned by the same user; a resume may be shared by multiple profiles. Require explicit resumeId on creation; the optional default may be suggested by future UI but never silently substituted by the backend. Validate same-owner active resume on create, reassignment and activation; wrong-owner/missing/deleted resume returns safe 404 without existence leakage. Enforce ownership relationship in PostgreSQL (e.g. composite FK) and restrictive physical deletion. An inactive profile may retain a deleted resume reference but cannot be activated until explicitly reassigned to an active owned resume.
Extend Resume deletion in CP03: atomically soft-delete the resume and deactivate all associated active SearchProfiles, increment their concurrency versions and update timestamps, preserving references and historical evidence. Use consistent locking/transaction order to prevent concurrent creation, activation or reassignment from leaving an active profile linked to a deleted resume. Never automatically reassign to the default or reactivate profiles. Ordinary processing must exclude deleted resumes and inactive/deleted profiles. Resolve the latest immutable revision when processing a new match; CP08/CP09 must retain exact revision identity and CP10 preserve historical application references. No CP08–CP10 implementation in CP03.
## Additional acceptance
Test multiple profiles sharing a resume, cross-owner/missing/deleted association rejection, reassignment, activation/deactivation, atomic deletion/deactivation with version increments, rollback and concurrent association/deletion in both controlled orders. Verify no automatic substitution and retained history. Keep CP11 UI scope.

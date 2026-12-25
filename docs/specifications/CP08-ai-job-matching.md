# CP08 — ai-job-matching
Dependencies: see BACKLOG.md.
## Scope and HTTP contract
POST /api/matches/{id}/analyze; structured output, weights skills 40 experience 20 seniority 15 geography 15 salary 10; fingerprint cache; quotas.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
Mock invalid output, injection, no invented facts; score not hiring probability.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

## Business deletion policy
Apply the project soft-delete rules in AGENTS.md and architecture.md: active-only access, database-enforced active uniqueness, explicit relationship semantics, and migration, ownership and concurrency tests.

Apply the TECH-002 identity/version contract to mutable business entities: atomic owner-scoped versioned writes, decimal-string HTTP versions, safe conflict classification and concurrency tests.

## CP07 boundary
CP07 materializes the minimum JobMatch and deterministic restrictions via explicit manual refresh. Analyze only active owned Eligible/Reviewable non-dismissed and non-stale matches; require refresh for stale results. CP08 introduces score, structured evidence, fingerprint/cache and exact current immutable ResumeVersion identity at processing time (no default resume substitution). Preserve deterministic exclusion rules; AI must not override explicit hard restrictions or invent metadata/qualifications. MinimumScore applies here, not CP07. TECH-004 broader model evolution, TECH-005 automatic refresh and TECH-006 cross-source deduplication are deferred and do not block CP08 or replace its required evidence.

# CP02 — resume-management
Status: merged (PR #11). Dependencies: see BACKLOG.md. CP03 is next.
## Scope and HTTP contract
POST/GET /api/resumes; GET/PUT/DELETE by id; PDF max proposed 10 MiB, bounded extraction, correction, discard original.
## Implementation
Inspect template; use explicit controller DTOs, direct handlers, validation and parameterized Npgsql repositories as applicable. Define exact fields from DOMAIN_MODEL.md in implementation plan. Add immutable SQL migrations with FK/unique constraints where needed; test disposable PostgreSQL. Propagate cancellation, enforce ownership and safe ProblemDetails.
## Acceptance
Malformed/oversized rejected, no text actionable, owner isolation.
## Delivery
Add applicable unit/integration tests; follow ACCEPTANCE_CRITERIA.md; record evidence and blockers in PROGRESS.md; open PR and stop for approval.

## Business deletion policy
Apply the project soft-delete rules in AGENTS.md and architecture.md: active-only access, database-enforced active uniqueness, explicit relationship semantics, and migration, ownership and concurrency tests.

Apply the TECH-002 identity/version contract to mutable business entities: atomic owner-scoped versioned writes, decimal-string HTTP versions, safe conflict classification and concurrency tests.

## Mandatory business rules — owner-approved refinement
- Allow multiple active resumes per owner with required display name (max 200); names need not be unique. Create the initial immutable revision in the same transaction as the resume. Keep existing PDF limits, discard original bytes, validate metadata before extraction.
- Provide optional default selection (e.g. explicit versioned endpoint); at most one active default per owner, enforced by a partial unique index. Creating a resume does not automatically make it default. Setting a default atomically clears any previous default and increments concurrency versions of changed aggregates; serialize competing selections per owner with a consistent lock order. Validate target identity/version and ownership, reject stale writes with 409, and document the exact API and conflict semantics. Allow clearing the default. Deleting the default leaves no default; never automatically select another.
- Separate Resume.version (positive Int64 optimistic concurrency, decimal-string API) from ResumeVersion.version_number (independent positive sequential content revision). Every successful state-changing aggregate mutation increments its concurrency token; a name/default-only change must not append a content revision. An actual text change appends exactly one immutable revision, with next revision number determined under the aggregate lock, and changes currentVersionId. Identical normalized stored text must not append a revision; document normalization and no-op behavior. Preserve all previous content. Validate expected version even for no-op requests. Keep all related writes in one transaction and validate required results before commit.
- Soft-delete resumes, hide revisions from ordinary access, retain immutable history and restrictive FKs. CP03 will implement associated search-profile deactivation in the same deletion transaction; do not create SearchProfile tables or features in CP02. CP09/CP10 must preserve exact revision references in historical applications.
- Update API DTOs, OpenAPI/README and implementation docs to expose default state and current revision identity; document the independent revision number and version contract. Keep Angular business components for CP11; update protected API route matcher and tests as required by the existing definition of done.
## Additional acceptance
Create multiple resumes for one owner and another owner's resume; verify independent updates/deletes, pagination, ownership and history content. Verify metadata-only changes leave revision ID/count unchanged, text changes append one sequential revision, stale writes cannot append, and injected revision insert failure rolls back the parent update. Test optional default selection, clearing, switching, concurrent selection, stale and wrong-owner requests, and deletion of default; assert at most one active default and correct concurrency increments. Test fresh/upgrade migrations and cancellation; preserve prior regressions. Address PR #11 review findings and record limitations. No SuperApp changes; LEGAL-001 remains pending.

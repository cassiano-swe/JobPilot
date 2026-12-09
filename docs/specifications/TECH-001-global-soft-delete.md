# TECH-001 — Global Soft Delete Policy and Retrofit
Priority: High. Status: Pending. Depends on CP01. Blocks CP01-R01, CP02 and CP03. Backend only; Angular feature development remains CP11.

## Objective and scope
All ordinary business DELETE actions must logically delete persisted business records. Retrofit existing Candidate Profile and audit all existing repositories, SQL, jobs, authentication-related records and foreign keys for deletion paths. Document findings and applicability per table; do not invent new business endpoints or change unrelated behavior. Preserve LICENSE and LEGAL-001.

## Persistence contract
- Use nullable deleted_at TIMESTAMPTZ, with NULL meaning active and a UTC instant meaning deleted. Existing rows remain active after migration.
- Add a new immutable migration after 005; never edit applied migrations. Use transactional DDL where supported and verify upgrade from the existing schema as well as fresh installation.
- Replace ordinary physical DELETE with atomic UPDATE setting deleted_at = now(), scoped by owner (where applicable) and deleted_at IS NULL. Update updated_at consistently where present. Use affected-row count to distinguish success from missing/deleted records. Do not overwrite the original deletion timestamp on repeat requests.
- Filter deleted records from ordinary reads, updates, joins, counts, matching and background processing. Apply predicates to relevant related records as well. Preserve parameterized Npgsql, cancellation and authorization. Review active-only indexes and query performance.
- Replace candidate_profiles unique user_id constraint with a partial unique index on user_id WHERE deleted_at IS NULL. Adapt INSERT ON CONFLICT to infer that partial index; preserve atomic duplicate handling and HTTP 409. Allow a new active profile with a new identity after deletion; retain historical rows. Review other uniqueness constraints individually rather than blindly changing them.
- Review ON DELETE CASCADE, especially candidate_profiles.user_id. Prevent accidental physical cascade of business records; use restrictive FK behavior where appropriate. Explicitly define logical cascade or restriction for dependent records, using a transaction when multiple records must change together. Do not introduce new user deletion endpoints. If existing user deletion/deactivation paths are affected, preserve authentication semantics and prevent access by logically deleted users.
- Preserve referential integrity and avoid read-then-write races. Concurrent delete/update/create operations must respect active-only predicates and database constraints. Document the expected outcomes.

## HTTP and application behavior
Preserve existing Candidate Profile API contracts: successful DELETE 204; missing or already deleted 404; GET/PUT on deleted records 404; duplicate active POST 409; new POST after deletion 201. Never expose deleted records through ordinary endpoints. Preserve JWT ownership, validation and safe error handling. No restore endpoint unless separately approved. Follow existing architecture; broader use-case refactoring belongs to CP01-R01.

## Privacy and retention
Soft delete is not personal-data erasure. Legally required erasure and approved retention/purge workflows are separate restricted processes requiring explicit authorization and documented safeguards. Do not implement a purge or restore workflow in this checkpoint. Do not apply the business soft-delete rule blindly to temporary technical artifacts; document any exception and seek owner approval for ambiguous cases.

## Required tests
- Migration upgrade from 005 with existing rows retained and active; fresh migration installation.
- Successful DELETE retains the physical row and sets deleted_at; repeat DELETE returns 404 without changing timestamp.
- GET and PUT cannot access deleted records; ordinary queries exclude them.
- Anonymous and cross-owner operations cannot delete or expose another user's data.
- New profile after deletion succeeds with a new ID; old row remains; concurrent creation permits exactly one active profile.
- Concurrent deletion/update behavior preserves deletion and ownership invariants; test deterministically where practical.
- Verify relevant foreign-key behavior and absence of accidental physical cascades.
- Add focused unit/integration tests and preserve existing regression suite; use disposable PostgreSQL.

## Durable project rules
Update AGENTS.md, architecture.md, development-guide.md, DOMAIN_MODEL.md, SECURITY.md, ACCEPTANCE_CRITERIA.md and future checkpoint specifications to enforce soft delete for ordinary business deletion, active-only access, appropriate uniqueness and relationship semantics, and tests. Keep CP01-R01 and CP11 scope intact.

## Delivery and acceptance
Inspect existing code and documentation before implementation. Produce a plan identifying affected tables and queries. Run applicable restore/build/test, Angular regression checks and isolated Compose/migration validation. Record commands, results, limitations and review findings in PROGRESS.md. Update BACKLOG.md status according to actual progress. Independent review if available; disclose self-review otherwise. Open a PR and stop for owner approval; do not proceed to CP01-R01 before merge.

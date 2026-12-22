# CP06 — background-jobs
Dependencies: CP04; see BACKLOG.md. Owner-approved design: 2026-12-22. Implementation pending.

## Scope and HTTP contract
Use Hangfire with PostgreSQL storage in JobPilot.WebApi, subject to compatibility verification. Run authorized automatic discovery daily at 08:00 America/Sao_Paulo for all active users. Preserve POST /api/job-discovery/run and its existing received-count and safe error contract; skip busy sources without adding response fields (TECH-003). No new discovery endpoint, automatic LinkedIn mailbox/import, matching, filtering, worker project or Angular business UI.
Expose /hangfire only in local Development; no dashboard registration in Staging or Production. SEC-002 tracks mandatory pre-production security review; production exposure requires separate approval.

## Implementation
Follow [CP06 implementation plan](CP06-implementation-plan.md). Share manual and scheduled source processing, use a non-blocking PostgreSQL advisory lock per owner/provider/canonical source, and bound external requests to two per WebApi process. Retry transient provider failures at most three total attempts per source processing, including the initial attempt, with bounded exponential backoff and jitter. Isolate source failures. No custom missed-schedule catch-up or startup discovery; recover already persisted/interrupted jobs. Technical history belongs to Hangfire; use redacted structured logs, no business execution-history table.
Preserve direct handlers, explicit controller DTOs, validation, parameterized Npgsql repositories and cancellation. Document technical schema provisioning and any immutable migration requirements; preserve business FK/unique constraints and safe ProblemDetails.

## Acceptance
Verify compatibility, daily timezone registration, active-user eligibility without JWT impersonation, disabled/empty authorized sources, duplicate manual/scheduled work across independent PostgreSQL sessions, bounded concurrency, lock cleanup and session loss, restart recovery of persisted jobs, three-attempt limits and isolated provider failures, owner isolation, retained CP04 HTTP contract and idempotency/ordering. Verify local Development-only dashboard and absence in other environments. Automated tests use fake providers and disposable PostgreSQL; live calls require separately confirmed authorization.

## Delivery
Follow ACCEPTANCE_CRITERIA.md; record actual evidence and blockers in PROGRESS.md; open implementation PR and stop for owner approval. Update architecture.md and operational README after implementation, not as evidence of completed work.

## Business deletion and concurrency policy
Apply AGENTS.md, architecture.md and TECH-002: active-only processing, permanent CP04 source/posting identities, restrictive relationships, owner-scoped atomic versioned writes, decimal-string HTTP versions where applicable, no resurrection or silent stale-write retries. Hangfire technical state is not a new mutable business entity.

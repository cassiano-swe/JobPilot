# Agent instructions
Read docs/BACKLOG.md, PRODUCT.md, REQUIREMENTS.md, DOMAIN_MODEL.md, SECURITY.md, DECISIONS.md, PROGRESS.md, ACCEPTANCE_CRITERIA.md and the selected checkpoint specification. Preserve existing lowercase architecture.md, development-guide.md and testing-strategy.md. Work on one checkpoint branch from main; plan, implement, test, review, fix, update progress and open PR. Stop for owner merge. Preserve .NET 10 MVC, Npgsql parameterized SQL, direct handlers, explicit DTOs, FluentValidation and Angular. No EF/MediatR without approval. Enforce ownership, cancellation, immutable migrations, redacted logs. No unauthorized scraping or submissions. Human approval for licensing, paid services, external permissions, destructive operations, production and merges. Never claim unrun tests passed.

Ordinary business deletion is soft deletion using nullable UTC `deleted_at`; ordinary access and processing must exclude deleted records. Design active-only uniqueness and relationship semantics explicitly, prevent unintended physical cascades, and test migration, ownership, concurrency and retention. Erasure and purge require separate authorization.

## Optimistic concurrency standard
TECH-002 establishes optimistic concurrency for mutable business entities, with identity and positive Int64 version, atomic owner-scoped SQL writes and centralized 409 errors. Preserve this contract in applicable features after TECH-002 merges. API versions are decimal strings to preserve JavaScript precision; never silently retry stale user writes.

## Template Evolution Policy
At each checkpoint record reusable technical improvements and product-specific exclusions in PROGRESS.md. Never copy product rules, secrets, data or integrations to SuperApp. Cross-repository changes require separate owner authorization and PR; no automatic merges. TEMPLATE-001 is deferred and non-blocking; skip it until explicit owner reactivation. Continue collecting validated patterns while implementing JobPilot features.

## Reference use cases
Follow `src/JobPilot.Application/UseCases/CandidateProfiles` for action-focused direct handlers, explicit HTTP DTO mapping and Application persistence abstractions. Keep one primary type per file, propagate cancellation and keep validation and centralized safe ProblemDetails consistent.

# Decisions
Preserve SuperApp architecture: MVC, Npgsql, SQL migrations, Angular. Authorized discovery only, manual submissions. Checkpoint PRs, owner merge. Existing lowercase architecture.md remains authoritative. Hangfire and AI adapter proposed subject to compatibility and approval. LEGAL-001 pending; license unchanged.

## TECH-002 and template evolution
Use positive Int64 optimistic concurrency for applicable mutable business entities (decimal strings at the HTTP boundary); identity plus expected version, atomic increments, 409 custom exception mapped centrally, no silent retry. TECH-002 intentionally changes PUT/DELETE contracts; preserve soft delete. Validate implementation before promoting generic patterns to SuperApp. Separate authorization and PR for template changes; no JobPilot business rules. LEGAL-001 remains pending.

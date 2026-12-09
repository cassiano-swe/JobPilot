# JobPilot backlog
CP00 and CP01 are merged; subsequent checkpoints are pending. Execute in dependency order, with owner-reviewed PRs.
| ID | Scope | Dependencies |
|---|---|---|
| CP00 | Template bootstrap — merged | None |
| CP01 | Candidate profile — merged | CP00 |
| TECH-001 | Global soft delete policy and retrofit | CP01 |
| CP01-R01 | Candidate profile quality improvement | CP01, TECH-001 |
| CP02 | Resume management | CP01-R01 |
| CP03 | Search profiles | CP01-R01 |
| CP04 | Greenhouse discovery | CP03 |
| CP05 | LinkedIn alert import | CP04 |
| CP06 | Background jobs | CP04 |
| CP07 | Filtering and deduplication | CP03, CP04 |
| CP08 | AI matching | CP02, CP07 |
| CP09 | Application preparation | CP08 |
| CP10 | Application tracking | CP09 |
| CP11 | Angular frontend | CP01–10 |
| CP12 | Release validation | CP00–11 |
| LEGAL-001 | Decide licensing | Owner approval |

## LEGAL-001 — Decide JobPilot licensing
Priority: High. Status: Pending. Owner: Product Owner.
Does not block development; blocks commercial distribution by project policy.
Review inherited GPL-3.0-only, rights to contributions and dependency licenses; obtain legal advice if needed. Record approved decision in docs/DECISIONS.md and update LICENSE and notices only after explicit owner approval. Agents must not change licensing autonomously.

## TECH-001 — Global soft delete policy and retrofit
Priority: High. Status: Pending. Execute before CP01-R01, CP02 and CP03.
All ordinary business DELETE actions must logically delete records, not physically remove them. Retrofit CP01 and audit existing delete paths and cascading foreign keys. Use a nullable UTC deleted_at timestamp (TIMESTAMPTZ); active records have deleted_at IS NULL. Update deletion atomically with owner and active predicates; preserve existing 204/404 behavior. Exclude deleted records from ordinary reads, updates, joins, counts, matching and background processing. Preserve authorization and cancellation. For candidate profiles allow creation of a new active profile after deletion using a partial unique index on user_id WHERE deleted_at IS NULL; retain historical rows and test concurrent creation. Review dependent records and prevent accidental physical cascade; define logical cascade or restriction explicitly. Add a new migration, never edit applied migration 005. Update AGENTS.md, architecture.md, development-guide.md, DOMAIN_MODEL.md, SECURITY.md, ACCEPTANCE_CRITERIA.md and future checkpoint specifications so the rule persists. No restore endpoint unless separately approved. Physical erasure for legally required privacy requests or approved retention/purge workflows is a separate restricted process; soft delete alone is not personal-data erasure. Test retained database rows, hidden deleted data, repeated deletion, cross-owner isolation, recreation, concurrent operations and migration upgrade. Record evidence and open owner-reviewed PR. Preserve LEGAL-001.

## CP01-R01 — Candidate Profile Quality Improvement
Priority: High. Status: Pending. Execute after TECH-001 and before CP02/CP03. Follow docs/specifications/CP01-R01-candidate-profile-quality.md. Preserve HTTP contracts, soft delete and CP11 frontend scope. Establish the reference use-case implementation, focused tests and documented architecture conventions. Owner-reviewed PR required.

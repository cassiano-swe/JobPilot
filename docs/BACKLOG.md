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
Priority: High. Status: Prepared for review on `feature/tech-001-global-soft-delete`. Owner merge required before CP01-R01, CP02 and CP03.
Follow docs/specifications/TECH-001-global-soft-delete.md. Retrofit existing business deletion paths, enforce active-only access, preserve history and uniqueness, add migrations and tests, and establish durable project-wide rules. Owner-reviewed PR required.

## CP01-R01 — Candidate Profile Quality Improvement
Priority: High. Status: Pending. Execute after TECH-001 and before CP02/CP03. Follow docs/specifications/CP01-R01-candidate-profile-quality.md. Preserve HTTP contracts, soft delete and CP11 frontend scope. Establish the reference use-case implementation, focused tests and documented architecture conventions. Owner-reviewed PR required.

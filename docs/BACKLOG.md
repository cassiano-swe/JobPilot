# JobPilot backlog
CP00 is merged; CP01 is in review and subsequent checkpoints are pending. Execute in dependency order, with owner-reviewed PRs.
| ID | Scope | Dependencies |
|---|---|---|
| CP00 | Template bootstrap — merged | None |
| CP01 | Candidate profile — in review | CP00 |
| CP02 | Resume management | CP01 |
| CP03 | Search profiles | CP01 |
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

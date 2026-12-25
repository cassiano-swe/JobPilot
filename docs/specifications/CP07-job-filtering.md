# CP07 — deterministic job filtering
Owner-approved scope, 2026-12-25. Dependencies: CP03 and CP04; CP05 and CP06 are already merged. See [implementation plan](CP07-implementation-plan.md) for normative rules, contracts and acceptance cases.

## Scope
Normalize explicitly available posting metadata from the existing authorized Greenhouse and manual LinkedIn alert inputs. Evaluate each active owned SearchProfile against active owned JobPostings using deterministic rules with Passed, Failed and Unknown outcomes. Consolidate Eligible, Reviewable and Excluded; unknown information alone never excludes. Persist a minimum JobMatch per profile/posting, preserving dismissal and versioned identity. Refresh is explicit and on-demand; listing is read-only.

- POST /api/search-profiles/{id}/matches/refresh: materialize or re-evaluate matches from local persistence only.
- GET /api/search-profiles/{id}/matches: paginate, filter and report retained results.
- POST /api/matches/{id}/dismiss: persist the owner-scoped dismissal using the expected match version.

Preserve existing source/external-id idempotency; cross-source grouping/deduplication is explicitly deferred (TECH-006). No cross-source merges or deletion. TECH-004 tracks further JobMatch evolution beyond the minimum and mandatory CP08–CP10 requirements; TECH-005 tracks automatic refresh. Neither blocks CP08. No AI, score computation, Resume content processing, new external permissions, network fetch during refresh, Angular business UI or new scheduler.

## Rule summary
Target title and required skills use conservative literal, boundary-aware matching; absent evidence is Unknown. Only confirmed restrictive geography, non-remote work when RemoteOnly, known nonmatching salary currency, comparable below-minimum salary, or known excessive posting age excludes. No currency or pay-period conversion. Same-currency incomparable/missing pay period remains Unknown. Different explicit currency fails a configured salary preference; users may create separate profiles. See the implementation plan for the supported vocabulary, range rules and exact reason codes.

## Persistence and delivery
Apply AGENTS.md, DOMAIN_MODEL.md and the TECH-001/TECH-002 conventions. Explicit controller DTOs, direct handlers, FluentValidation, parameterized Npgsql, restrictive same-owner relationships, active-only reads and database uniqueness, atomic positive Int64 versioning and decimal-string HTTP versions. Add immutable business migrations after 013 (never modify applied scripts). Preserve provider ingestion contracts, cancellation and safe ProblemDetails. Run unit/integration tests on disposable PostgreSQL, required build/Angular/Compose checks and independent review before owner merge. Record actual evidence and limitations in PROGRESS.md; never claim unrun tests passed. No implementation is authorized on the documentation branch.

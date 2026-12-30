# JobPilot backlog
CP00, CP01, TECH-001, TECH-002, CP01-R01, CP02, CP03, CP04 and CP05 are merged. CP06 is merged (PR #18); CP07 implementation is in PR #20; independent final review and owner merge remain outstanding. TEMPLATE-001 is deferred by the owner and non-blocking. Execute in dependency order, with owner-reviewed PRs.
| ID | Scope | Dependencies |
|---|---|---|
| CP00 | Template bootstrap — merged | None |
| CP01 | Candidate profile — merged | CP00 |
| TECH-001 | Global soft delete policy and retrofit — merged | CP01 |
| TECH-002 | Global optimistic concurrency control — merged (PR #8) | TECH-001 |
| CP01-R01 | Candidate profile quality improvement — merged (PR #9) | TECH-002 |
| CP02 | Resume management — merged (PR #11) | CP01-R01 |
| CP03 | Search profiles — merged (PR #13) | CP01-R01, CP02 |
| CP04 | Greenhouse discovery — merged (PR #14) | CP03 |
| CP05 | LinkedIn alert import — merged (PR #15) | CP04 |
| CP06 | Background jobs — merged (PR #18) | CP04 |
| CP07 | Deterministic filtering, explicit refresh and minimum JobMatch | CP03, CP04 |
| CP08 | AI matching | CP02, CP07 |
| CP09 | Application preparation | CP08 |
| CP10 | Application tracking | CP09 |
| CP11 | Angular frontend | CP01–10 |
| CP12 | Release validation | CP00–11 |
| SEC-001 | Isolate public PDF parsing | CP02; before public upload |
| SEC-002 | Hangfire dashboard production security review | CP06; review before production |
| TECH-003 | Job discovery execution feedback — non-blocking | CP06 |
| TECH-004 | Further JobMatch model evolution — deferred, non-blocking | CP07 |
| TECH-005 | Automated JobMatch refresh — deferred, non-blocking | CP07, CP06 |
| TECH-006 | Conservative cross-source deduplication — deferred, non-blocking | CP07 |
| TEMPLATE-001 | SuperApp evolution — deferred, non-blocking | CP01-R01; explicit owner reactivation |
| LEGAL-001 | Decide licensing | Owner approval |

## LEGAL-001 — Decide JobPilot licensing
Priority: High. Status: Pending. Owner: Product Owner.
Does not block development; blocks commercial distribution by project policy.
Review inherited GPL-3.0-only, rights to contributions and dependency licenses; obtain legal advice if needed. Record approved decision in docs/DECISIONS.md and update LICENSE and notices only after explicit owner approval. Agents must not change licensing autonomously.

## TECH-001 — Global soft delete policy and retrofit
Priority: High. Status: Merged (PR #6).
Follow docs/specifications/TECH-001-global-soft-delete.md. Retrofit existing business deletion paths, enforce active-only access, preserve history and uniqueness, add migrations and tests, and establish durable project-wide rules. Owner-reviewed PR required.

## CP01-R01 — Candidate Profile Quality Improvement
Priority: High. Status: Merged (PR #9). Follow docs/specifications/CP01-R01-candidate-profile-quality.md. Preserve TECH-002 HTTP contracts, optimistic concurrency, soft delete and CP11 frontend scope. Establish the reference use-case implementation, focused tests and documented architecture conventions. Owner-reviewed PR required.

## TECH-002 — Global Optimistic Concurrency Control
Priority: High. Status: Merged (PR #8). Follow docs/specifications/TECH-002-optimistic-concurrency.md.

## TEMPLATE-001 — SuperApp evolution
Deferred by owner on 2026-12-14; no target date. Does not block CP02, CP03 or subsequent JobPilot checkpoints. Skip until explicitly reactivated by the owner. Continue recording reusable patterns in PROGRESS.md. Before template promotion, add pooling-enabled rollback/reuse coverage (MaxPoolSize=1) and review documented pre-commit fault-injection limitations. Follow docs/specifications/TEMPLATE-001-superapp-evolution.md; separate authorization and PR required. No automatic cross-repository edits.

## SEC-001 — Isolate public PDF parsing
Required before Resume upload is exposed to untrusted public users; does not block CP02 in its current provisioned development scope. Move parsing to a separately killable worker/process with OS CPU and memory limits, a hard timeout and bounded queue/concurrency. Preserve the existing byte, page and extracted-text limits. Requires an owner-reviewed design and PR before public exposure.

## SEC-002 — Hangfire dashboard production security
Priority: High. Status: Pending. Depends on CP06. Review before production; production dashboard exposure is prohibited until separately approved security controls are implemented and reviewed. CP06 exposes the dashboard only in local Development. The review may retain the dashboard disabled in production; it need not enable it. Does not block subsequent development checkpoints. See [specification](specifications/SEC-002-hangfire-dashboard-production-security.md).

## TECH-003 — Job discovery execution feedback
Priority: Low. Status: Pending. Depends on CP06. Improve the manual discovery response to distinguish processed, failed and lock-skipped sources. Preserve the existing CP04 HTTP contract until a separately reviewed change. Does not block later checkpoints or production deployment. See [specification](specifications/TECH-003-job-discovery-execution-feedback.md).

## TECH-004 — Further JobMatch model evolution
Status: Deferred by owner, 2026-12-25; priority and target date TBD. Depends on CP07. CP07 implements the minimum persisted, owner-scoped, versioned match, filter evidence and dismissal. Review further persistence/model enhancements only with separately approved requirements, migration and API compatibility design; no speculative fields. This item does not postpone CP08's required AI score, structured evidence, fingerprint/cache, exact ResumeVersion reference or CP09–CP10 historical requirements. Non-blocking for subsequent checkpoints.

## TECH-005 — Automated JobMatch refresh
Status: Deferred by owner, 2026-12-25; priority and target date TBD. Depends on CP07 and CP06. Evaluate Hangfire-based processing after successful discovery/import and reprocessing on profile/criteria changes or age expiry. Require separately reviewed trigger, bounded scheduling, recovery, concurrency/manual overlap, idempotency, owner isolation, safe logs and tests. No extra provider requests. CP07 stays explicit on-demand; no new background jobs or automatic hooks. Non-blocking.

## TECH-006 — Conservative cross-source deduplication
Status: Deferred by owner, 2026-12-25; priority and target date TBD. Depends on CP07. Preserve CP04/CP05 source/external identity idempotency. Separately design conservative owner-scoped grouping only from strong evidence (shared verified recruitment identity or equivalent canonical URL), retain original postings/sources, avoid false merges, address dismissal/group membership and stable downstream references. No grouping, fuzzy/AI merge or data deletion in CP07. Test true duplicates, false merges, missing evidence, ownership, history and replay. Non-blocking.

# Progress

## CP00 — Project Bootstrap

Branch: `feature/cp00-project-bootstrap`; PR: #2. Status: merged (PR #2).

- Renamed the solution, projects, namespaces, frontend and configuration to JobPilot; removed the percentage example. The existing demo account credentials remain intentionally unchanged for compatibility. LICENSE and the existing user migration remain unchanged.
- Added the correctly named `.env.example` and a GitHub Actions workflow. Branch protection is an owner-controlled repository setting and has not been changed.
- `dotnet test JobPilot.sln`: passed 59 tests, including 13 integration tests with disposable PostgreSQL. `dotnet build JobPilot.sln --no-restore`: passed, zero warnings/errors. An earlier concurrent build failed due to a file lock; the sequential retry passed.
- `npm ci`: passed outside the sandbox after its native esbuild process was denied inside it. npm reported 17 audit findings (15 moderate, one high, one critical). `npm run build`: passed. `npm test -- --watch=false --browsers=ChromeHeadless`: passed 17 tests.
- Reviewed the rename, configuration, removed route, authentication boundaries, migration and license changes; no new schema or ownership endpoints were introduced. Delegated agents could not access repository tools, so review was performed by the implementer, not independently.
- `docker compose -p jobpilot-cp00 --env-file /tmp/jobpilot-cp00.env up -d --build --wait`: passed. `docker compose -p jobpilot-cp00 --env-file /tmp/jobpilot-cp00.env ps`: both APIs up; PostgreSQL and web healthy. The isolated project remains running.
- LEGAL-001 remains pending and does not block development. Next: owner reviews and merges CP00 before CP01.

- Follow-up review: compared the original tracked SuperApp files and projects with their JobPilot replacements; authentication, authorization, persistence, middleware and test infrastructure were retained, and only the scoped percentage demonstration was removed. Removed twelve empty, untracked legacy directory trees from the workspace; no tracked SuperApp project paths remain. CP00 now explicitly prohibits duplicate legacy projects.
- Revalidation: `dotnet restore JobPilot.sln`, `dotnet build JobPilot.sln --no-restore`, and `dotnet test JobPilot.sln --no-build` passed (59 tests); `npm ci`, `npm run build`, and `npm test -- --watch=false --browsers=ChromeHeadless` passed (17 tests). The isolated Compose `up -d --build --wait` and `ps` passed. npm again reported 17 audit findings (15 moderate, one high, one critical).

## CP01 — Candidate profile

Branch: `feature/cp01-candidate-profile`; merged in main as PR #3.

- CP00 confirmed merged in main at `781a450`; clean starting tree, no tracked obsolete SuperApp projects or percentage example. CP00's recorded Compose and test evidence is above; current regression results are below. LEGAL-001 remains pending and LICENSE is unchanged.
- Added authenticated owner-scoped CRUD, bounded full name, headline, location and summary, and server-generated identity and UTC timestamps. Migration 005 adds a unique user FK and cascading deletion. API contract and manual migration instructions are in README; the domain fields are documented in DOMAIN_MODEL.
- `dotnet test JobPilot.sln -m:1` passed 60 tests including 14 integration tests using disposable PostgreSQL. An initial sandboxed test run was blocked by socket permissions; the authorized outside-sandbox run passed. Restore and build were included; a previous standalone build passed with a warning that was subsequently fixed.
- `npm ci`, `npm run build`, and `npm test -- --watch=false --browsers=ChromeHeadless` passed, including 18 frontend tests. npm reports 17 audit findings (15 moderate, one high, one critical), unchanged from CP00. An initial test overlapped installation and failed; the sequential retry passed.
- Implementer reviewed SQL parameterization and ownership, validation, JWT subject handling, cancellation propagation, route matcher, safe logging, migration and license diff; no independent review was available. The integration test exercises 400, 409, 404 and isolation; cancellation is propagated through handlers and database calls but is not separately integration-tested.
- `dotnet build JobPilot.sln --no-restore -m:1` passed with zero warnings/errors. `docker compose -p jobpilot-cp01 --env-file /tmp/jobpilot-cp00.env up -d --build --wait` and `ps` passed: APIs running, PostgreSQL and web healthy. The isolated stack remains running; migrations are applied manually as documented.

## TECH-001 — Global soft delete

Branch: `feature/tech-001-global-soft-delete`; merged (PR #6).

- Migration 006 retains profile history, enforces one active profile per owner, and restricts physical user deletion. Profile reads, updates and deletes are owner-scoped and active-only; recreation creates a new identity. User authentication has no deletion path and retains its existing activation and email semantics. The table and relationship audit and concurrency outcomes are recorded in architecture.md.
- `dotnet test JobPilot.sln -m:1` passed 63 tests including 17 disposable PostgreSQL integration tests. `dotnet build JobPilot.sln --no-restore -m:1` passed with zero warnings and errors after fixing an analyzer warning. Migration upgrade and fresh installation, retained history, ownership, duplicate creation and restrictive FK are covered. The concurrent update/delete test checks the invariant but does not force a particular lock ordering; cancellation is propagated but not newly tested.
- `npm ci`, `npm run build` and `npm test -- --watch=false --browsers=ChromeHeadless` passed (18 tests). npm reported 20 audit findings (18 moderate, one high and one critical); no dependency upgrades were made.
- Implementer self-review checked parameterized SQL, ownership, active predicates, cancellation, FK and unique index, API contracts and immutable migration. Existing multi-type candidate-profile application code and shared handler predate this change and are scheduled for CP01-R01; no new C# types were added to that file. Independent review was not available.
- Isolated Compose `up -d --build --wait` and `ps` passed: APIs running, PostgreSQL and web healthy. Applied migrations 004, 005 and 006 successfully to its fresh database; the isolated stack remains running. Initial sandboxed Compose attempt was denied Docker socket access; the authorized retry passed.

Independent static review of PR #6 confirmed successful GitHub CI; no independent local execution. Follow-up: deterministic concurrency tests and stronger database invariants in TECH-002/CP01-R01. npm audit findings remain open for separate investigation.

## TECH-002 — Optimistic concurrency

Branch: `feature/tech-002-optimistic-concurrency`; status: merged (PR #8).

- Migration 007 adds positive BIGINT profile versions, including retained history. Writes lock the active owner/id row, validate its expected version, and perform a conditional atomic increment; old identities cannot modify replacements. HTTP versions are decimal strings. Central middleware maps concurrency conflicts; API validation, not-found and duplicate errors are traceable and distinct.
- `dotnet test JobPilot.sln -m:1` passed 68 tests, including 22 PostgreSQL integration tests. An earlier run exposed a migration test using the current repository before migration 007; fixed by querying the 006 schema directly and reran successfully. Tests cover simultaneous same-version updates and update/delete; both outcomes are also tested in controlled sequential order, but lock scheduling is not explicitly synchronized. Cancellation is tested with a pre-cancelled token, not an in-flight query.
- `npm ci`, `npm run build`, and `npm test -- --watch=false --browsers=ChromeHeadless` passed (18 tests). npm reports 20 audit findings (18 moderate, one high, one critical), unchanged from TECH-001.
- Isolated Compose build and `up -d --build --wait` passed, with all services healthy. Fresh migrations 004–007 were applied successfully; the isolated stack remains running on separate localhost ports.
- Implementer self-review covered ownership, parameterized SQL, lock classification, cancellation, ProblemDetails, migration immutability and Clean Architecture; no independent review was available. Existing shared profile handler remains scheduled for CP01-R01. No new Domain or Application framework dependency was introduced.
- Reusable candidates for TEMPLATE-001: identity/version conditional writes, transaction-locked classification, decimal-string HTTP versions, safe centralized conflict mapping, and concurrency/migration test patterns. Exclude Candidate Profile rules, data and integrations; do not change SuperApp without separate authorization.
- Follow-up: added update/delete tests for both lock orders, observing the PostgreSQL blocking relationship before committing the first transaction. The first write is issued directly in the test transaction; the competing write exercises the repository. `dotnet test tests/Integration/JobPilot.IntegrationTests/JobPilot.IntegrationTests.csproj -m:1 --filter FullyQualifiedName~CandidateProfileConcurrencyTests` passed all 6 cases outside the sandbox; the sandboxed attempt could not open the test runner socket. The observed lock-wait technique is a reusable testing candidate; profile-specific behavior remains excluded from SuperApp.

## Next planned work
CP02 — Resume Management is next. Owner explicitly deferred TEMPLATE-001 on 2026-12-14; it is non-blocking and requires explicit reactivation. LEGAL-001 remains pending.

## CP01-R01 — Candidate Profile quality

Branch: `feature/cp01-r01-candidate-profile-quality`; status: merged (PR #9). TECH-002 is merged into main as PR #8.

- Split direct handlers by action and moved the persistence contract to Application abstractions. Kept the profile as an Application read model and documented normalization. The Web API middleware maps missing and duplicate outcomes alongside existing concurrency and validation errors. Simplified repository read/create parameter binding while retaining locked owner/id/version writes and active-only predicates. No migrations or license changes.
- `dotnet test JobPilot.sln -m:1` passed 88 tests, including 24 PostgreSQL integration tests. Initial focused sandbox runs failed to open the test runner socket; the complete authorized retry passed. Tests cover validator boundaries, focused handler delegation, retained history, active count, cross-owner access, migration upgrades and controlled update/delete lock order. Cancellation is propagated and tested with pre-cancelled tokens, not an in-flight database operation.
- `npm ci`, `npm run build` and `npm test -- --watch=false --browsers=ChromeHeadless` passed (18 tests); Karma required an authorized retry outside the sandbox. npm reported 20 existing audit findings (18 moderate, one high, one critical).
- Isolated Compose build and `up -d --build --wait` passed; `ps` showed services running and PostgreSQL and web healthy. Applied migrations 004–007 to its new database. The isolated stack remains running.
- Implementer self-review checked layer direction, focused handlers, parameterized SQL, cancellation, exception mapping, ownership, soft deletion and concurrency. No independent review was available.
- TEMPLATE-001 candidates: action-focused handlers, persistence boundaries, centralized safe error mapping, active-only database invariants and deterministic lock-order tests. Exclude Candidate Profile fields, validation rules, data and integrations. No SuperApp changes; separate owner authorization and PR remain required.

### CP01-R01 review follow-up

- Addressed the five review findings: handlers classify missing and duplicate results; exceptions have default messages; transactional locking/version checks and write execution are separated; history assertions compare the retained row before and after unauthorized writes. HTTP scenarios now run with isolated databases per scenario.
- Added PostgreSQL tests for missing and stale writes, update errors, an AFTER UPDATE trigger failure, and cancellation during an observed row-lock wait. They verify unchanged values and version, no remaining test sessions with pooling disabled, and a subsequent successful write. The trigger fails inside the update statement after row modification; there is no injected failure between a successful statement and commit. A lost connection during commit has an inherently uncertain outcome; reconcile rather than retry blindly.
- `dotnet test JobPilot.sln -m:1` passed 98 tests, including 34 integration tests, before extracting the shared HTTP test setup. `dotnet test tests/Integration/JobPilot.IntegrationTests/JobPilot.IntegrationTests.csproj -m:1 --filter FullyQualifiedName~CandidateProfileTests` passed all 6 HTTP scenarios after extracting the shared setup. No frontend or schema changes in this follow-up; previous Angular, Compose and migration results remain recorded above. npm findings and LEGAL-001 remain pending.

### Owner decision and independent follow-up

- PR #9 merged on 2026-12-11 (merge commit 79351e0). Independent static follow-up review of beb8c61 recommended approval with non-blocking caveats; backend/frontend CI succeeded. Reviewer did not independently run tests.
- Owner deferred TEMPLATE-001 on 2026-12-14. Continue CP02, then CP03 and subsequent checkpoints in dependency order. Preserve reusable patterns and exclusions. Before template promotion, add pooling-enabled rollback/reuse coverage (MaxPoolSize=1); document remaining post-statement/pre-commit test limitations. No SuperApp changes authorized.

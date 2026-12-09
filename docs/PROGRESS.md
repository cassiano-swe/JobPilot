# Progress

## CP00 — Project Bootstrap

Branch: `feature/cp00-project-bootstrap`; PR: #2. Status: in review; owner merge required before CP01.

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

Branch: `feature/cp01-candidate-profile`; status: in review, owner merge required.

- CP00 confirmed merged in main at `781a450`; clean starting tree, no tracked obsolete SuperApp projects or percentage example. CP00's recorded Compose and test evidence is above; current regression results are below. LEGAL-001 remains pending and LICENSE is unchanged.
- Added authenticated owner-scoped CRUD, bounded full name, headline, location and summary, and server-generated identity and UTC timestamps. Migration 005 adds a unique user FK and cascading deletion. API contract and manual migration instructions are in README; the domain fields are documented in DOMAIN_MODEL.
- `dotnet test JobPilot.sln -m:1` passed 60 tests including 14 integration tests using disposable PostgreSQL. An initial sandboxed test run was blocked by socket permissions; the authorized outside-sandbox run passed. Restore and build were included; a previous standalone build passed with a warning that was subsequently fixed.
- `npm ci`, `npm run build`, and `npm test -- --watch=false --browsers=ChromeHeadless` passed, including 18 frontend tests. npm reports 17 audit findings (15 moderate, one high, one critical), unchanged from CP00. An initial test overlapped installation and failed; the sequential retry passed.
- Implementer reviewed SQL parameterization and ownership, validation, JWT subject handling, cancellation propagation, route matcher, safe logging, migration and license diff; no independent review was available. The integration test exercises 400, 409, 404 and isolation; cancellation is propagated through handlers and database calls but is not separately integration-tested.
- `dotnet build JobPilot.sln --no-restore -m:1` passed with zero warnings/errors. `docker compose -p jobpilot-cp01 --env-file /tmp/jobpilot-cp00.env up -d --build --wait` and `ps` passed: APIs running, PostgreSQL and web healthy. The isolated stack remains running; migrations are applied manually as documented.

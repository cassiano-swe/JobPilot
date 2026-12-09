# Progress

## CP00 — Project Bootstrap

Branch: `feature/cp00-project-bootstrap`; PR: pending creation. Status: in review; owner merge required before CP01.

- Renamed the solution, projects, namespaces, frontend and configuration to JobPilot; removed the percentage example. The existing demo account credentials remain intentionally unchanged for compatibility. LICENSE and the existing user migration remain unchanged.
- Added the correctly named `.env.example` and a GitHub Actions workflow. Branch protection is an owner-controlled repository setting and has not been changed.
- `dotnet test JobPilot.sln`: passed 59 tests, including 13 integration tests with disposable PostgreSQL. `dotnet build JobPilot.sln --no-restore`: passed, zero warnings/errors. An earlier concurrent build failed due to a file lock; the sequential retry passed.
- `npm ci`: passed outside the sandbox after its native esbuild process was denied inside it. npm reported 17 audit findings (15 moderate, one high, one critical). `npm run build`: passed. `npm test -- --watch=false --browsers=ChromeHeadless`: passed 17 tests.
- Reviewed the rename, configuration, removed route, authentication boundaries, migration and license changes; no new schema or ownership endpoints were introduced. Delegated agents could not access repository tools, so review was performed by the implementer, not independently.
- `docker compose -p jobpilot-cp00 --env-file /tmp/jobpilot-cp00.env up -d --build --wait`: passed. `docker compose -p jobpilot-cp00 --env-file /tmp/jobpilot-cp00.env ps`: both APIs up; PostgreSQL and web healthy. The isolated project remains running.
- LEGAL-001 remains pending and does not block development. Next: owner reviews and merges CP00 before CP01.

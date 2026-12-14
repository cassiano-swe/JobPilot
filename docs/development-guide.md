# Development guide

Introduce a domain only when its requirements are supplied. Put domain rules, entities and value objects in Domain; put feature-organized inputs, outputs, validation and handlers in Application. Define a focused persistence interface in Application when a use case requires one, then implement it in Infrastructure with Npgsql and parameterized ADO.NET. Register dependencies at the APIs' composition roots. Controllers bind presentation DTOs, map inputs and outputs explicitly, and call handlers directly. Document real endpoints with response metadata and Swagger; add only justified exception mappings to both middleware implementations and tests.

Put versioned SQL in `database/migrations` when schema requirements exist. Keep scripts immutable once applied, review ordering and rollback needs, and select an explicit deployment execution process before use. Seeds belong in `database/seeds`; no execution mechanism is provided.

For every business table and relationship, design soft deletion, active-only queries, uniqueness, indexes and logical cascade or restriction before adding deletion. Use atomic owner-scoped writes and parameterized SQL; never overwrite a deletion timestamp on repeat deletion. Test upgrades from the preceding migration and fresh installs, isolation, retained history and concurrency. Technical artifacts require an explicit applicability decision; purge and erasure are separately authorized processes.

Apply `004_create_users.sql` after verifying the local schema. Use synthetic hashes for persistence tests and keep Npgsql parameter logging disabled for this data source.

Provision the demo account manually using the seed under `database/seeds` on verified local development PostgreSQL. The credential is public. A repeat preserves the existing account, so investigate a failed demo login without resetting an existing user's hash or activation. Both APIs require the matching JWT settings described in the README. Keep credentials, hashes and tokens out of logs and use isolated keys in tests.

Add Angular feature folders under `src/app/features`, shared UI under `shared`, cross-cutting services under `core`, and layout components under `layouts`. Configure API URLs for each deployment. Do not embed secrets in frontend files.

With APIs running on the host, start Angular using `npm start` from `src/Presentation/JobPilot.Web`. The development proxy maps `/identity-api/` to port 5102 and `/business-api/` to port 5101. Compose uses the same browser paths and Nginx service targets on port 8080. When introducing a protected business endpoint for the UI, update the explicit route matcher in `core/config/api-config.ts` and cover the new boundary with HTTP tests.

From the repository root, `docker compose up -d --build --wait` starts the full stack, including the Angular build at `http://localhost:4200/login`. To rebuild just the frontend with both APIs already running, use `docker compose up -d --build --no-deps --wait web`.

For mutable business entities, persist positive BIGINT version 1 and require identity and expected version on writes. Atomically increment on updates and soft deletion; classify missing versus stale under a lock or equivalent atomic mechanism. Propagate cancellation. Return versions as decimal strings at the HTTP boundary to preserve Int64 precision in JavaScript. Never silently retry user edits.

Use the Candidate Profile use cases as the reference: separate direct handlers by action, keep one primary type per file, use focused persistence interfaces under Application/Abstractions/Persistence, validate writes at the application boundary, and map explicit DTOs at the HTTP boundary. Keep cancellation and owner identity throughout. Central middleware maps expected exceptions to safe, traceable ProblemDetails. Shared data models and validators are appropriate where the same fields and rules are used by multiple actions; avoid empty wrappers.

For resume uploads, accept multipart `name` and `file`, enforce the request and file bounds before parsing, validate the PDF signature and extraction limits, and discard source bytes after extraction. Corrections are JSON writes that append immutable text revisions; they must never overwrite revision rows or silently retry a stale aggregate version. Keep list responses metadata-only and bounded with limit/offset pagination.

# JobPilot

JobPilot is a template with a .NET backend, an Angular frontend, PostgreSQL, JWT authentication and Docker Compose.

See the [architecture](docs/architecture.md), [development guide](docs/development-guide.md), and [testing strategy](docs/testing-strategy.md).

## Layout

`src/JobPilot.Domain` and `src/JobPilot.Application` contain the inner layers; `src/Infrastructure` provides technical adapters; `src/Presentation` contains both APIs and Angular. `tests/Unit` and `tests/Integration` separate test boundaries. `database` reserves migration and seed directories.

## Prerequisites and configuration

Install .NET 10 SDK, Node.js 22 and npm, Docker and Docker Compose. Copy `.env.example` to `.env` and supply local secrets. The signing key is Base64 text representing at least 32 random bytes. Compose reads `.env` from the project directory. Host-run .NET processes require environment variables or .NET user secrets configured separately. For example, configure both host-run APIs from the same shell:

```sh
export Jwt__Issuer='local-issuer'
export Jwt__Audience='local-audience'
export Jwt__SigningKey="$(openssl rand -base64 32)"
export Jwt__AccessTokenLifetimeSeconds=1800
export ConnectionStrings__Postgres='Host=localhost;Port=5432;Database=jobpilot;Username=jobpilot;Password=<your-local-password>'
```

Both APIs require the same issuer, audience and key at startup, including in Development. Replace any older plain-text key in both hosts together. For Compose, assign the output of `openssl rand -base64 32` to `JWT_SIGNING_KEY` in the ignored `.env` file. Never commit a real key. Explicit local CORS origins can be configured with `Cors__Origins__0=http://localhost:4200`.

## Run with Docker Compose

```sh
docker compose up -d --build --wait
docker compose ps
```

Compose builds Angular from the npm lockfile and starts its Nginx container as the `web` service. Open `http://localhost:4200/login`. No host-side npm process is needed. Nginx forwards `/business-api/` and `/identity-api/` to the `api` and `identity-api` services on port 8080. With `--wait`, Compose waits for `web` to serve the SPA and reach both API health endpoints through Nginx.

The business and Identity APIs are also available directly at `http://localhost:5101` and `http://localhost:5102`. Both use `postgres:5432` inside the Compose network and share the JWT settings from `.env`. Compose defaults to Development so Swagger is available. Set `ASPNETCORE_ENVIRONMENT` to override it. All published ports bind to localhost. Before the first login, apply the pending migrations and provision the demo account using the procedures below.

For the connection string assembled by Compose, avoid semicolons in database values or use a suitably escaped Npgsql connection string configuration.

## Run applications on the host

Start only the database with `docker compose up -d postgres`, then use separate terminals for the following commands:

```sh
dotnet restore JobPilot.sln
dotnet build JobPilot.sln
dotnet test JobPilot.sln
dotnet run --project src/Presentation/JobPilot.WebApi --launch-profile http
dotnet run --project src/Presentation/JobPilot.IdentityApi --launch-profile http
cd src/Presentation/JobPilot.Web
npm ci
npm start
```

Run long-lived commands in separate terminals. The business API is at `http://localhost:5101` with Swagger at `http://localhost:5101/swagger`. The Identity API is at `http://localhost:5102` with Swagger at `http://localhost:5102/swagger`. Each exposes `/health`. Open the frontend at `http://localhost:4200`. The Angular development proxy forwards `/business-api/` and `/identity-api/` to the corresponding loopback hosts, removing the prefix. The browser uses the same origin for the SPA and its API calls, so this setup requires no CORS changes. Use the existing explicit origin configuration for separate cross-origin clients. The local APIs listen over HTTP.

## Frontend Login Instructions

This account is public and intended only for local development and demonstrations. Never use these credentials in production.

1. Start PostgreSQL, apply `database/migrations/004_create_users.sql`, apply `database/seeds/001_create_demo_user.sql`, and start IdentityApi and WebApi as described above.
2. Start Angular with `cd src/Presentation/JobPilot.Web && npm ci && npm start`, then open `http://localhost:4200/login`.
3. Enter Email: `demo@superapp.example` and Password: `SuperApp@2026!`.
4. Click **Sign in**. Verify navigation to the authenticated dashboard.
5. Use **Logout** to end the local session. A full page reload also requires login again because the access token is held only in memory.

With Docker Compose, start the stack using `docker compose up -d --build --wait`, run the migration and seed commands below, and use the same URL and login steps. The password is documented only for this public demo account and is not embedded in Angular source or configuration.

## Operations and limitations

Built-in logging is configured in each API's appsettings files and can be overridden with environment variables, e.g. `Logging__LogLevel__Default`. Request completion logs contain a route template, status, elapsed time and trace identifier, but no bodies, query strings or authorization data. Handled errors return `application/problem+json` with a trace identifier and generic unexpected-error details. Request cancellation is propagated.

The business API hosts the CP06 Hangfire server. Its technical tables are automatically installed and upgraded in the isolated PostgreSQL `hangfire` schema; the configured database role therefore needs `CREATE` permission for initial provisioning and schema-update privileges for package upgrades. This is separate from the manually applied immutable business migrations. Backup and retention policy must include the schema when persisted background-job recovery is required.

Migrations run manually. The health checks indicate API process health, not database readiness. The containerized frontend uses Nginx to route its API paths to the Compose services. Docker/Testcontainers requires a working Docker daemon. Future migration scripts must be reviewed and executed through a separately chosen deployment process.

## Database migrations

On a fresh local Compose database, apply migrations 004 through 019 in ascending order before provisioning the demo account. On an existing database, inspect the schema first and apply only pending migrations in order. If migrations through 013 are already applied, start at 014. Do not reapply previously applied migrations.

```sh
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/004_create_users.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/005_create_candidate_profiles.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/006_candidate_profile_soft_delete.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/007_candidate_profile_version.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/008_create_resumes.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/009_resume_default.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/010_create_search_profiles.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/011_create_job_sources.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/012_job_discovery_order.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/013_linkedin_alert_imports.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/014_job_filtering.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/015_job_hiring_eligibility_exclusivity.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/016_job_posting_owner_keyset_index.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/017_job_posting_source_keyset_index.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/018_invalidate_legacy_linkedin_title_matches.sql
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/migrations/019_invalidate_unverified_linkedin_title_matches.sql
```

## User persistence

The User domain holds a generated UUID, a trimmed name of up to 200 characters, a normalized email of up to 254 characters, a previously generated password hash, and an activation flag that defaults to true. Email is trimmed and lowercased using invariant rules for both creation and lookup. Reconstitution preserves stored values, including activation and the exact hash.

PostgreSQL stores these fields as `id UUID`, `name VARCHAR(200)`, `email VARCHAR(254)`, `password_hash TEXT`, and `active BOOLEAN`. The scoped repository inserts through the existing Npgsql data source and reads by normalized email. The database's `uq_users_email` constraint allows only one insert when concurrent writes use the same normalized email. The application exception for a duplicate contains no submitted values.

Treat password hashes as sensitive. Keep them out of logs, diagnostics and API responses. Public registration remains out of scope.

## Backend authentication

After applying migrations, provision the demonstration account **only in an isolated local development database**. The password is publicly known. The seed stores its generated hash and preserves existing accounts with the same email.

```sh
docker compose exec -T postgres sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"' < database/seeds/001_create_demo_user.sql
```

The demonstration credentials are `demo@superapp.example` and `SuperApp@2026!`. Sign in through the Identity API or the frontend. The login response returns an access token, token type and expiry with `Cache-Control: no-store`. Invalid credentials and inactive or missing accounts return the same 401.

The Web API validates JWTs and applies an authentication fallback policy to new endpoints. Health is anonymous. The hosts share a symmetric key and tokens remain valid until expiry. Login rate limiting and public registration are not implemented.

## Angular authentication

`/login` is public and `/dashboard` is private. The root and unknown paths lead to the dashboard for an active session or to sign-in otherwise. The frontend keeps the access token in memory, so a full reload requires a new login. An expired session returns to sign-in even when idle. Sign-out clears the local session. An issued JWT remains usable until server-side expiration.

The interceptor sends access tokens only to the configured same-origin Candidate Profile, Resume, Search Profile, Jobs, and Job Discovery API routes. Its exact-path and child-path matching is covered by tests so similarly prefixed and external URLs do not receive credentials.

## Tests

Run `dotnet test JobPilot.sln` from the repository root. Integration tests use Docker and disposable PostgreSQL containers. From `src/Presentation/JobPilot.Web`, run `npm ci`, `npm run build`, and `npm test -- --watch=false --browsers=ChromeHeadless` with Chrome installed.

## License

This project is licensed under the GNU General Public License, version 3 only (GPL-3.0-only). See [LICENSE](LICENSE) for the full text.

## Candidate profile API

Authenticated requests to `/api/candidate-profile` operate only on the JWT owner's active profile. Apply migrations through 007. POST accepts `{"fullName":"Candidate","headline":"Engineer","location":"Remote","summary":"Experience"}`; the full name is required (maximum 200 characters), headline and location are optional (maximum 200), and summary is optional (maximum 4000). A successful POST returns 201 with an object such as `{"id":"9b4a02fc-9949-4fe7-b769-8bb4dc39f907","version":"1","fullName":"Candidate","headline":"Engineer","location":"Remote","summary":"Experience","createdAt":"2026-01-01T00:00:00+00:00","updatedAt":"2026-01-01T00:00:00+00:00"}`. GET and successful PUT return the same shape.

PUT replaces all fields and requires the observed identity and version: `{"id":"9b4a02fc-9949-4fe7-b769-8bb4dc39f907","version":"1","fullName":"Updated","headline":null,"location":null,"summary":null}`. DELETE uses query parameters, for example `DELETE /api/candidate-profile?id=9b4a02fc-9949-4fe7-b769-8bb4dc39f907&version=2`, and returns 204. Versions are positive Int64 decimal **strings** in JSON and query parameters to preserve precision in JavaScript; do not convert them to JavaScript numbers. POST ignores client-supplied identity and version. Missing or invalid identity/version yields 400 `VALIDATION_ERROR`; a stale version of the same active owned profile yields 409 `CONCURRENCY_CONFLICT`; a missing, deleted, wrong-owner or different identity yields 404 `RESOURCE_NOT_FOUND`. Duplicate POST returns 409 `CANDIDATE_PROFILE_ALREADY_EXISTS`. Errors include `traceId`. On conflict, refresh and ask the user to reconcile changes; never automatically retry a stale write. DELETE retains history and recreation creates a new identity.

## Resume API

Apply migrations through 009. Authenticated `POST /api/resumes` accepts `multipart/form-data` fields `name` and `file`. The name is required and at most 200 characters. The file must be a PDF no larger than 10 MiB; extraction is limited to 200 pages and 200,000 characters. Malformed or unsupported PDFs return 400, and PDFs without actionable text return 422. The original PDF is discarded after local extraction. Creating a resume does not make it the default.

`GET /api/resumes?limit=50&offset=0` returns bounded metadata summaries; limit must be 1–100 and offset nonnegative. `GET /api/resumes/{id}` returns the current text and metadata. Both expose `isDefault`, `currentVersionId`, and the decimal-string `currentRevisionNumber`. `PUT /api/resumes/{id}` accepts `{"version":"1","name":"Corrected resume","text":"Corrected truthful text"}`. A normalized text change appends exactly one immutable revision; a name-only change increments only the aggregate version, and a normalized no-op validates the expected version without changing either number. Names are trimmed; CRLF/CR text is normalized to LF and surrounding text whitespace is trimmed.

`PUT /api/resumes/{id}/default` accepts `{"version":"1","isDefault":true}` or `false`; `isDefault` is required explicitly, and omission or `null` returns 400 without mutation. An owner may have at most one active default resume. Switching the default atomically clears the previous default and increments the aggregate version of every changed resume; it never appends a text revision. Clearing or deleting the default leaves the owner without one. `DELETE /api/resumes/{id}?version=2` soft-deletes the resume and hides all retained revisions from ordinary access. Aggregate versions and revision numbers are independent positive Int64 decimal strings. Missing, deleted and wrong-owner identities return the same 404; stale writes return 409 and must be reconciled rather than retried automatically.

## Search Profile API

Apply migrations through 010. Authenticated `POST /api/search-profiles` requires an explicit active same-owner `resumeId`, 1–20 `targetTitles`, up to 50 `requiredSkills`, optional `location`, `remoteOnly`, `minimumScore` from 0–100, `maximumAgeDays` from 1–365, and an explicit `isActive`. An optional positive `minimumSalary` requires a three-letter currency and period `hour`, `month`, or `year`; omit all three salary fields together. Titles, skills, and location are trimmed, case-insensitive duplicates are removed, currency is uppercased, and period is lowercased. The backend never substitutes the default Resume.

`GET /api/search-profiles?limit=50&offset=0` returns owned non-deleted profiles, including inactive profiles, with a 1–100 limit and nonnegative offset. `GET /api/search-profiles/{id}` returns one owned profile. `PUT /api/search-profiles/{id}` replaces criteria and the explicit Resume association and requires the decimal-string `version`. `PUT /api/search-profiles/{id}/active` accepts `{"version":"2","isActive":true}` or `false`; activation requires that the retained Resume is still active. `DELETE /api/search-profiles/{id}?version=3` soft-deletes the profile. Resume deletion atomically deactivates all linked active profiles and increments their versions while retaining their Resume identities. Reassign explicitly before reactivation; no default substitution or automatic reactivation occurs. Missing, deleted, wrong-owner, or unavailable Resume identities return the same 404, and stale profile writes return 409.

Both POST and full-replacement PUT require explicit non-null `remoteOnly` and `minimumScore` values. `false` and `0` are valid; omission or `null` returns 400 without changing stored profiles.

## Greenhouse job discovery (CP04)

Apply pending migrations through 012 in order (011 and 012 if the database is already at 010). Discovery and listing require a JobPilot access token. No Greenhouse account or API key is required for public job-board reads, but live calls require separately confirmed authorization for each board. The default configuration is empty and makes no external calls.

### Configure boards

For Docker Compose, add only approved board tokens to the ignored local `.env` file. For example, the following commented entries illustrate the syntax; replace the placeholders and uncomment only the entries you have approval to use.

```dotenv
# Greenhouse__AuthorizedBoards__0=replace-with-authorized-board-token
# Greenhouse__AuthorizedBoards__1=replace-with-another-authorized-board-token
```

Compose forwards these optional variables (indices 0–19) only to the business API. Leave unused variables absent, not empty; remove or unset them to disable discovery. Use consecutive indices starting at zero, unique board tokens (case-insensitive), and at most 20 entries. Tokens must contain only ASCII letters, digits, underscores or hyphens, with a maximum of 100 characters; do not supply full URLs. Restart the API with `docker compose up -d --build --wait` after configuration changes.

For a host-run business API, export the same indexed variables in its terminal before starting it (or set the equivalent `Greenhouse:AuthorizedBoards` JSON array in trusted local .NET configuration). The Compose `.env` is not automatically loaded by host-run .NET. Avoid defining the board list in multiple configuration sources; remove all configured values to restore the empty default.

### Run and verify

1. Start the stack and apply the pending migrations using the commands above. Sign in using the Identity API at `http://localhost:5102/swagger` and obtain an access token.
2. Open the business API Swagger at `http://localhost:5101/swagger`, authorize using the JobPilot bearer token, and execute `POST /api/job-discovery/run` without a request body.
3. Expect HTTP 200 with `{"received":0}` when no boards are configured. With authorized boards, `received` counts records returned by the provider, not newly inserted records.
4. Execute `GET /api/jobs?limit=50&offset=0` with the same token. The list is owner-scoped, excludes deleted sources and postings, and accepts limits 1–100 and nonnegative offsets. An empty configuration does not erase previously imported jobs.
5. For an authorized live smoke test, repeat discovery and confirm that unchanged external identities do not create duplicate postings or increment their versions. A later provider error returns safe HTTP 502 (`JOB_PROVIDER_ERROR`); earlier boards may already have committed.

CP04 introduced no discovery UI, scheduled execution, Search Profile filtering, or expired-job reconciliation; CP06 adds only the scheduled execution described below. Unknown company, remote status, publication date and salary remain null. Provider descriptions are untrusted HTML and must be rendered as text or sanitized. Automated tests must use fake provider responses, never live boards.

## Background job discovery (CP06)

The business API registers `jobpilot-daily-greenhouse-discovery` at `0 8 * * *` in `America/Sao_Paulo` and processes every active provisioned user against the same authorized Greenhouse boards used by the manual endpoint. Trusted configuration may override `BackgroundJobs__Cron` and `BackgroundJobs__TimeZone`; `BackgroundJobs__Enabled=false` disables Hangfire hosting and registration for isolated test or diagnostic hosts. There is no startup run or custom missed-schedule catch-up. Hangfire uses its native Relaxed misfire policy: missed occurrences are coalesced into one job when scheduling resumes. Jobs already persisted by Hangfire are recovered after a WebApi restart.

Manual and scheduled work share a nonblocking PostgreSQL advisory lock per owner/provider/board. A busy source is skipped; the existing manual response remains `{"received":n}` and explicit skip feedback is deferred to TECH-003. Different identities may proceed, while at most two source operations run per process, with up to 32 manual requests waiting for capacity before opening a lease. Further manual requests receive a safe HTTP 503. Scheduled work has priority over queued manual work when capacity becomes available. Waiting is cancellable. A separate two-connection pool holds leases, leaving the business pool available to transactions, and a process-wide gate limits actual provider requests to two. Transient provider failures receive at most three total attempts with bounded backoff; other sources continue. Source-specific database data or constraint errors are isolated and reported to the manual caller as a safe HTTP 500; infrastructure errors that cannot safely be classified fail the scheduled job with a redacted message. Partial failures are reported in structured logs with a successful Hangfire state; if no source succeeds and at least one fails, the job has a failed state. CP04 idempotency, attempt ordering, active-only checks and non-revival rules remain in force. Logs contain identifiers, trigger, safe outcome, received count and duration, never provider payloads or credentials.

In Development only, inspect technical state at `http://localhost:5101/hangfire`. The API port is bound to localhost by Compose. The dashboard accepts loopback only by default and rejects unknown peers; when Docker NAT makes localhost requests appear from a bridge peer, set `BackgroundJobs__DashboardTrustedPeer` to that exact, trusted bridge IP after verifying the deployment network. This also trusts any client able to use that peer, so do not configure a shared or untrusted proxy. The dashboard is not registered in Staging or Production; SEC-002 requires a separate pre-production review before any future exposure. Hangfire.AspNetCore 1.8.25 and Hangfire.PostgreSql 1.21.1 are pinned; both package license files offer/use LGPLv3 terms, which remain subject to the pending project-wide LEGAL-001 decision. Newtonsoft.Json is pinned to 13.0.3 to avoid the vulnerable transitive 11.0.1 version.

## LinkedIn alert import (CP05)

Apply migration 013 after 012. Authenticated `POST /api/job-discovery/linkedin-alerts` accepts `multipart/form-data` containing exactly one `text` field or one `.txt`/`.eml` `file`, with a 1 MiB content limit. Supported file media types are `text/plain`, `message/rfc822`, and `application/octet-stream`. The response is `{"found":1,"duplicate":false}`; an exact repeated alert for the same owner returns the original count with `duplicate:true`.

Parsing is local and never follows links or contacts LinkedIn. Only direct HTTP(S) URLs on `linkedin.com` or its subdomains with a `/jobs/view/...` identity are accepted and canonicalized. MIME plain-text/HTML, base64, quoted-printable, bounded headers, and unknown top-level headers are supported. Unknown headers and original URLs remain reviewable in each posting's `metadata`; the raw message is discarded. Inputs without supported job links return 422 `LINKEDIN_ALERT_NO_JOBS`, while malformed or unsupported inputs return a safe 400 error.

Supported MIME transfer encodings are 7bit, 8bit, binary, base64 and quoted-printable; supported character sets are UTF-8, US-ASCII and ISO-8859-1, including raw 8bit ISO-8859-1 bodies. Unsupported encodings and malformed quoted-printable are rejected. Multipart MIME requires complete opening and closing delimiter lines; boundary-like text inside a body is not a delimiter, and malformed structures are rejected rather than reinterpreted as plain text. Technical MIME headers remain available for decoding independently of the 50 retained metadata-header limit. Alert and posting metadata are validated against the database's 100,000-byte JSONB text limit before any import writes. Multipart requests must provide exactly one text field or one file.

Imports are owner-scoped and transactional. A permanent owner/content hash makes exact input idempotent, and the fixed `linkedin-alert`/`manual` source reuses CP04 postings. Deleted sources, postings, or retained import history are never revived. Job lists expose the bounded metadata object. Mailbox access, background polling, arbitrary redirects, LinkedIn scraping, submissions, and an Angular business UI remain out of scope and require separate approval/checkpoints.

### CP07 deterministic job matches

Apply migrations `014_job_filtering.sql` through `019_invalidate_unverified_linkedin_title_matches.sql` in order after migration 013. An authenticated user explicitly calls `POST /api/search-profiles/{id}/matches/refresh` to evaluate persisted owned postings against an active owned profile and resume. Refresh never performs discovery or contacts an external provider. It evaluates in batches of 100 under a 30-second operation timeout. The workload cap is 2,000 non-deleted owned postings belonging to active sources. Source-first indexes support traversal of active sources and their postings; the timeout bounds execution, including scans across many sources. Exceeding either limit returns 503 `JOB_MATCH_CAPACITY` and rolls back the transaction. The response contains `evaluated`, `created`, `updated`, `unchanged`, `eligible`, `reviewable`, and `excluded` counts.

`GET /api/search-profiles/{id}/matches?limit=50&offset=0` is read-only. It returns Eligible and Reviewable, non-dismissed matches by default; `status=Eligible|Reviewable|Excluded` selects one status, and `includeDismissed=true` includes dismissed matches. Limits are 1–100. Each response contains individual restriction outcomes and reason codes, evaluated profile/posting versions, evaluation time, and `isStale` if either input version or the age outcome changed. Newly imported postings require an explicit refresh. `POST /api/matches/{id}/dismiss` accepts `{"version":"1"}`; a stale version returns 409 and a repeat with the current version is a no-op. Refresh preserves dismissal and never restores logically deleted matches. All versions are decimal strings. Inaccessible or inactive profiles, matches, and parents return 404 or are hidden as applicable.

Unknown information remains reviewable; explicitly different recognized salary currency excludes, and there is no currency or period conversion. Greenhouse normalization uses explicit bounded job-level fields only. Missing optional observations preserve previously known values. Explicit null and malformed observed location, eligibility, modality, publication date or salary components remove the corresponding evidence; a partial location object without a name is treated as absent. A salary object is one observation: missing tuple components become unknown rather than being combined with older values. LinkedIn parsing accepts a plain direct job-link anchor as title evidence only when it is the entire decoded part (apart from whitespace); surrounding markup, comments and unstructured neighboring lines are not evidence. A URL without title preserves a previously verified title, while an untrusted or conflicting anchor invalidates it. Ambiguous imports use an identity-based display title. Migrations 018 and 019 invalidate prior active positive title results lacking current provenance without changing deleted match history. Salary, geography, modality and publication date remain unknown; subject and headers are not reliable description evidence. The safe description projection accepts only unambiguous supported markup without attributes; unsupported or malformed markup becomes unknown. Separate sources remain separate postings and matches. CP08 scoring, cross-source deduplication and automatic matching remain outside CP07.

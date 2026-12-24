# Architecture

Clean Architecture places the independent Domain at the center. Application coordinates use cases and depends on Domain; Infrastructure implements technical dependencies; each API is a composition root and may reference Infrastructure for setup. Angular is the visual View. MVC controllers bind HTTP models, map them to application inputs, invoke handlers, and map outputs; application models and domain rules know neither HTTP nor persistence. No Razor views are used.

```mermaid
graph TD
  Presentation --> Application
  Presentation --> Infrastructure
  Infrastructure --> Application
  Infrastructure --> Domain
  Application --> Domain
```

```mermaid
graph LR
  WebApi --> Application
  WebApi --> Infrastructure
  IdentityApi --> Application
  IdentityApi --> Infrastructure
  Infrastructure --> Domain
  Infrastructure --> Application
  Application --> Domain
```

```mermaid
graph LR
  Angular[Angular View] -->|HTTP| Controller
  Controller --> RequestModel[Request model]
  Controller --> Handler[Application handler]
  Handler --> Controller
  Controller --> ResponseModel[Response model]
```

`src` contains Domain and Application directly, Infrastructure and Presentation in their own directories. Each API owns its middleware; this small duplication avoids coupling the APIs or adding a shared project. Npgsql's singleton data source is the ADO.NET entry point. The IdentityApi issues access tokens. The WebApi validates those tokens locally and requires authentication by fallback policy. Both hosts require a shared issuer, audience and Base64 signing key at startup. Swagger v1 is exposed in Development and includes a Bearer scheme.

```mermaid
graph LR
  Logging --> Exceptions --> Routing --> CORS --> Authentication --> Authorization --> Endpoints
```

The APIs use HTTP; TLS termination is intended to be configured in Nginx later. Forwarded headers and trusted proxy settings will need to be configured when that proxy is introduced. Request logging wraps exception handling so it observes the resulting status. It uses structured logs, a trace scope and route templates rather than query strings or request bodies. Exception middleware converts FluentValidation failures to 400 and unexpected exceptions to safe 500 ProblemDetails; it propagates client cancellation and exceptions after a response starts. Authentication and authorization handle their own failures. ProblemDetails includes a trace identifier shared with logs. MVC model binding and application validation use traceable ValidationProblemDetails.

User is an independent Domain entity with identity, name, normalized email, password hash and activation state. The scoped Npgsql repository implements the Application persistence interface using the existing data source. It inserts all five fields and reads by normalized email, including inactive users. PostgreSQL enforces unique email across concurrent inserts. Infrastructure translates only the named email conflict to the Application duplicate-user exception and keeps raw database diagnostics out of User persistence errors. The hash belongs to this internal boundary.

The IdentityApi binds a login request and calls the Application login handler. The handler validates input, reads the User, verifies the exact password and issues an access token only for an active authenticated account. Infrastructure adapts Microsoft's PasswordHasher and JWT library. Verification uses the persisted User, and provisioning and dummy verification pass a null user to the stock hasher because it does not use the argument. The dummy hash is generated once at IdentityApi startup to reduce work-factor differences for missing accounts, without guaranteeing equal timing. Successful legacy hashes are accepted and updates are deferred.

The WebApi validates HS256, issuer, audience, signature and expiration locally and applies an authentication fallback policy. Health is anonymous. Both hosts share a symmetric key, and issued tokens remain valid until expiry.

The standalone Angular application provides login and an authenticated dashboard. Guards control navigation and the session is held in memory. The interceptor protects only explicit same-origin Candidate Profile, Resume, Search Profile, Jobs and Job Discovery route boundaries; similarly prefixed and external URLs are excluded. Business components remain scoped to CP11.

Ordinary business deletion records a UTC `deleted_at`; reads, updates, joins, counts and jobs must exclude deleted rows and related deleted records. Active-only uniqueness is enforced in the database. Foreign keys must not physically cascade into business history; define logical cascade or restriction and transactional boundaries for each relationship. Soft deletion is not erasure; authorized retention or purge workflows require separate design.

Business-table audit: `candidate_profiles`, `resumes`, and `search_profiles` have soft deletion and restrictive owner relationships. Candidate Profile alone has an active-only owner uniqueness rule. Resume immutable revisions remain behind their restrictive parent; active default Resume uniqueness is owner-scoped. Search Profiles deliberately allow duplicate criteria and shareable Resume references. `users` is an authentication/provisioning table with an existing `active` flag and globally unique email; no user deletion or deactivation endpoint exists. Business-history foreign keys prevent physical user deletion. Future user deletion must explicitly define authentication and logical relationship behavior before implementation.

Profile create uses the partial unique index atomically. Concurrent creates yield at most one active profile; delete and update serialize on the active row, and a later update cannot revive it. A create concurrent with deletion may conflict or create after the delete commits; retry is safe. Deleted profile history retains its original identity.

## Optimistic concurrency (TECH-002)
Mutable business records use a positive BIGINT version, initialized to 1 and incremented atomically on updates and soft deletion. Candidate profile writes lock the active owner/id row before classification, then execute an owner/id/version/active conditional UPDATE within the same transaction. The lock acquisition and subsequent write serialize competing operations: a stale version on the same active row returns 409; a deleted, missing, different or unauthorized identity returns 404. A delete winning first makes later writes 404; an update winning first makes a same-version delete 409. Recreation has a new id, so old writes cannot affect it. Creation racing deletion can conflict or succeed after commit. Exceptions carry no HTTP dependency; middleware maps concurrency conflicts centrally. Immutable history, migration artifacts and authentication users are outside this versioning scope until a separate business requirement applies.

## Candidate Profile reference use cases

Candidate Profile is an Application read model rather than a Domain entity: it carries persisted values without behavior; validation belongs at the write use-case boundary and active-owner uniqueness and concurrency are database invariants. The four direct handlers live under `src/JobPilot.Application/UseCases/CandidateProfiles`; the repository contract is in Application/Abstractions/Persistence. Controllers map explicit HTTP DTOs and the middleware maps application exceptions to safe ProblemDetails. The required full name is checked before persistence and trimmed on storage; optional values are stored as supplied, including whitespace, and may be null. Length limits apply to input before trimming.

A failure during commit or a lost database connection can leave the commit outcome unknown to the caller. Do not silently retry a user write; re-read the resource and reconcile identity and version before any explicit follow-up.

## Resume management

Resume follows the Candidate Profile direct-handler and persistence-boundary pattern. The Web API accepts an explicitly bounded multipart upload, Infrastructure extracts PDF text locally through PdfPig, and the Application handler validates the resulting model before an owner-scoped repository transaction persists it. No PDF bytes are stored or sent externally. List responses contain metadata only; detail responses expose the current text revision.

`resumes` is the mutable aggregate root and uses soft deletion plus positive BIGINT optimistic concurrency. Multiple named active resumes per owner are valid and names need not be unique. An optional active default is enforced by a partial unique index per owner. Creation never selects it automatically. Default selection serializes on the owner, atomically clears any previous default, and increments the aggregate version of every changed resume; clearing or deleting the default leaves none.

`resume_versions` is immutable aggregate history rather than an independently deleted resource: it has no ordinary endpoint or deletion timestamp, is hidden whenever its active parent is absent, and uses restrictive FKs so neither user nor aggregate history is physically cascaded. Resume aggregate version and revision number are independent positive BIGINT sequences. A correction first locks only the active owner/id parent and validates the expected aggregate version, then reads the latest revision in a separate statement within the same transaction. This avoids using a pre-lock-wait READ COMMITTED statement snapshot for revision selection. A normalized text change increments the aggregate version and appends exactly one next revision in one transaction. A name-only change increments only the aggregate version. A normalized no-op validates the expected version but changes neither sequence. Name/default changes never append revisions. A delete increments the aggregate version and sets `deleted_at` without modifying retained revisions.

PDF extraction is guarded by byte, page and extracted-text limits and an in-process concurrency gate. The gate bounds concurrent parser calls, not the CPU or memory consumed by one hostile document. SEC-001 tracks the required move to a separately killable worker/process with OS resource limits, a hard timeout and a bounded queue before public upload is enabled.

## Search profiles

Search Profile follows the action-focused Application handler and persistence-boundary pattern. HTTP DTOs expose positive Int64 versions as decimal strings. Lists are owner-scoped, bounded, include inactive management records, and exclude soft-deleted records. Criteria arrays, score, posting age, optional salary tuple, location, remote-only state, and explicit active state are validated before parameterized persistence. Normalization trims values, canonicalizes salary currency and period, and removes case-insensitive duplicate titles and skills.

`search_profiles` uses soft deletion and optimistic concurrency. Multiple profiles may share criteria and a Resume, so no active-only uniqueness rule applies. A composite restrictive foreign key `(resume_id, user_id)` guarantees same-owner relationships and retains history. Creation always requires an active owned Resume. Reassignment requires an active owned target. An inactive profile may otherwise retain and edit criteria against its deleted Resume, but activation requires explicit reassignment to an active owned Resume.

Profile relationship writes and Resume deletion take the owner-row lock first. Resume deletion then locks the active Resume and linked active profiles, deactivates and versions those profiles, and soft-deletes the Resume in one transaction. This order prevents concurrent creation, activation, or reassignment from committing an active profile against a deleted Resume. Deletion never selects the default Resume or later reactivates a profile. Ordinary future discovery must require an active, non-deleted profile and active Resume; CP03 management reads intentionally remain available for inactive retained profiles.

Job discovery uses an Application provider abstraction and direct handlers. The Greenhouse adapter is fixed to its approved host, disables redirects, bounds responses and treats returned HTML as untrusted. Owner-scoped JobSource and JobPosting records have permanent provider/external identities, positive business versions, restrictive same-owner relationships and active-only reads. Owner-row serialization coordinates provider attempts and imports. A persisted technical attempt sequence prevents an older overlapping response from overwriting a later imported attempt; it is separate from the posting's business version.

LinkedIn alert import is a second local ingestion path over the same JobSource/JobPosting model. The MVC boundary accepts exactly one bounded text or file part and invokes a direct handler through a local MIME parser abstraction; the parser has no HTTP dependency and never fetches a link. Infrastructure extracts direct LinkedIn job identities, canonicalizes URLs and returns bounded metadata. One transaction locks the owner, checks the permanent owner/raw-content hash, resolves the fixed active manual source, upserts only active postings and appends immutable import history. A retained deleted source makes the import unavailable, and a retained deleted posting is not revived. Unknown bounded alert headers remain reviewable as JSON metadata; raw messages are discarded.

The cross-table active-profile invariant is not enforced by the existing CHECK and foreign key constraints. Future direct SQL and background writers must follow the same owner-first locking protocol, including atomic Resume deletion and profile deactivation, or introduce equivalent database-side enforcement. This lock serializes relationship operations per owner; acceptable for the MVP, but revisit if measured contention warrants it.

## Background discovery

CP06 hosts Hangfire in `JobPilot.WebApi` and stores only its technical queue, schedule, state and history in the automatically versioned PostgreSQL `hangfire` schema. Those tables are not business entities, have no soft-delete or optimistic-concurrency contract, and are not managed by the immutable business migration sequence. The deployment identity requires permission to create and update that isolated schema. Hangfire arguments contain no owner, credentials or provider content: the stable recurring job invokes a no-argument internal handler, which pages active user identities from trusted persistence.

Manual and scheduled Greenhouse discovery converge on the same per-source Application handler. Before reserving an attempt or making HTTP calls, Infrastructure admits at most two source operations per process and permits up to 32 cancellable manual waiters before opening a lease; excess manual requests fail explicitly and scheduled work takes priority when a slot becomes free. A dedicated two-connection pool isolates leases from the business pool. It then obtains a nonblocking session advisory lock derived from an unambiguous, SHA-256-based owner/provider/canonical-source identity. The lock connection stays exclusively owned through provider retries and final persistence, is monitored for session loss, and is explicitly unlocked with bounded cleanup. The local busy marker belongs to a specific lease, and cleanup removes it only if that lease still owns it; this preserves a newer marker across a lock handoff. An uncertain cleanup clears the Npgsql pool rather than returning a possibly locked physical session. Hash collisions can skip unrelated work conservatively but cannot allow duplicate work for one identity.

The provider decorator permits at most two concurrent external requests per WebApi process. Transient transport failures, timeouts, HTTP 429, and HTTP 500/502/503/504 receive at most three total attempts; retry delay uses bounded exponential backoff and jitter, rejects `Retry-After` beyond five seconds, and has a ten-second cumulative delay budget. Each provider attempt retains the existing 20-second HTTP timeout. Manual runs continue other sources before returning the existing safe provider error; scheduled runs retain source failures as structured outcomes and continue. CP04 owner locks, persisted attempt ordering, active-source checks and permanent posting identities remain the replay and session-loss integrity backstop.

The recurring schedule defaults to `0 8 * * *` in `America/Sao_Paulo`, has a stable identifier and is registered idempotently. There is no startup discovery or custom missed-schedule catch-up. Hangfire uses its native Relaxed misfire policy, coalescing missed occurrences into one job when scheduling resumes. Hangfire automatic retries are disabled for the scheduled method so they cannot multiply the per-source provider retry budget; persisted queued jobs remain recoverable after process restart. The dashboard endpoint is mapped only in Development and accepts loopback or a single explicitly configured trusted peer, rejecting unknown peers by default. It is absent in Staging and Production; SEC-002 owns any future production decision.

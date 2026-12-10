# Testing strategy

Run `dotnet test JobPilot.sln` from the repository root. Unit tests cover domain rules, application handlers, authentication, and middleware. Integration tests use Testcontainers and disposable PostgreSQL databases; Docker must be available.

For business deletion, test retained rows, repeat deletion, active-only access, ownership, recreation, uniqueness under concurrency, relationship restrictions and migration upgrades as well as fresh installs.

From `src/Presentation/JobPilot.Web`, run `npm ci`, `npm run build`, and `npm test -- --watch=false --browsers=ChromeHeadless`. The Angular tests cover login, session handling, guards, and the authentication interceptor. When adding protected business routes, update the route matcher and test its token boundaries.

For optimistic concurrency, test migration upgrades and fresh schemas, competing same-version writes, controlled update/delete orders, stale identity after recreation, cross-owner access, retained database values, cancellation and safe 400/404/409 responses. Use explicit synchronization instead of sleeps where order matters.

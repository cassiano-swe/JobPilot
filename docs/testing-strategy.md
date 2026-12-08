# Testing strategy

Run `dotnet test SuperApp.sln` from the repository root. Unit tests cover domain rules, application handlers, authentication, and middleware. Integration tests use Testcontainers and disposable PostgreSQL databases; Docker must be available.

From `src/Presentation/SuperApp.Web`, run `npm ci`, `npm run build`, and `npm test -- --watch=false --browsers=ChromeHeadless`. The Angular tests cover login, session handling, guards, and the authentication interceptor. When adding protected business routes, update the route matcher and test its token boundaries.

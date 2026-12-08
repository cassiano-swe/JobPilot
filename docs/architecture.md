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

The APIs use HTTP; TLS termination is intended to be configured in Nginx later. Forwarded headers and trusted proxy settings will need to be configured when that proxy is introduced. Request logging wraps exception handling so it observes the resulting status. It uses structured logs, a trace scope and route templates rather than query strings or request bodies. Exception middleware converts the example's FluentValidation failure to 400 and unexpected exceptions to safe 500 ProblemDetails; it propagates client cancellation and exceptions after a response starts. Authentication and authorization handle their own failures. ProblemDetails includes a trace identifier shared with logs. MVC model binding and application validation use traceable ValidationProblemDetails.

```mermaid
graph LR
  HTTP --> ExampleController --> CalculatePercentageHandler --> PercentageRule
  PercentageRule --> CalculatePercentageHandler --> ExampleController --> Response
```

The example is temporary and has no database dependency. See the development guide for removal.

User is an independent Domain entity with identity, name, normalized email, password hash and activation state. The scoped Npgsql repository implements the Application persistence interface using the existing data source. It inserts all five fields and reads by normalized email, including inactive users. PostgreSQL enforces unique email across concurrent inserts. Infrastructure translates only the named email conflict to the Application duplicate-user exception and keeps raw database diagnostics out of User persistence errors. The hash belongs to this internal boundary.

The IdentityApi binds a login request and calls the Application login handler. The handler validates input, reads the User, verifies the exact password and issues an access token only for an active authenticated account. Infrastructure adapts Microsoft's PasswordHasher and JWT library. Verification uses the persisted User, and provisioning and dummy verification pass a null user to the stock hasher because it does not use the argument. The dummy hash is generated once at IdentityApi startup to reduce work-factor differences for missing accounts, without guaranteeing equal timing. Successful legacy hashes are accepted and updates are deferred.

The WebApi validates HS256, issuer, audience, signature and expiration locally and applies an authentication fallback policy. Health is anonymous. Both hosts share a symmetric key, and issued tokens remain valid until expiry.

The standalone Angular application provides login and an authenticated dashboard. Guards control navigation and the session is held in memory. The interceptor has no protected business routes configured until a feature is added.

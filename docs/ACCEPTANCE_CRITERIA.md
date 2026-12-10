# Definition of done
Restore/build/test solution (SuperApp before rename, JobPilot after). Angular npm ci, npm run build, npm test -- --watch=false --browsers=ChromeHeadless. Docker compose up -d --build --wait and ps in isolated environment. Verify migrations, auth, ownership, errors, cancellation, regressions and API token route matcher. Record actual results; independent review if available; owner merges. LEGAL-001 gates commercial release.

For business deletion, verify retained history, active-only reads and writes, ownership, repeat behavior, uniqueness and relationships, concurrency, and fresh and upgraded migrations. Document technical-table exceptions and any separately authorized retention or erasure process.

For mutable business records, verify owner/id/version predicates, atomic version increments and stale-write conflicts, including deletion/recreation and retained history. API versions use decimal strings, with safe validation and traceable errors.

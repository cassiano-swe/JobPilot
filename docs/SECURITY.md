# Security
Enforce authenticated ownership in SQL; no client-supplied owner. Secrets outside git, no CV/token logs. Bound PDF size/parsing; restrict provider hosts, no arbitrary URL fetch. External text is untrusted prompt data; validate structured output, no model tools or fabricated qualifications. Consent before AI transmission; minimize data and support deletion. Before public release: rate limits, HTTPS, readiness, backup/restore, LGPD review. Demo seed local only.

Ordinary business deletion is logical; deleted records and related deleted records must not be exposed or processed by normal operations. Soft deletion does not erase personal data. Retention, legally required erasure and purge require a separately authorized and safeguarded workflow.

Versioned writes require authenticated owner, identity and expected version; absent or other-owner identities share the same 404 response. Conflict errors contain no SQL, submitted data or other-owner details.

Resume upload accepts multipart PDF only, with a 10 MiB file bound, a 200-page extraction bound and a 200,000-character extracted-text bound. Malformed, encrypted, unsupported and textless documents are rejected with safe ProblemDetails. PDF bytes are untrusted parser input and are discarded after local extraction; only the bounded text and safe file-name metadata are persisted. Ordinary reads and writes are owner-scoped in SQL and exclude deleted resumes. Retained revisions are reachable only through their active owner-scoped parent in normal application flows.

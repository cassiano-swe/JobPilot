# Security
Enforce authenticated ownership in SQL; no client-supplied owner. Secrets outside git, no CV/token logs. Bound PDF size/parsing; restrict provider hosts, no arbitrary URL fetch. External text is untrusted prompt data; validate structured output, no model tools or fabricated qualifications. Consent before AI transmission; minimize data and support deletion. Before public release: rate limits, HTTPS, readiness, backup/restore, LGPD review. Demo seed local only.

Ordinary business deletion is logical; deleted records and related deleted records must not be exposed or processed by normal operations. Soft deletion does not erase personal data. Retention, legally required erasure and purge require a separately authorized and safeguarded workflow.

Versioned writes require authenticated owner, identity and expected version; absent or other-owner identities share the same 404 response. Conflict errors contain no SQL, submitted data or other-owner details.

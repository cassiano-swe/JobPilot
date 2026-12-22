# TECH-003 — Job discovery execution feedback

Priority: Low. Status: Pending. Dependency: CP06. Non-blocking for subsequent checkpoints and production deployment.

## Scope
Improve the manual POST /api/job-discovery/run response to explicitly distinguish sources processed successfully, failed and skipped because a concurrent execution owns the advisory lock. CP06 preserves the existing CP04 received-count response and safe error behavior; skips are logged.

## Design
Define an owner-reviewed HTTP contract and compatibility strategy before implementation. Preserve JWT-derived ownership, safe ProblemDetails, bounded output and existing received-count meaning; do not disclose other users' activity or sensitive provider errors. Distinguish successful zero-result sources from skipped sources and partial failures. Do not change retry, locking or scheduling semantics merely to expose feedback. Assess Angular consumers and exact token-route matcher only if applicable; no unrelated UI work.

## Acceptance and delivery
Test successful, empty, busy, partially failed and fully failed discovery; mixed outcomes, cancellation, owner isolation, safe error redaction, concurrent manual/scheduled execution and compatibility with existing consumers. Record evidence in PROGRESS.md and open an independent owner-reviewed PR. Do not silently change CP06 HTTP behavior before this item is approved.

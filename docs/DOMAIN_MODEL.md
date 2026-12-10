# Domain
UUID keys, UTC timestamps, explicit FK/unique constraints. User existing; CandidateProfile unique user; Resume and ResumeVersion owned by user; SearchProfile includes titles, skills, location, currency, remote, salary, score, age and active flag. JobSource provider/board; JobPosting unique source/external ID, title, company, description, nullable remote/date/salary, URL, hash. JobMatch unique user/profile/posting, score, evidence, restrictions, fingerprint. Application unique user/posting, draft and approved versions, status; ApplicationQuestion/Answer and status history. Status Draft, Prepared, Approved, Submitted, UnderReview, Interview, Offer, Rejected, Withdrawn. Edits invalidate approval. Derive owner from JWT.

CP01 CandidateProfile: server-generated UUID; unique user FK; required full name (maximum 200 characters); optional headline and location (each maximum 200), and summary (maximum 4000); UTC creation and update timestamps. Owner is derived from the JWT subject.

CandidateProfile uniqueness applies to active profiles per user. A deleted profile retains its identity and UTC deletion timestamp; a replacement has a new identity. User deletion is restricted while profile history exists. Future business entities must define active-only uniqueness and relationship semantics with soft deletion.

CandidateProfile has a positive Int64 version, initialized to 1 and incremented on each update or logical delete. API versions are decimal strings; profile identity changes on recreation.

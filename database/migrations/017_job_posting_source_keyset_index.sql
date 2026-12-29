-- Source-first access avoids scanning retained postings belonging to deleted sources.
CREATE INDEX ix_job_postings_active_owner_source_id ON job_postings (user_id, source_id, id) WHERE deleted_at IS NULL;
CREATE INDEX ix_job_sources_active_owner_id ON job_sources (user_id, id) WHERE deleted_at IS NULL;

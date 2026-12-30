-- Supports bounded owner-scoped keyset scans during explicit match refresh.
CREATE INDEX ix_job_postings_active_owner_id
    ON job_postings (user_id, id)
    WHERE deleted_at IS NULL;

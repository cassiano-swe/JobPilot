ALTER TABLE resumes
    ADD COLUMN is_default BOOLEAN NOT NULL DEFAULT FALSE;

CREATE UNIQUE INDEX uq_resumes_active_default_owner
    ON resumes (user_id)
    WHERE is_default AND deleted_at IS NULL;

ALTER TABLE job_postings
    ADD COLUMN metadata JSONB NOT NULL DEFAULT '{}'::jsonb,
    ADD CONSTRAINT ck_job_postings_metadata_object CHECK (jsonb_typeof(metadata) = 'object'),
    ADD CONSTRAINT ck_job_postings_metadata_bounded CHECK (octet_length(metadata::text) <= 100000);

CREATE TABLE linkedin_alert_imports (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    source_id UUID NOT NULL,
    content_hash VARCHAR(64) NOT NULL,
    message_id VARCHAR(255) NULL,
    subject VARCHAR(500) NULL,
    source_file_name VARCHAR(255) NULL,
    metadata JSONB NOT NULL DEFAULT '{}'::jsonb,
    job_count INTEGER NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    deleted_at TIMESTAMPTZ NULL,
    CONSTRAINT fk_linkedin_alert_imports_source_owner
        FOREIGN KEY (source_id, user_id) REFERENCES job_sources(id, user_id) ON DELETE RESTRICT,
    CONSTRAINT uq_linkedin_alert_imports_owner_hash UNIQUE (user_id, content_hash),
    CONSTRAINT ck_linkedin_alert_imports_hash CHECK (content_hash ~ '^[0-9a-f]{64}$'),
    CONSTRAINT ck_linkedin_alert_imports_metadata_object CHECK (jsonb_typeof(metadata) = 'object'),
    CONSTRAINT ck_linkedin_alert_imports_metadata_bounded CHECK (octet_length(metadata::text) <= 100000),
    CONSTRAINT ck_linkedin_alert_imports_job_count CHECK (job_count BETWEEN 1 AND 100)
);

CREATE INDEX ix_linkedin_alert_imports_owner_created
    ON linkedin_alert_imports (user_id, created_at DESC, id)
    WHERE deleted_at IS NULL;

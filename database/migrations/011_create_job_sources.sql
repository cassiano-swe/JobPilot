CREATE TABLE job_sources (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    provider VARCHAR(32) NOT NULL,
    board VARCHAR(100) NOT NULL,
    version BIGINT NOT NULL DEFAULT 1 CHECK (version > 0),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    deleted_at TIMESTAMPTZ NULL,
    CONSTRAINT uq_job_sources_owner_provider_board UNIQUE (user_id, provider, board),
    CONSTRAINT uq_job_sources_id_owner UNIQUE (id, user_id)
);

CREATE TABLE job_postings (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    source_id UUID NOT NULL,
    external_id VARCHAR(100) NOT NULL,
    version BIGINT NOT NULL DEFAULT 1 CHECK (version > 0),
    title VARCHAR(200) NOT NULL,
    company VARCHAR(200) NULL,
    description TEXT NOT NULL CHECK (length(description) <= 200000),
    remote BOOLEAN NULL,
    published_at TIMESTAMPTZ NULL,
    salary NUMERIC(14,2) NULL,
    url VARCHAR(2048) NOT NULL,
    content_hash VARCHAR(64) NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    deleted_at TIMESTAMPTZ NULL,
    CONSTRAINT fk_job_postings_source_owner FOREIGN KEY (source_id, user_id) REFERENCES job_sources(id, user_id) ON DELETE RESTRICT,
    CONSTRAINT uq_job_postings_source_external UNIQUE (source_id, external_id)
);

CREATE INDEX ix_job_postings_owner_active ON job_postings (user_id, created_at DESC, id) WHERE deleted_at IS NULL;

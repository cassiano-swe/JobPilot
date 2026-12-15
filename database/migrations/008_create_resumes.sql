CREATE TABLE resumes (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL,
    version BIGINT NOT NULL DEFAULT 1,
    name VARCHAR(200) NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    deleted_at TIMESTAMPTZ NULL,
    CONSTRAINT fk_resumes_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE RESTRICT,
    CONSTRAINT ck_resumes_version_positive CHECK (version > 0),
    CONSTRAINT ck_resumes_name_not_blank CHECK (length(btrim(name)) > 0)
);

CREATE INDEX ix_resumes_active_owner_updated
    ON resumes (user_id, updated_at DESC, id)
    WHERE deleted_at IS NULL;

CREATE TABLE resume_versions (
    id UUID PRIMARY KEY,
    resume_id UUID NOT NULL,
    version_number BIGINT NOT NULL,
    extracted_text TEXT NOT NULL,
    source_file_name VARCHAR(255) NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    CONSTRAINT fk_resume_versions_resume FOREIGN KEY (resume_id) REFERENCES resumes(id) ON DELETE RESTRICT,
    CONSTRAINT uq_resume_versions_sequence UNIQUE (resume_id, version_number),
    CONSTRAINT ck_resume_versions_number_positive CHECK (version_number > 0),
    CONSTRAINT ck_resume_versions_text_not_blank CHECK (length(btrim(extracted_text)) > 0),
    CONSTRAINT ck_resume_versions_text_bounded CHECK (length(extracted_text) <= 200000)
);

CREATE INDEX ix_resume_versions_resume_created
    ON resume_versions (resume_id, version_number DESC);

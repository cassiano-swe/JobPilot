ALTER TABLE search_profiles ADD CONSTRAINT uq_search_profiles_id_owner UNIQUE (id, user_id);
ALTER TABLE job_postings
    ADD CONSTRAINT uq_job_postings_id_owner UNIQUE (id, user_id),
    ADD COLUMN location VARCHAR(200),
    ADD COLUMN salary_currency VARCHAR(3),
    ADD COLUMN salary_period VARCHAR(5),
    ADD COLUMN salary_min NUMERIC(14,2),
    ADD COLUMN salary_max NUMERIC(14,2),
    ADD COLUMN hiring_eligibility VARCHAR(200)[],
    ADD CONSTRAINT ck_job_postings_currency CHECK (salary_currency IS NULL OR salary_currency ~ '^[A-Z]{3}$'),
    ADD CONSTRAINT ck_job_postings_period CHECK (salary_period IS NULL OR salary_period IN ('hour', 'month', 'year')),
    ADD CONSTRAINT ck_job_postings_salary_range CHECK (
        (salary_min IS NULL AND salary_max IS NULL) OR
        (salary IS NULL AND salary_min IS NOT NULL AND salary_max IS NOT NULL AND salary_min > 0 AND salary_max >= salary_min)),
    ADD CONSTRAINT ck_job_postings_eligibility CHECK (
        hiring_eligibility IS NULL OR (cardinality(hiring_eligibility) <= 20 AND array_position(hiring_eligibility, NULL) IS NULL));

CREATE TABLE job_matches (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE RESTRICT,
    search_profile_id UUID NOT NULL,
    job_posting_id UUID NOT NULL,
    filtering_status VARCHAR(10) NOT NULL CHECK (filtering_status IN ('Eligible', 'Reviewable', 'Excluded')),
    restrictions JSONB NOT NULL CHECK (jsonb_typeof(restrictions) = 'array' AND jsonb_array_length(restrictions) <= 6 AND octet_length(restrictions::text) <= 4096),
    is_dismissed BOOLEAN NOT NULL DEFAULT FALSE,
    dismissed_at TIMESTAMPTZ,
    evaluated_search_profile_version BIGINT NOT NULL CHECK (evaluated_search_profile_version > 0),
    evaluated_job_posting_version BIGINT NOT NULL CHECK (evaluated_job_posting_version > 0),
    evaluated_at TIMESTAMPTZ NOT NULL,
    version BIGINT NOT NULL DEFAULT 1 CHECK (version > 0),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    deleted_at TIMESTAMPTZ,
    CONSTRAINT ck_job_matches_dismissal CHECK (is_dismissed = (dismissed_at IS NOT NULL)),
    CONSTRAINT fk_job_matches_profile_owner FOREIGN KEY (search_profile_id, user_id) REFERENCES search_profiles(id, user_id) ON DELETE RESTRICT,
    CONSTRAINT fk_job_matches_posting_owner FOREIGN KEY (job_posting_id, user_id) REFERENCES job_postings(id, user_id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX uq_job_matches_active ON job_matches (user_id, search_profile_id, job_posting_id) WHERE deleted_at IS NULL;
CREATE INDEX ix_job_matches_owner_profile ON job_matches (user_id, search_profile_id, id) WHERE deleted_at IS NULL;

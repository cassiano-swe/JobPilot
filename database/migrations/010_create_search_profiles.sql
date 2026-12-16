ALTER TABLE resumes
    ADD CONSTRAINT uq_resumes_id_user UNIQUE (id, user_id);

CREATE TABLE search_profiles (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL,
    resume_id UUID NOT NULL,
    version BIGINT NOT NULL DEFAULT 1,
    target_titles VARCHAR(200)[] NOT NULL,
    required_skills VARCHAR(100)[] NOT NULL DEFAULT '{}',
    location VARCHAR(200) NULL,
    remote_only BOOLEAN NOT NULL,
    minimum_salary NUMERIC(14, 2) NULL,
    salary_currency VARCHAR(3) NULL,
    salary_period VARCHAR(5) NULL,
    minimum_score SMALLINT NOT NULL,
    maximum_age_days SMALLINT NOT NULL,
    is_active BOOLEAN NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    deleted_at TIMESTAMPTZ NULL,
    CONSTRAINT fk_search_profiles_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE RESTRICT,
    CONSTRAINT fk_search_profiles_resume_owner FOREIGN KEY (resume_id, user_id) REFERENCES resumes(id, user_id) ON DELETE RESTRICT,
    CONSTRAINT ck_search_profiles_version_positive CHECK (version > 0),
    CONSTRAINT ck_search_profiles_titles_count CHECK (cardinality(target_titles) BETWEEN 1 AND 20),
    CONSTRAINT ck_search_profiles_skills_count CHECK (cardinality(required_skills) BETWEEN 0 AND 50),
    CONSTRAINT ck_search_profiles_titles_not_null CHECK (array_position(target_titles, NULL) IS NULL),
    CONSTRAINT ck_search_profiles_skills_not_null CHECK (array_position(required_skills, NULL) IS NULL),
    CONSTRAINT ck_search_profiles_location_not_blank CHECK (location IS NULL OR length(btrim(location)) > 0),
    CONSTRAINT ck_search_profiles_salary CHECK (
        (minimum_salary IS NULL AND salary_currency IS NULL AND salary_period IS NULL)
        OR
        (minimum_salary > 0 AND minimum_salary <= 999999999999.99
            AND salary_currency ~ '^[A-Z]{3}$'
            AND salary_period IN ('hour', 'month', 'year'))
    ),
    CONSTRAINT ck_search_profiles_score CHECK (minimum_score BETWEEN 0 AND 100),
    CONSTRAINT ck_search_profiles_age CHECK (maximum_age_days BETWEEN 1 AND 365)
);

CREATE INDEX ix_search_profiles_active_owner_updated
    ON search_profiles (user_id, updated_at DESC, id)
    WHERE deleted_at IS NULL;

CREATE INDEX ix_search_profiles_active_resume
    ON search_profiles (resume_id, id)
    WHERE is_active AND deleted_at IS NULL;

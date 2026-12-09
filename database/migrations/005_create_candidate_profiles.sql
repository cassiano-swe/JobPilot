BEGIN;
CREATE TABLE candidate_profiles (
    id UUID PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    full_name VARCHAR(200) NOT NULL CHECK (btrim(full_name) <> ''),
    headline VARCHAR(200),
    location VARCHAR(200),
    summary VARCHAR(4000),
    created_at TIMESTAMPTZ NOT NULL,
    updated_at TIMESTAMPTZ NOT NULL,
    CONSTRAINT uq_candidate_profiles_user_id UNIQUE (user_id)
);
COMMIT;

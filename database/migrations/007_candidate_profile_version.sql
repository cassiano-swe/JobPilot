BEGIN;

ALTER TABLE candidate_profiles
    ADD COLUMN version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1);

COMMIT;

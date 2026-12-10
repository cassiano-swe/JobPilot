BEGIN;

ALTER TABLE candidate_profiles ADD COLUMN deleted_at TIMESTAMPTZ;
ALTER TABLE candidate_profiles DROP CONSTRAINT uq_candidate_profiles_user_id;
CREATE UNIQUE INDEX uq_candidate_profiles_active_user_id ON candidate_profiles (user_id) WHERE deleted_at IS NULL;
ALTER TABLE candidate_profiles DROP CONSTRAINT candidate_profiles_user_id_fkey;
ALTER TABLE candidate_profiles ADD CONSTRAINT candidate_profiles_user_id_fkey
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE RESTRICT;

COMMIT;

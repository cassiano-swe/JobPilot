CREATE SEQUENCE job_discovery_attempt_sequence AS BIGINT MINVALUE 1;

ALTER TABLE job_sources
    ADD COLUMN last_import_attempt BIGINT NOT NULL DEFAULT 0,
    ADD CONSTRAINT ck_job_sources_last_import_attempt CHECK (last_import_attempt >= 0);

-- NULL means the source did not establish whether the labels are exclusive.
ALTER TABLE job_postings ADD COLUMN hiring_eligibility_exclusive BOOLEAN NULL,
    ADD CONSTRAINT ck_job_postings_exclusive_evidence CHECK (
        hiring_eligibility_exclusive IS DISTINCT FROM TRUE OR
        (hiring_eligibility IS NOT NULL AND cardinality(hiring_eligibility) > 0));

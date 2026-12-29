-- Older LinkedIn alerts did not record whether a title came from the job link itself.
-- Remove positive title evidence from active materialized matches without inventing provenance.
UPDATE job_matches m
SET restrictions = (
        SELECT jsonb_agg(
            CASE WHEN item->>'Criterion' = 'TargetTitles' AND item->>'Code' = 'TITLE_MATCH'
                THEN jsonb_set(jsonb_set(item, '{Outcome}', '"Unknown"'::jsonb), '{Code}', '"TITLE_UNCONFIRMED"'::jsonb)
                ELSE item END ORDER BY ordinal)
        FROM jsonb_array_elements(m.restrictions) WITH ORDINALITY AS entries(item, ordinal)
    ),
    filtering_status = CASE WHEN m.filtering_status = 'Eligible' THEN 'Reviewable' ELSE m.filtering_status END,
    version = m.version + 1,
    updated_at = now()
FROM job_postings p JOIN job_sources s ON s.id = p.source_id AND s.user_id = p.user_id
WHERE m.job_posting_id = p.id AND m.user_id = p.user_id AND m.deleted_at IS NULL
  AND s.provider = 'linkedin-alert'
  AND p.metadata->>'linkedin.titleEvidence' IS DISTINCT FROM 'anchor-text-v1'
  AND EXISTS (SELECT 1 FROM jsonb_array_elements(m.restrictions) item
              WHERE item->>'Criterion' = 'TargetTitles' AND item->>'Code' = 'TITLE_MATCH');

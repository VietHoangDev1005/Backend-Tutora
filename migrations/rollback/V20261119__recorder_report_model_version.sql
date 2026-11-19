-- Manual rollback companion for V20261119__recorder_report_model_version.sql.
-- Run this only after deploying an application version that no longer maps these columns.
-- Drops the recorded report model / prompt version (audit data is lost).
BEGIN;

ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS report_prompt_version;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS report_model;

COMMIT;

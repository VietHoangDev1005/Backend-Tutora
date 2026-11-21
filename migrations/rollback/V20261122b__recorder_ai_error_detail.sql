-- Manual rollback companion for V20261122b__recorder_ai_error_detail.sql.
-- Run this only after deploying an application version that no longer maps this column.
-- Drops the recorded AI failure details (diagnostic data is lost).
BEGIN;

ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS ai_error_detail;

COMMIT;

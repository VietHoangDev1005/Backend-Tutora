-- Manual rollback companion for V20261122__recorder_skill_event_review.sql.
-- Run this only after deploying an application version that no longer maps these columns.
-- Drops the tutors' review reasons and corrected skills.
BEGIN;

ALTER TABLE recorder.pupil_skill_event DROP COLUMN IF EXISTS corrected_node;
ALTER TABLE recorder.pupil_skill_event DROP COLUMN IF EXISTS review_reason;

COMMIT;

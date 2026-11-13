-- Rollback V20261113. Mất dữ liệu điểm danh, dời / huỷ buổi, cài đặt gia sư và chỉ số v1.
BEGIN;
DROP TABLE IF EXISTS recorder.tutor_settings;
ALTER TABLE recorder.lesson_metrics DROP COLUMN IF EXISTS student_quiet_stretches;
ALTER TABLE recorder.lesson_metrics DROP COLUMN IF EXISTS avg_wait_after_question_sec;
ALTER TABLE recorder.lesson_metrics DROP COLUMN IF EXISTS tutor_questions;
DROP INDEX IF EXISTS recorder.idx_recorder_lessons_reminder_due;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS reminded_at;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS cancel_reason;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS moved_from_lesson_id;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS attendance_at;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS attendance_note;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS absence_reason;
ALTER TABLE recorder.lessons DROP COLUMN IF EXISTS attendance;
COMMIT;

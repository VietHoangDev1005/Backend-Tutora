-- =====================================================
-- V20261113 — Ghi âm phase 1: điểm danh, dời / huỷ buổi, nhắc giờ học, cài đặt gia sư,
-- chỉ số transcript score B v1 (câu hỏi, thời gian chờ, quãng học sinh im lặng).
--   * recorder.lessons: thêm cột điểm danh (attendance, absence_reason, attendance_note, attendance_at),
--     dời buổi (moved_from_lesson_id), lý do huỷ (cancel_reason) và mốc đã nhắc (reminded_at).
--   * recorder.lesson_metrics: thêm tutor_questions, avg_wait_after_question_sec, student_quiet_stretches.
--     Job chỉ số tự tính lại các dòng score-b-v0 sang score-b-v1.
--   * recorder.tutor_settings: phút nhắc trước giờ học (null = tắt) và bật/tắt push "báo cáo AI xong".
-- Chỉ thêm cột / bảng mới trong schema recorder, không đổi dữ liệu có sẵn.
-- Bật RLS không kèm policy: chỉ backend (chủ bảng) đọc ghi.
-- =====================================================
BEGIN;

-- Điểm danh do gia sư ghi. Buổi có bản ghi luôn là "có mặt" (tính ở backend, không lưu ở đây).
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS attendance varchar(10)
    CONSTRAINT recorder_lessons_attendance_check CHECK (attendance IN ('present', 'absent'));
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS absence_reason varchar(20)
    CONSTRAINT recorder_lessons_absence_reason_check CHECK (absence_reason IN
        ('cancelled', 'pupil_absent', 'forgot', 'battery', 'app_problem', 'other'));
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS attendance_note varchar(300);
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS attendance_at timestamp without time zone;

-- Buổi tạo ra khi dời một buổi ("chỉ buổi này") trỏ về buổi gốc (buổi gốc chuyển 'discarded',
-- cancel_reason = 'moved', giữ lại để job sinh lịch không tạo lại đúng khung đó).
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS moved_from_lesson_id uuid
    CONSTRAINT recorder_lessons_moved_from_fkey REFERENCES recorder.lessons (lesson_id) ON DELETE SET NULL;
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS cancel_reason varchar(20)
    CONSTRAINT recorder_lessons_cancel_reason_check CHECK (cancel_reason IN
        ('moved', 'cancelled', 'pupil_absent', 'other'));

-- Job nhắc giờ học (RecorderLessonReminderJob) đã gửi nhắc cho buổi này.
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS reminded_at timestamp without time zone;

CREATE INDEX IF NOT EXISTS idx_recorder_lessons_reminder_due
    ON recorder.lessons (scheduled_start)
    WHERE status = 'scheduled' AND reminded_at IS NULL AND student_id IS NOT NULL;

-- Score B v1.
ALTER TABLE recorder.lesson_metrics ADD COLUMN IF NOT EXISTS tutor_questions integer;
-- Trung bình giây từ câu hỏi của gia sư tới lượt nói kế tiếp của học sinh (< 60 s); null khi < 3 mẫu.
ALTER TABLE recorder.lesson_metrics ADD COLUMN IF NOT EXISTS avg_wait_after_question_sec numeric(6,2);
-- [{"fromMin":0,"toMin":20}, ...] — quãng ≥ 8 phút không có lượt nói của học sinh, dài nhất trước, tối đa 3.
ALTER TABLE recorder.lesson_metrics ADD COLUMN IF NOT EXISTS student_quiet_stretches jsonb;

CREATE TABLE IF NOT EXISTS recorder.tutor_settings (
    tutor_id                varchar(50)  NOT NULL,
    -- null = tắt nhắc; ngược lại 10..120 phút trước giờ học.
    lesson_reminder_minutes integer      DEFAULT 30,
    report_ready_push       boolean      NOT NULL DEFAULT true,
    updated_at              timestamp without time zone NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    CONSTRAINT tutor_settings_pkey PRIMARY KEY (tutor_id),
    CONSTRAINT recorder_tutor_settings_reminder_check
        CHECK (lesson_reminder_minutes IS NULL OR lesson_reminder_minutes BETWEEN 10 AND 120)
);

ALTER TABLE recorder.tutor_settings ENABLE ROW LEVEL SECURITY;

COMMIT;

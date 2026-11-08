-- =====================================================
-- V20261106 — Chỉ số buổi học tính bằng code từ transcript (score B v0, kế hoạch chất lượng
-- buổi học M2: "script before model").
--   * recorder.lesson_metrics : một dòng mỗi buổi có transcript, tính lại khi đổi metrics_version.
--   * recorder.v_weekly_recording : buổi theo lịch so với buổi có bản ghi dùng được, theo gia sư-tuần
--     (score A / M1). Tuần tính theo giờ Việt Nam, bắt đầu thứ Hai.
-- Chỉ thêm bảng và view mới trong schema recorder, không đổi dữ liệu có sẵn.
-- Bật RLS không kèm policy: chỉ backend (chủ bảng) đọc ghi; khoá public không đọc được.
-- =====================================================
BEGIN;

CREATE TABLE IF NOT EXISTS recorder.lesson_metrics (
    lesson_id             uuid          NOT NULL,
    metrics_version       varchar(30)   NOT NULL,
    computed_at           timestamp without time zone NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    segment_count         integer       NOT NULL,
    tutor_turns           integer       NOT NULL,
    student_turns         integer       NOT NULL,
    tutor_words           integer       NOT NULL,
    student_words         integer       NOT NULL,
    unknown_words         integer       NOT NULL,
    -- Từ của học sinh / (từ gia sư + từ học sinh); null khi cả hai bằng 0.
    student_talk_share    numeric(5,4),
    both_voices           boolean       NOT NULL,
    unclear_marks         integer       NOT NULL,
    transcript_minutes    numeric(7,2),
    words_per_minute      numeric(7,2),
    -- Hệ số biến thiên khoảng cách giữa các lượt nói; gần 0 = đều tuyệt đối, dấu hiệu không phải chép nguyên văn.
    gap_cv                numeric(7,4),
    suspect_non_verbatim  boolean       NOT NULL,
    CONSTRAINT lesson_metrics_pkey PRIMARY KEY (lesson_id),
    CONSTRAINT recorder_lesson_metrics_lesson_fkey FOREIGN KEY (lesson_id)
        REFERENCES recorder.lessons (lesson_id) ON DELETE CASCADE
);

ALTER TABLE recorder.lesson_metrics ENABLE ROW LEVEL SECURITY;

-- Score A (M1). Một buổi "đến hạn" khi đã qua giờ kết thúc theo lịch và không bị huỷ.
-- usable = có transcript, ghi ≥ 30 phút, có cả hai giọng (quy tắc A trong check-in 2026-11-06,
-- thêm điều kiện hai giọng từ lesson_metrics khi đã tính).
CREATE OR REPLACE VIEW recorder.v_weekly_recording AS
SELECT
    l.tutor_id,
    date_trunc('week', l.scheduled_start + interval '7 hours')::date AS week_start_vn,
    count(*)                                                        AS lessons_due,
    count(*) FILTER (WHERE l.storage_key IS NOT NULL AND coalesce(l.duration_sec, 0) > 0)
                                                                    AS recorded,
    count(*) FILTER (WHERE l.transcript_status = 'completed'
                       AND coalesce(l.duration_sec, 0) >= 1800
                       AND coalesce(m.both_voices, true))           AS usable,
    count(*) FILTER (WHERE m.suspect_non_verbatim)                  AS suspect_transcripts,
    round(avg(m.student_talk_share) FILTER (WHERE m.lesson_id IS NOT NULL), 4)
                                                                    AS avg_student_talk_share
FROM recorder.lessons l
LEFT JOIN recorder.lesson_metrics m ON m.lesson_id = l.lesson_id
WHERE l.scheduled_start IS NOT NULL
  AND coalesce(l.scheduled_end, l.scheduled_start) < (now() AT TIME ZONE 'utc')
  AND l.status <> 'discarded'
GROUP BY 1, 2;

COMMIT;

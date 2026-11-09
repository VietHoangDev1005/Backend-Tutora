-- =====================================================
-- V20261109 — Bỏ tiêu chí độ dài bản ghi khỏi score A (kế hoạch chất lượng buổi học, M1).
-- Quyết định của Khanh 2026-11-09, sau buổi họp sản phẩm cùng ngày: không còn tiêu chí
-- "ghi ≥ 30 phút" (toptutor-main 60-output/specs/recording-score.md, v0.1).
-- Một buổi "dùng được" = có transcript hoàn tất, thời lượng bản ghi hợp lệ (> 0 giây; không phải tiêu chí
-- độ dài, chỉ loại bản ghi hỏng có duration_sec âm) và có cả hai giọng (khi score B v0 đã tính).
--   * Chỉ thay định nghĩa cột usable của view recorder.v_weekly_recording; mọi cột khác giữ nguyên
--     (cùng tên, cùng kiểu, cùng thứ tự), nên CREATE OR REPLACE VIEW là đủ.
--   * Không đổi bảng, không đổi dữ liệu.
-- =====================================================
BEGIN;

CREATE OR REPLACE VIEW recorder.v_weekly_recording AS
SELECT
    l.tutor_id,
    date_trunc('week', l.scheduled_start + interval '7 hours')::date AS week_start_vn,
    count(*)                                                        AS lessons_due,
    count(*) FILTER (WHERE l.storage_key IS NOT NULL AND coalesce(l.duration_sec, 0) > 0)
                                                                    AS recorded,
    count(*) FILTER (WHERE l.transcript_status = 'completed'
                       AND coalesce(l.duration_sec, 0) > 0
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

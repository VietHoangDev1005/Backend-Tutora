-- =====================================================
-- V20261119 — Ghi âm: lưu model và phiên bản prompt đã viết báo cáo AI của từng buổi.
--   * recorder.lessons: thêm report_model (vd. "gemini-3.5-flash-lite") và report_prompt_version
--     (vd. "session-report-v3"), cùng kiểu với transcript_model. Backend ghi khi lưu ai_result.
-- Chỉ thêm cột (nullable), không đổi dữ liệu có sẵn: các buổi cũ để null.
-- =====================================================
BEGIN;

ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS report_model varchar(100);
ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS report_prompt_version varchar(60);

COMMIT;

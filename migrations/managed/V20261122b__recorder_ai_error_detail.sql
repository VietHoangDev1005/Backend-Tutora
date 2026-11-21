-- =====================================================
-- V20261122b — Ghi âm: lưu nguyên nhân thật khi AI viết báo cáo thất bại.
--   * recorder.lessons: thêm ai_error_detail, vd. "gemini 403 billing: Your billing account has an
--     outstanding balance…". Chỉ cho admin xem; ai_error giữ câu thông báo thân thiện cho gia sư
--     (app hiện ai_error trong ErrorMessage nên không thể ghi lỗi nhà cung cấp vào đó).
-- Chỉ thêm cột (nullable), không đổi dữ liệu có sẵn: các buổi cũ để null.
-- =====================================================
BEGIN;

ALTER TABLE recorder.lessons ADD COLUMN IF NOT EXISTS ai_error_detail varchar(400);

COMMIT;

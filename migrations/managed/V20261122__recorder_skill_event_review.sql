-- =====================================================
-- V20261122 — Topi: gia sư xem lại từng thay đổi kỹ năng của buổi.
--   * recorder.pupil_skill_event: thêm review_reason (lý do gia sư bác, vd. "Sai kỹ năng")
--     và corrected_node (nút gia sư chọn thay khi Topi gán nhầm kỹ năng).
-- Chỉ thêm cột (nullable), không đổi dữ liệu có sẵn.
-- =====================================================
BEGIN;

ALTER TABLE recorder.pupil_skill_event ADD COLUMN IF NOT EXISTS review_reason varchar(60);
ALTER TABLE recorder.pupil_skill_event ADD COLUMN IF NOT EXISTS corrected_node varchar(10);

COMMIT;

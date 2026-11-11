-- Rollback V20261111. Xoá toàn bộ dữ liệu Topi (kết quả chạy, kỹ năng, đề xuất).
BEGIN;
DROP VIEW IF EXISTS recorder.v_skill_coverage;
DROP TABLE IF EXISTS recorder.pupil_skill_event;
DROP TABLE IF EXISTS recorder.pupil_skill;
DROP TABLE IF EXISTS recorder.skill_node;
DROP TABLE IF EXISTS recorder.topi_run;
COMMIT;

-- Rollback V20261117. Xoá các nút lớp 1–5 và 10–12 chưa được dùng, rồi trả ràng buộc về lớp 6–9.
-- Nút đã có học sinh dùng (pupil_skill, pupil_skill_event) thì không xoá được: phải xoá dữ liệu đó trước.
BEGIN;
DELETE FROM recorder.skill_node WHERE grade NOT BETWEEN 6 AND 9;
ALTER TABLE recorder.skill_node DROP CONSTRAINT IF EXISTS recorder_skill_node_grade_check;
ALTER TABLE recorder.skill_node
    ADD CONSTRAINT recorder_skill_node_grade_check CHECK (grade BETWEEN 6 AND 9);
COMMIT;

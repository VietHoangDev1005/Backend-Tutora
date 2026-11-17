-- Rollback V20261117b. Xoá 43 nút mới chưa được dùng (tên 14 nút N đổi lại thì chạy lại V20261111).
BEGIN;
DELETE FROM recorder.skill_node WHERE id IN ('N6.14','N7.15') OR id ~ '^[HT][6-9]\.';
COMMIT;

-- =====================================================
-- V20261021 — Bản ghi âm không còn giữ 90 ngày: xoá ngay khi đã có báo cáo AI + bản chép lời
-- (quyết định 2026-10-21, PR #371 / RecorderAudioRetentionJob). Buổi xử lý lỗi hoặc bị huỷ vẫn
-- giữ tối đa 90 ngày để chạy lại. Bản chép lời vẫn 90 ngày, không đổi.
--   * Sửa privacy-app (VI + EN). data-deletion ghi "tối đa 90 ngày" — vẫn đúng, không sửa.
--   * Chỉ thay đúng câu về thời hạn bằng replace(), giữ nguyên các chỗ admin đã chỉnh qua CMS.
--     Nếu câu cũ đã bị sửa tay qua CMS thì migration này không đổi gì — kiểm tra bằng truy vấn cuối.
--   * Không nâng version: thời hạn ngắn hơn, có lợi cho người dùng, không cần đồng ý lại
--     (cùng cách làm với V20261005).
--   * Không đụng bản đã lưu trữ (status = 'archived'). Chạy lại không đổi gì thêm.
-- =====================================================
BEGIN;

UPDATE policy_documents
   SET content_markdown =
       replace(replace(replace(replace(content_markdown,
           'Tự động xoá **90 ngày** sau ngày ghi.',
           'Xoá ngay sau khi đã tạo xong báo cáo và bản chép lời (thường trong vài giờ); nếu xử lý lỗi, xoá chậm nhất **90 ngày** sau ngày ghi.'),
           'chỉ quản trị viên TopTutor được nghe khi xử lý khiếu nại',
           'trong thời gian còn lưu, chỉ quản trị viên TopTutor được nghe để xử lý sự cố. Khiếu nại được giải quyết dựa trên bản chép lời và báo cáo đã duyệt'),
           'Automatically deleted **90 days** after recording.',
           'Deleted as soon as the report and transcript are ready (usually within a few hours); if processing fails, deleted at the latest **90 days** after recording.'),
           'only TopTutor administrators may listen when handling complaints',
           'while it is kept, only TopTutor administrators may listen to resolve a processing problem. Complaints are handled from the transcript and the approved report')
 WHERE slug = 'privacy-app'
   AND status <> 'archived';

COMMIT;

-- Kiểm tra sau khi chạy (phải trả về 0 dòng):
--   SELECT slug, status FROM policy_documents
--    WHERE slug = 'privacy-app' AND status <> 'archived'
--      AND (content_markdown LIKE '%Tự động xoá **90 ngày** sau ngày ghi.%'
--        OR content_markdown LIKE '%Automatically deleted **90 days** after recording.%');

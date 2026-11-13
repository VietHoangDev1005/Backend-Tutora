-- =====================================================
-- V20261111 — Topi v1 (chạy bóng): kết quả tutora-ai /api/v1/topi/run và kỹ năng toán của học sinh
-- (topi-api-contract.md, phần "Backend (C#), additions"; skills-detector.md, "What the database keeps").
--   * recorder.topi_run          : một dòng mỗi buổi + phiên bản Topi; response jsonb nguyên văn.
--   * recorder.skill_node        : 56 nút kỹ năng lớp 6–9 (số và đại số) từ maths-skill-map.md.
--   * recorder.pupil_skill       : mức hiện tại của học sinh trên từng nút (chỉ đổi khi gia sư xác nhận).
--   * recorder.pupil_skill_event : mọi đề xuất đổi mức, kèm dòng transcript; job chỉ ghi 'proposed'.
--   * recorder.v_skill_coverage  : theo học sinh và lớp, số nút đã thấy ÷ số nút của lớp đó.
-- Chỉ thêm bảng và view mới trong schema recorder, không đổi dữ liệu có sẵn.
-- Bật RLS không kèm policy: chỉ backend (chủ bảng) đọc ghi; khoá public không đọc được.
-- =====================================================
BEGIN;

CREATE TABLE IF NOT EXISTS recorder.topi_run (
    lesson_id     uuid         NOT NULL,
    version       varchar(30)  NOT NULL,
    status        varchar(20)  NOT NULL,
    -- SHA-256 (hex) của request gửi tutora-ai: biết hai lần chạy có cùng đầu vào không.
    request_hash  varchar(64),
    response      jsonb,
    error         text,
    created_at    timestamp without time zone NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    CONSTRAINT topi_run_pkey PRIMARY KEY (lesson_id, version),
    CONSTRAINT recorder_topi_run_lesson_fkey FOREIGN KEY (lesson_id)
        REFERENCES recorder.lessons (lesson_id) ON DELETE CASCADE,
    CONSTRAINT recorder_topi_run_status_check CHECK (status IN ('ok', 'failed'))
);

CREATE INDEX IF NOT EXISTS ix_recorder_topi_run_created ON recorder.topi_run (created_at DESC);

CREATE TABLE IF NOT EXISTS recorder.skill_node (
    id       varchar(10)  NOT NULL,
    grade    smallint     NOT NULL,
    name_vi  text         NOT NULL,
    name_en  text,
    CONSTRAINT skill_node_pkey PRIMARY KEY (id),
    CONSTRAINT recorder_skill_node_grade_check CHECK (grade BETWEEN 6 AND 9)
);

CREATE TABLE IF NOT EXISTS recorder.pupil_skill (
    student_id         uuid         NOT NULL,
    node_id            varchar(10)  NOT NULL,
    first_seen_lesson  uuid,
    -- Ngày buổi học đầu tiên thấy kỹ năng (giờ Việt Nam).
    first_seen_at      date         NOT NULL,
    first_level        varchar(20)  NOT NULL,
    level              varchar(20)  NOT NULL,
    stars              smallint     NOT NULL DEFAULT 0,
    updated_at         timestamp without time zone NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    CONSTRAINT pupil_skill_pkey PRIMARY KEY (student_id, node_id),
    CONSTRAINT recorder_pupil_skill_student_fkey FOREIGN KEY (student_id)
        REFERENCES recorder.students (student_id) ON DELETE CASCADE,
    CONSTRAINT recorder_pupil_skill_node_fkey FOREIGN KEY (node_id)
        REFERENCES recorder.skill_node (id),
    CONSTRAINT recorder_pupil_skill_lesson_fkey FOREIGN KEY (first_seen_lesson)
        REFERENCES recorder.lessons (lesson_id) ON DELETE SET NULL,
    CONSTRAINT recorder_pupil_skill_first_level_check
        CHECK (first_level IN ('to_do', 'improving', 'standard', 'mastered')),
    CONSTRAINT recorder_pupil_skill_level_check
        CHECK (level IN ('to_do', 'improving', 'standard', 'mastered')),
    CONSTRAINT recorder_pupil_skill_stars_check CHECK (stars BETWEEN 0 AND 3)
);

CREATE TABLE IF NOT EXISTS recorder.pupil_skill_event (
    id            uuid         NOT NULL DEFAULT gen_random_uuid(),
    student_id    uuid         NOT NULL,
    node_id       varchar(10)  NOT NULL,
    lesson_id     uuid         NOT NULL,
    -- null khi kỹ năng mới thấy lần đầu (rule 'first_seen').
    from_level    varchar(20),
    to_level      varchar(20)  NOT NULL,
    star          boolean      NOT NULL DEFAULT false,
    rule          varchar(40),
    evidence      jsonb,
    status        varchar(20)  NOT NULL DEFAULT 'proposed',
    confirmed_by  varchar(50),
    confirmed_at  timestamp without time zone,
    created_at    timestamp without time zone NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    CONSTRAINT pupil_skill_event_pkey PRIMARY KEY (id),
    CONSTRAINT recorder_pupil_skill_event_student_fkey FOREIGN KEY (student_id)
        REFERENCES recorder.students (student_id) ON DELETE CASCADE,
    CONSTRAINT recorder_pupil_skill_event_node_fkey FOREIGN KEY (node_id)
        REFERENCES recorder.skill_node (id),
    CONSTRAINT recorder_pupil_skill_event_lesson_fkey FOREIGN KEY (lesson_id)
        REFERENCES recorder.lessons (lesson_id) ON DELETE CASCADE,
    CONSTRAINT recorder_pupil_skill_event_confirmed_by_fkey FOREIGN KEY (confirmed_by)
        REFERENCES public.users (user_id) ON DELETE SET NULL,
    CONSTRAINT recorder_pupil_skill_event_from_check
        CHECK (from_level IS NULL OR from_level IN ('to_do', 'improving', 'standard', 'mastered')),
    CONSTRAINT recorder_pupil_skill_event_to_check
        CHECK (to_level IN ('to_do', 'improving', 'standard', 'mastered')),
    CONSTRAINT recorder_pupil_skill_event_status_check
        CHECK (status IN ('proposed', 'confirmed', 'rejected'))
);

CREATE INDEX IF NOT EXISTS ix_recorder_pupil_skill_event_student
    ON recorder.pupil_skill_event (student_id, node_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_recorder_pupil_skill_event_lesson
    ON recorder.pupil_skill_event (lesson_id);

ALTER TABLE recorder.topi_run ENABLE ROW LEVEL SECURITY;
ALTER TABLE recorder.skill_node ENABLE ROW LEVEL SECURITY;
ALTER TABLE recorder.pupil_skill ENABLE ROW LEVEL SECURITY;
ALTER TABLE recorder.pupil_skill_event ENABLE ROW LEVEL SECURITY;

-- Bản nháp 2026-11-09 của maths-skill-map.md (bỏ dấu [check]); chạy lại thì cập nhật tên và lớp.
INSERT INTO recorder.skill_node (id, grade, name_vi) VALUES
    ('N6.01', 6, 'Thứ tự thực hiện phép tính với số tự nhiên'),
    ('N6.02', 6, 'Lũy thừa với số mũ tự nhiên; nhân, chia hai lũy thừa cùng cơ số'),
    ('N6.03', 6, 'Chia hết, dấu hiệu chia hết, số nguyên tố'),
    ('N6.04', 6, 'Ước chung, bội chung, ƯCLN, BCNN'),
    ('N6.05', 6, 'Số nguyên: tập hợp, số đối, so sánh'),
    ('N6.06', 6, 'Cộng, trừ số nguyên (trừ số âm)'),
    ('N6.07', 6, 'Nhân, chia số nguyên (quy tắc dấu)'),
    ('N6.08', 6, 'Quy tắc dấu ngoặc với số nguyên'),
    ('N6.09', 6, 'Phân số bằng nhau, tính chất cơ bản, rút gọn'),
    ('N6.10', 6, 'Quy đồng mẫu, so sánh, cộng trừ phân số'),
    ('N6.11', 6, 'Nhân, chia phân số; phân số của một số'),
    ('N6.12', 6, 'Số thập phân và các phép tính'),
    ('N6.13', 6, 'Tỉ số, tỉ số phần trăm'),
    ('N7.01', 7, 'Số hữu tỉ: biểu diễn, so sánh'),
    ('N7.02', 7, 'Cộng, trừ, nhân, chia số hữu tỉ'),
    ('N7.03', 7, 'Quy tắc dấu ngoặc và chuyển vế với số hữu tỉ'),
    ('N7.04', 7, 'Lũy thừa của số hữu tỉ; lũy thừa của số âm'),
    ('N7.05', 7, 'Căn bậc hai số học'),
    ('N7.06', 7, 'Số vô tỉ, số thực; giá trị tuyệt đối'),
    ('N7.07', 7, 'Tỉ lệ thức, dãy tỉ số bằng nhau'),
    ('N7.08', 7, 'Đại lượng tỉ lệ thuận, tỉ lệ nghịch'),
    ('N7.09', 7, 'Biểu thức đại số, tính giá trị'),
    ('N7.10', 7, 'Đa thức một biến: thu gọn, sắp xếp, bậc'),
    ('N7.11', 7, 'Nghiệm của đa thức một biến'),
    ('N7.12', 7, 'Cộng, trừ đa thức một biến'),
    ('N7.13', 7, 'Nhân đa thức một biến'),
    ('N7.14', 7, 'Chia đa thức một biến'),
    ('N8.01', 8, 'Đơn thức, đa thức nhiều biến, thu gọn'),
    ('N8.02', 8, 'Cộng, trừ đa thức nhiều biến'),
    ('N8.03', 8, 'Nhân đa thức với đa thức'),
    ('N8.04', 8, 'Chia đa thức cho đơn thức'),
    ('N8.05', 8, 'Hằng đẳng thức (a ± b)², a² − b²'),
    ('N8.06', 8, 'Hằng đẳng thức lập phương; tổng, hiệu hai lập phương'),
    ('N8.07', 8, 'Phân tích đa thức thành nhân tử (đặt nhân tử chung, dùng hằng đẳng thức, nhóm)'),
    ('N8.08', 8, 'Phân thức: điều kiện xác định, tính chất cơ bản, rút gọn'),
    ('N8.09', 8, 'Quy đồng, cộng, trừ phân thức (quy tắc dấu ngoặc)'),
    ('N8.10', 8, 'Nhân, chia phân thức'),
    ('N8.11', 8, 'Hàm số, mặt phẳng tọa độ, đồ thị'),
    ('N8.12', 8, 'Hàm số bậc nhất y = ax + b, hệ số góc'),
    ('N8.13', 8, 'Phương trình bậc nhất một ẩn'),
    ('N8.14', 8, 'Giải bài toán bằng cách lập phương trình'),
    ('N9.01', 9, 'Căn bậc hai, căn bậc ba của số thực'),
    ('N9.02', 9, 'Căn thức bậc hai: điều kiện xác định, √(A²) = |A|'),
    ('N9.03', 9, 'Biến đổi căn: đưa thừa số ra, vào dấu căn; khử mẫu; trục căn thức'),
    ('N9.04', 9, 'Rút gọn biểu thức chứa căn'),
    ('N9.05', 9, 'Phương trình tích (a₁x + b₁)(a₂x + b₂) = 0'),
    ('N9.06', 9, 'Phương trình chứa ẩn ở mẫu'),
    ('N9.07', 9, 'Phương trình bậc nhất hai ẩn; hệ hai phương trình'),
    ('N9.08', 9, 'Giải hệ bằng phương pháp thế, cộng đại số'),
    ('N9.09', 9, 'Giải bài toán bằng cách lập hệ phương trình'),
    ('N9.10', 9, 'Hàm số y = ax² (a ≠ 0), đồ thị'),
    ('N9.11', 9, 'Phương trình x² = a và phương trình bậc hai khuyết'),
    ('N9.12', 9, 'Phương trình bậc hai: biệt thức Δ, công thức nghiệm'),
    ('N9.13', 9, 'Định lí Viète và ứng dụng'),
    ('N9.14', 9, 'Giải bài toán bằng cách lập phương trình bậc hai'),
    ('N9.15', 9, 'Bất đẳng thức; bất phương trình bậc nhất một ẩn')
ON CONFLICT (id) DO UPDATE SET grade = EXCLUDED.grade, name_vi = EXCLUDED.name_vi;

-- Độ phủ (cho nhóm, không phải điểm của học sinh hay gia sư): theo học sinh và lớp,
--   nodes_seen     = nút có trong pupil_skill (đã xác nhận),
--   nodes_detected = nút có trong pupil_skill hoặc có đề xuất chưa bị từ chối (gồm cả chạy bóng).
-- Chỉ các học sinh đã có ít nhất một dòng kỹ năng hoặc đề xuất.
CREATE OR REPLACE VIEW recorder.v_skill_coverage AS
WITH detected AS (
    SELECT student_id, node_id FROM recorder.pupil_skill
    UNION
    SELECT student_id, node_id FROM recorder.pupil_skill_event WHERE status <> 'rejected'
)
SELECT
    s.student_id,
    n.grade,
    count(ps.node_id)                                         AS nodes_seen,
    count(d.node_id)                                          AS nodes_detected,
    count(*)                                                  AS nodes_total,
    round(count(ps.node_id)::numeric / count(*), 4)           AS coverage,
    round(count(d.node_id)::numeric / count(*), 4)            AS coverage_detected
FROM recorder.students s
CROSS JOIN recorder.skill_node n
LEFT JOIN recorder.pupil_skill ps ON ps.student_id = s.student_id AND ps.node_id = n.id
LEFT JOIN detected d             ON d.student_id = s.student_id AND d.node_id = n.id
WHERE EXISTS (SELECT 1 FROM detected x WHERE x.student_id = s.student_id)
GROUP BY s.student_id, n.grade;

COMMIT;

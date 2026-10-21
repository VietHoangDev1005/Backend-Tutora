# Sao lưu DB hằng đêm

Supabase gói Free không có backup tự động. Workflow `.github/workflows/db-backup.yml` chạy lúc
**02:00 giờ VN mỗi đêm**:

1. `pg_dump` hai schema `public` và `recorder` (định dạng custom, có nén);
2. kiểm tra file đọc được bằng `pg_restore --list`;
3. mã hoá bằng [age](https://age-encryption.org) với **khoá công khai**;
4. lưu file `.dump.age` thành artifact của lượt chạy, **giữ 30 ngày**.

Bản chưa mã hoá chỉ nằm trên đĩa của runner trong vài giây rồi bị xoá; runner bị huỷ sau mỗi
lượt. Ai đọc được repo cũng tải được artifact, nhưng không có khoá bí mật thì không giải mã được.
Khoá bí mật không bao giờ được đưa lên GitHub.

## Không có trong bản sao lưu

- **File trên Supabase Storage**: transcript JSON (giữ 90 ngày) và audio. Audio không giữ lại: bị xoá
  ngay khi đã có báo cáo AI và transcript (quyết định 2026-10-21), nên không có gì để sao lưu.
  Muốn giữ transcript lâu hơn 90 ngày thì cần một cách sao lưu khác.
- Schema của Supabase (`auth`, `storage`, ...), schema `hangfire` (hàng đợi job), role và quyền.
- Extension: khi khôi phục phải tạo `pgcrypto` và `vector` trước.

## Cài đặt (một lần)

1. **Đổi password DB trước.** `.env` cũ chứa thông tin DB đã bị lộ trong sự cố 25/9.
   Supabase → Project Settings → Database → *Reset database password*, rồi cập nhật
   `ConnectionStrings__DefaultConnection` của backend trên server.
2. **Tạo cặp khoá age trên máy của mình**, không làm trên server:
   ```bash
   age-keygen -o toptutor-backup.key
   ```
   Lệnh in ra khoá công khai (`age1...`). Cất **toàn bộ file `toptutor-backup.key`** vào
   password manager rồi xoá file khỏi máy. Mất khoá này thì không mở được bản sao lưu nào.
3. **Thêm 2 secret** trong GitHub → repo → Settings → Secrets and variables → Actions:

   | Secret | Giá trị |
   |---|---|
   | `BACKUP_DATABASE_URL` | Chuỗi **Session pooler** (Supabase → Connect → Session pooler, port 5432), thêm `?sslmode=require`: `postgresql://postgres.<project-ref>:<password>@aws-0-ap-southeast-1.pooler.supabase.com:5432/postgres?sslmode=require`. Runner GitHub chỉ có IPv4, mà kết nối trực tiếp của Supabase gói Free chỉ có IPv6, nên phải dùng pooler. |
   | `BACKUP_AGE_RECIPIENT` | Khoá công khai `age1...` ở bước 2 |

4. **Merge vào `main`.** GitHub chỉ chạy lịch từ nhánh mặc định.
5. **Chạy thử một lần**: Actions → *Nightly DB backup* → *Run workflow*. Log phải có dòng
   `Dump OK: … bảng` (hiện là 105 bảng).
6. **Khôi phục thử một lần** theo mục dưới, vào Postgres local. Bản sao lưu chưa khôi phục thử thì
   chưa chắc dùng được.

## Khôi phục

```bash
# 1. Tải bản mới nhất
gh run list --repo superteen02092003/Tutora-Backend --workflow db-backup.yml --limit 5
gh run download <run-id> --repo superteen02092003/Tutora-Backend

# 2. Giải mã (khoá lấy từ password manager, xoá file khoá sau khi xong)
age --decrypt --identity toptutor-backup.key --output toptutor.dump db-backup-<run-id>/toptutor-*.dump.age

# 3. Khôi phục vào DB TRỐNG: project Supabase mới, hoặc Postgres 17 local
psql "<target-url>" -c 'CREATE EXTENSION IF NOT EXISTS pgcrypto; CREATE EXTENSION IF NOT EXISTS vector;'
pg_restore --no-owner --no-privileges --dbname "<target-url>" toptutor.dump
# Lỗi duy nhất được phép: schema "public" already exists (DB mới đã có sẵn schema này).

# 4. Xoá bản rõ
shred -u toptutor.dump    # macOS: rm -P toptutor.dump
```

Không khôi phục đè lên production khi chưa thống nhất với cả team. Bản rõ chứa dữ liệu cá nhân:
không gửi qua chat, không commit, xoá ngay khi xong.

## Lưu ý vận hành

- **Lỗi thì GitHub gửi email** cho người sửa workflow gần nhất. Không có email không có nghĩa là
  không lỗi: thỉnh thoảng nên mở tab Actions để xem.
- **Dung lượng**: gói Free của GitHub cho repo private có quota lưu artifact giới hạn. Mỗi bản vài
  MB × 30 ngày là vừa; nếu DB lớn lên thì giảm `retention-days`.
- **Supabase Free tạm dừng project** sau 7 ngày không có truy cập. Khi đó backup sẽ lỗi.
- **Phiên bản**: `PG_MAJOR` trong workflow phải bằng bản Postgres của Supabase (hiện là 17).
  Nếu Supabase nâng bản thì `pg_dump` phải nâng theo.

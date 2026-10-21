#!/usr/bin/env bash
# Sao lưu DB production (schema public + recorder) thành một file pg_dump đã mã hoá bằng age.
#
# Biến môi trường:
#   BACKUP_DATABASE_URL   chuỗi kết nối Postgres (Session pooler của Supabase, sslmode=require)
#   BACKUP_AGE_RECIPIENT  khoá CÔNG KHAI age (age1...). Khoá bí mật KHÔNG bao giờ nằm trên GitHub.
#   BACKUP_OUT_DIR        thư mục ghi file .age (mặc định: ./backup-out)
#   BACKUP_SCHEMAS        các schema cần dump, cách nhau bằng dấu cách (mặc định: "public recorder")
#   BACKUP_MIN_BYTES      file dump nhỏ hơn mức này thì coi là hỏng (mặc định: 100000)
#
# Bản rõ chỉ nằm tạm trên đĩa của máy chạy (runner GitHub bị huỷ sau mỗi lượt) đủ lâu để
# pg_restore --list kiểm tra file đọc được, rồi bị xoá ngay sau khi mã hoá.
set -euo pipefail

: "${BACKUP_DATABASE_URL:?thiếu BACKUP_DATABASE_URL}"
: "${BACKUP_AGE_RECIPIENT:?thiếu BACKUP_AGE_RECIPIENT}"
OUT_DIR="${BACKUP_OUT_DIR:-./backup-out}"
SCHEMAS="${BACKUP_SCHEMAS:-public recorder}"
MIN_BYTES="${BACKUP_MIN_BYTES:-100000}"

case "$BACKUP_AGE_RECIPIENT" in
  age1*) ;;
  *) echo "BACKUP_AGE_RECIPIENT phải là khoá công khai age (age1...), không phải khoá bí mật." >&2; exit 1 ;;
esac

mkdir -p "$OUT_DIR"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
work="$(mktemp -d)"
plain="$work/toptutor-$stamp.dump"
cleanup() { [ -f "$plain" ] && { shred -u "$plain" 2>/dev/null || rm -f "$plain"; }; rmdir "$work" 2>/dev/null || true; }
trap cleanup EXIT

schema_args=()
for s in $SCHEMAS; do schema_args+=(--schema="$s"); done

echo "pg_dump $(pg_dump --version | awk '{print $NF}') → schemas: $SCHEMAS"
pg_dump "$BACKUP_DATABASE_URL" \
  --format=custom --compress=6 \
  --no-owner --no-privileges \
  "${schema_args[@]}" \
  --file="$plain"

bytes="$(stat -c %s "$plain" 2>/dev/null || wc -c < "$plain")"
if [ "$bytes" -lt "$MIN_BYTES" ]; then
  echo "File dump chỉ có $bytes byte (< $MIN_BYTES) — coi như hỏng." >&2
  exit 1
fi

# Đọc được mục lục thì file dump không hỏng; đếm số bảng để ghi log.
tables="$(pg_restore --list "$plain" | grep -c ' TABLE DATA ' || true)"
echo "Dump OK: $bytes byte, $tables bảng."

age --encrypt --recipient "$BACKUP_AGE_RECIPIENT" --output "$OUT_DIR/toptutor-$stamp.dump.age" "$plain"
echo "Đã mã hoá: $OUT_DIR/toptutor-$stamp.dump.age"

#!/usr/bin/env bash
# Nạp mọi migration trong db/ theo thứ tự ở db/thu-tu-nap.txt vào một cơ sở dữ
# liệu TRỐNG. Mỗi tệp chạy trong một giao dịch riêng, dừng ngay ở lỗi đầu tiên.
#
# Lệnh psql lấy từ biến PSQL, mặc định là "psql" (dùng PGHOST, PGDATABASE...).
# Ví dụ với Docker, không mở cổng ra máy chủ:
#   PSQL="docker exec -i t03-pg psql -U postgres -d sandat" db/nap-thu.sh
set -euo pipefail

DB_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PSQL="${PSQL:-psql}"

count=0
while IFS= read -r line; do
  case "$line" in ''|'#'*) continue ;; esac
  file="$DB_DIR/$line"
  if [[ ! -f "$file" ]]; then
    echo "Thiếu tệp migration: db/$line" >&2
    exit 1
  fi
  echo "== nạp db/$line"
  # shellcheck disable=SC2086
  $PSQL -q -X -v ON_ERROR_STOP=1 --single-transaction < "$file"
  count=$((count + 1))
done < "$DB_DIR/thu-tu-nap.txt"

echo "Đã nạp $count tệp migration, không lỗi."

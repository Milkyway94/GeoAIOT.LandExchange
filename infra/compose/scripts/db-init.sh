#!/usr/bin/env bash
# Nạp lược đồ db/ vào PostgreSQL của Compose bằng db/nap-thu.sh (db/ mount chỉ đọc ở /db).
# Chạy lại an toàn: đủ mười schema thì bỏ qua; chưa có schema nào thì nạp; nạp dở thì dừng
# và yêu cầu make db-reset (nap-thu.sh chỉ nạp vào cơ sở dữ liệu trống).
# Sau đó luôn đặt mật khẩu cho chín tài khoản svc_* (db-accounts.sh, task T1.9).
# Kết nối qua PGHOST, PGUSER, PGPASSWORD, PGDATABASE do docker-compose.yml truyền vào.
set -euo pipefail

SCHEMAS="'common','identity','land_parcel','pricing','shared','transaction','document','blockchain','notification','reporting'"
EXPECTED=10

present=$(psql -X -At -v ON_ERROR_STOP=1 -c \
  "SELECT count(*) FROM pg_namespace WHERE nspname IN (${SCHEMAS})")

if [[ "$present" == "$EXPECTED" ]]; then
  echo "Lược đồ đã nạp đủ ${EXPECTED} schema, bỏ qua."
elif [[ "$present" != "0" ]]; then
  echo "Lược đồ nạp dở (${present}/${EXPECTED} schema). Chạy: make db-reset" >&2
  exit 1
else
  PSQL="psql" /db/nap-thu.sh
fi

/scripts/db-accounts.sh

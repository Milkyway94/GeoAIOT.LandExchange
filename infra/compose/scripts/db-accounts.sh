#!/usr/bin/env bash
# Đặt mật khẩu cho chín tài khoản svc_* (db/common/migrations/V002__roles.sql tạo với
# PASSWORD NULL) theo db/README.md "Mật khẩu và cách chạy migration khi triển khai": băm SCRAM
# phía máy khách, câu lệnh SQL chỉ chứa chuỗi SCRAM. Mật khẩu lấy từ biến môi trường
# SVC_<TÊN>_PG_PASSWORD (.env.example chỉ có giá trị dev). Chạy mỗi lần db-init chạy: đổi mật
# khẩu trong .env rồi make up là quay vòng.
#
# Chỉ máy phát triển. Môi trường thật lấy mật khẩu từ kho bí mật, không từ tệp .env.
set -euo pipefail

SCRAM=/scripts/pg-scram.pl
SERVICES=(identity land_parcel transaction pricing blockchain notification reporting document integration_gateway)

for svc in "${SERVICES[@]}"; do
  role="svc_${svc}"
  var="SVC_${svc^^}_PG_PASSWORD"
  hash=$(perl "$SCRAM" "$var")
  psql -X -q -v ON_ERROR_STOP=1 -v role="$role" -v hash="$hash" <<'SQL'
ALTER ROLE :"role" PASSWORD :'hash';
SQL
  echo "Đã đặt mật khẩu cho ${role} (từ ${var})."
done

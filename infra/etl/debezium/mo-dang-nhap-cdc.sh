#!/bin/sh
# Mở đăng nhập cho vai trò gddd_cdc (db/common/migrations/V003__cdc.sql tạo NOLOGIN) và đặt mật khẩu từ biến môi
# trường. Chạy bằng tài khoản quản trị cụm (PGHOST, PGUSER, PGPASSWORD, PGDATABASE). Không sửa db/: đây là bước
# triển khai, mật khẩu là bí mật của môi trường.
set -eu
: "${DEBEZIUM_PG_PASSWORD:?}"
psql -v ON_ERROR_STOP=1 -v pw="$DEBEZIUM_PG_PASSWORD" <<'SQL'
ALTER ROLE gddd_cdc WITH LOGIN PASSWORD :'pw';
SQL
echo "gddd_cdc đã mở đăng nhập"

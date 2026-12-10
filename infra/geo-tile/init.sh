#!/usr/bin/env bash
# Dựng phần CSDL của geo-tile (task T1.9): vai trò, schema geo_tile, hàm MVT, rồi mở đăng nhập
# cho geo_tile_reader với mật khẩu từ GEO_TILE_PG_PASSWORD (băm SCRAM phía máy khách, như
# db/README.md). Chạy bằng siêu người dùng, sau db-init. Chạy lại an toàn.
# Kết nối qua PGHOST, PGUSER, PGPASSWORD, PGDATABASE do docker-compose.yml truyền vào.
set -euo pipefail

SQL_DIR=/geo-tile/sql
SCRAM=/scripts/pg-scram.pl

for f in "$SQL_DIR"/*.sql; do
  echo "Nạp ${f##*/}"
  psql -X -q -v ON_ERROR_STOP=1 -f "$f"
done

hash=$(perl "$SCRAM" GEO_TILE_PG_PASSWORD)
psql -X -q -v ON_ERROR_STOP=1 -v hash="$hash" <<'SQL'
ALTER ROLE geo_tile_reader LOGIN PASSWORD :'hash';
SQL
echo "geo_tile_reader: LOGIN, mật khẩu từ GEO_TILE_PG_PASSWORD."

#!/usr/bin/env bash
# Kiểm thử đường ETL Data Lake → dbt → ClickHouse trên DỮ LIỆU GIẢ LẬP (task T4.1).
# Dựng MinIO và ClickHouse tạm (tên t41-etl-*), nạp dòng CDC giả lập vào bucket, chạy "dbt build" (model và
# test), kiểm kết quả, so cột bảng đích với mart-columns.txt, chạy lại lần hai (idempotent), rồi dọn.
# Chạy từ gốc kho: bash infra/etl/kiem-thu/kiem-thu.sh
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../../.." && pwd)"
ETL="$ROOT/infra/etl"
NET=t41-etl-net
MINIO_IMAGE=cgr.dev/chainguard/minio@sha256:8f5871e8b468f4495c6c25abd7823e8b41dd8e74eb3c6befc0447a22bcb24ad5
CH_IMAGE=clickhouse/clickhouse-server:24.8-alpine
DBT_IMAGE=t41-etl-dbt:local
# Tài khoản tạm của container kiểm thử (không phải bí mật của môi trường nào).
LAKE_USER=t41lake
LAKE_PASS="t41-lake-$RANDOM$RANDOM"
CH_USER=t41
CH_PASS="t41-ch-$RANDOM$RANDOM"
WORK="$(mktemp -d)"

cleanup() {
  [[ "${KEEP:-0}" == "1" ]] && return
  docker rm -f t41-etl-minio t41-etl-ch >/dev/null 2>&1 || true
  docker network rm "$NET" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

docker network create "$NET" >/dev/null
docker run -d --name t41-etl-minio --network "$NET" -e MINIO_ROOT_USER="$LAKE_USER" -e MINIO_ROOT_PASSWORD="$LAKE_PASS" \
  "$MINIO_IMAGE" server /data >/dev/null
docker run -d --name t41-etl-ch --network "$NET" --ulimit nofile=262144:262144 \
  -e CLICKHOUSE_USER="$CH_USER" -e CLICKHOUSE_PASSWORD="$CH_PASS" -e CLICKHOUSE_DEFAULT_ACCESS_MANAGEMENT=1 \
  "$CH_IMAGE" >/dev/null
docker build -q -t "$DBT_IMAGE" "$ETL/dbt" >/dev/null

python3 -I "$ETL/kiem-thu/tao-du-lieu-gia-lap.py" "$WORK/lake"
chmod -R a+rX "$WORK"

for _ in $(seq 1 60); do
  docker exec t41-etl-ch clickhouse-client --user "$CH_USER" --password "$CH_PASS" -q "SELECT 1" >/dev/null 2>&1 && break
  sleep 1
done
docker run --rm --network "$NET" -v "$WORK/lake:/lake:ro" --entrypoint /bin/sh "$MINIO_IMAGE" -c \
  "for i in \$(seq 1 60); do mc alias set t41 http://t41-etl-minio:9000 '$LAKE_USER' '$LAKE_PASS' >/dev/null 2>&1 && break; sleep 1; done; \
   mc mb --ignore-existing t41/data-lake >/dev/null && mc cp --recursive --quiet /lake/cdc t41/data-lake/ >/dev/null"

run_dbt() {
  docker run --rm --network "$NET" \
    -e CLICKHOUSE_HOST=t41-etl-ch -e CLICKHOUSE_USER="$CH_USER" -e CLICKHOUSE_PASSWORD="$CH_PASS" \
    -e LAKE_URL=http://t41-etl-minio:9000/data-lake -e LAKE_ACCESS_KEY="$LAKE_USER" -e LAKE_SECRET_KEY="$LAKE_PASS" \
    "$DBT_IMAGE" once
}

ch() { docker exec -i t41-etl-ch clickhouse-client --user "$CH_USER" --password "$CH_PASS" "$@"; }

echo "== dbt build lần 1"
run_dbt
echo "== kiểm kết quả"
errors="$(ch --multiquery < "$ETL/kiem-thu/kiem-tra-ket-qua.sql")"
if [[ -n "$errors" ]]; then
  echo "$errors"
  exit 1
fi

echo "== so cột bảng đích với mart-columns.txt"
ch -q "SELECT table, name, type FROM system.columns WHERE database = 'reporting' ORDER BY table, position FORMAT TSVRaw" > "$WORK/columns.tsv"
diff -u "$ETL/dbt/mart-columns.txt" "$WORK/columns.tsv"

echo "== dbt build lần 2 (chạy lại không đổi số liệu)"
run_dbt
errors="$(ch --multiquery < "$ETL/kiem-thu/kiem-tra-ket-qua.sql")"
if [[ -n "$errors" ]]; then
  echo "$errors"
  exit 1
fi
[[ "$(ch -q 'SELECT count() FROM reporting.etl_run')" == "2" ]] || { echo "etl_run phải có 2 lần"; exit 1; }
echo "ETL đạt"

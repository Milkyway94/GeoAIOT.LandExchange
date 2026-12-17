#!/bin/sh
# Chạy "dbt build" (dựng bảng và chạy test) theo chu kỳ. Lần chạy lỗi không ghi mốc etl_run, nên
# reporting-service tiếp tục trả meta.aggregated_at của lần đạt gần nhất.
# CẦN CHỐT: T4.1-ETL-SCHEDULE — chu kỳ ETL (docs/03 mục 14.1 không nêu). Mặc định 900 giây.
set -u
INTERVAL="${DBT_INTERVAL_SECONDS:-900}"
if [ "${1:-}" = "once" ]; then
  exec dbt build --fail-fast
fi
while true; do
  dbt build || echo "dbt build lỗi; chạy lại ở chu kỳ sau"
  sleep "$INTERVAL"
done

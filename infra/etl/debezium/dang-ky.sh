#!/bin/sh
# Đăng ký (hoặc cập nhật) connector Debezium PostgreSQL với Kafka Connect.
# Biến: CONNECT_URL (mặc định http://debezium:8083), DEBEZIUM_PG_HOST, DEBEZIUM_PG_DB, DEBEZIUM_PG_PASSWORD,
# DEBEZIUM_TOPIC_REPLICATION (mặc định 3; môi trường phát triển một broker đặt 1). Mật khẩu chỉ đọc từ biến môi
# trường, không ghi vào tệp nào trong kho.
# CẦN CHỐT: định dạng sự kiện CDC JSON hay Avro/Schema Registry (docs/05 mục 5.15). Mặc định JSON để không cần
# Schema Registry; đổi thì đổi cả infra/etl/dbt/macros/cdc_latest.sql.
set -eu
CONNECT_URL="${CONNECT_URL:-http://debezium:8083}"
: "${DEBEZIUM_PG_HOST:?}" "${DEBEZIUM_PG_DB:?}" "${DEBEZIUM_PG_PASSWORD:?}"
DEBEZIUM_TOPIC_REPLICATION="${DEBEZIUM_TOPIC_REPLICATION:-3}"
DIR="$(dirname "$0")"

for _ in $(seq 1 90); do
  curl -fsS "$CONNECT_URL/connectors" >/dev/null 2>&1 && break
  sleep 2
done

escape() { printf '%s' "$1" | sed -e 's/[\/&|\\]/\\&/g' -e 's/"/\\\\"/g'; }
config="$(sed -n '/"config": {/,/^  }/p' "$DIR/gddd-postgres.json" | sed '1d;$d' \
  | sed -e "s|\${DEBEZIUM_PG_HOST}|$(escape "$DEBEZIUM_PG_HOST")|" \
        -e "s|\${DEBEZIUM_PG_DB}|$(escape "$DEBEZIUM_PG_DB")|" \
        -e "s|\${DEBEZIUM_PG_PASSWORD}|$(escape "$DEBEZIUM_PG_PASSWORD")|" \
        -e "s|\${DEBEZIUM_TOPIC_REPLICATION}|$(escape "$DEBEZIUM_TOPIC_REPLICATION")|")"
printf '{%s}' "$config" | curl -fsS -X PUT -H "Content-Type: application/json" --data-binary @- \
  "$CONNECT_URL/connectors/gddd-postgres/config" >/dev/null
echo "Đã đăng ký connector gddd-postgres"

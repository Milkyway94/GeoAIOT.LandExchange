#!/usr/bin/env bash
# Tạo topic Kafka theo infra/compose/kafka/topics.txt (sinh từ contracts/events/catalog.yaml).
# Chạy lại an toàn (--if-not-exists).
# CẦN CHỐT: EV-02 — số phân vùng, hệ số nhân bản, thời gian giữ. Máy phát triển: một broker,
# hệ số nhân bản 1, số phân vùng lấy từ KAFKA_TOPIC_PARTITIONS.
set -euo pipefail

BOOTSTRAP="${KAFKA_BOOTSTRAP:-kafka:9092}"
PARTITIONS="${KAFKA_TOPIC_PARTITIONS:-1}"
TOPICS_FILE="${TOPICS_FILE:-/config/topics.txt}"
BIN=/opt/kafka/bin

count=0
while IFS= read -r topic; do
  case "$topic" in ''|'#'*) continue ;; esac
  "$BIN/kafka-topics.sh" --bootstrap-server "$BOOTSTRAP" --create --if-not-exists \
    --topic "$topic" --partitions "$PARTITIONS" --replication-factor 1 >/dev/null
  count=$((count + 1))
done < "$TOPICS_FILE"

echo "Đã bảo đảm ${count} topic theo ${TOPICS_FILE}."

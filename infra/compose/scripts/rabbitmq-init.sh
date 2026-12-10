#!/bin/sh
# Nạp exchange, queue, binding từ infra/compose/rabbitmq/definitions.json (sinh từ
# contracts/events/rabbitmq.yaml) qua HTTP API quản trị. Nạp lại an toàn: định nghĩa trùng
# được giữ nguyên. Người dùng và mật khẩu lấy từ biến môi trường, không nằm trong definitions.json.
set -eu

URL="http://${RABBITMQ_HOST:-rabbitmq}:15672/api/definitions"
curl -fsS -u "${RABBITMQ_DEFAULT_USER}:${RABBITMQ_DEFAULT_PASS}" \
  -H "content-type: application/json" -X POST --data-binary @/config/definitions.json "$URL"
echo "Đã nạp định nghĩa RabbitMQ."

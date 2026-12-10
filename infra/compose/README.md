# infra/compose — hạ tầng máy phát triển

Docker Compose cho đủ hạ tầng bảng 13.3 (`docs/13-ke-hoach-thuc-thi.md`) ở mức máy phát triển: mỗi
thành phần một instance, không Patroni, không TLS. Không dùng cho môi trường nào khác.

## Chạy

```bash
cp .env.example .env        # tuỳ chọn: đổi mật khẩu, đổi cổng
make up                     # dựng, chờ mọi healthcheck (docker compose up -d --wait)
make ps                     # trạng thái
make logs S=ilis-mock       # nhật ký một dịch vụ
make db-reset               # xoá volume PostgreSQL, nạp lại lược đồ db/
make mocks-test             # test tự động của giả lập iLIS
make down                   # dừng, giữ volume
make down-v                 # dừng và xoá volume ("make down -v" là cờ version của make)
```

Biến môi trường của container lấy từ `.env.example` ở gốc kho rồi đè bằng `.env` (gitignore).
Cổng máy chủ đọc từ `.env` khi chạy qua Makefile; không có `.env` thì dùng mặc định dưới đây.
Mọi cổng chỉ gắn `127.0.0.1`.

## Dịch vụ

| Dịch vụ | Image | Cổng máy chủ → container | Healthcheck |
|---|---|---|---|
| `postgres` | `postgis/postgis:16-3.4` | 15432 → 5432 | `pg_isready` |
| `db-init` (chạy một lần) | `postgis/postgis:16-3.4` | — | thoát 0 sau khi nạp `db/` bằng `db/nap-thu.sh` |
| `redis` | `redis:7-alpine` | 15479 → 6379 | `redis-cli ping` |
| `elasticsearch` | `elasticsearch:8.17.4` | 15492 → 9200 | `_cluster/health` vàng trở lên |
| `kafka` (KRaft, một broker) | `apache/kafka:3.7.2` | 15494 → 9094 (`localhost:15494`) | `kafka-broker-api-versions.sh` |
| `kafka-init` (chạy một lần) | `apache/kafka:3.7.2` | — | thoát 0 sau khi tạo topic |
| `rabbitmq` | `rabbitmq:3.13-management-alpine` | 15472 → 5672, 15473 → 15672 | `rabbitmq-diagnostics check_port_connectivity` |
| `rabbitmq-init` (chạy một lần) | `curlimages/curl:8.11.1` | — | thoát 0 sau khi nạp định nghĩa |
| `minio` | `minio/minio:RELEASE.2025-04-08T15-41-24Z` | 15400 → 9000, 15401 → 9001 | `mc ready local` |
| `clickhouse` | `clickhouse/clickhouse-server:24.8-alpine` | 15423 → 8123, 15424 → 9000 | `/ping` |
| `keycloak` (dev mode, chưa có realm) | `quay.io/keycloak/keycloak:26.4.7` | 15480 → 8080 | `/health/ready` cổng 9000 |
| `ilis-mock` | dựng từ `infra/mocks/ilis` | 15490 → 8080 | `ilis-mock -healthcheck` |

Trong mạng Compose các service gọi nhau bằng tên dịch vụ (`postgres:5432`, `kafka:9092`,
`rabbitmq:5672`, `ilis-mock:8080`...).

Không thuộc thư mục này: `pg_tileserv` và gateway (T1.9), realm Keycloak (T2.1), mạng Besu (T5.2,
không chạy trong cụm của sàn), Prometheus và Grafana (chưa giao task).

## Lược đồ

`db-init` mount `db/` chỉ đọc, chạy `db/nap-thu.sh` theo `db/thu-tu-nap.txt`. Chạy lại an toàn:
đủ mười schema thì bỏ qua; nạp dở thì dừng và yêu cầu `make db-reset`.

## Sự kiện

`kafka/topics.txt` và `rabbitmq/definitions.json` là tệp **sinh** từ `contracts/events/catalog.yaml`
và `contracts/events/rabbitmq.yaml` bằng `scripts/sinh-cau-hinh-su-kien.py`. Hợp đồng đổi thì chạy
`make gen-events`; `make gen-events-check` báo lệch.

- Topic: mỗi `kafka_topic` của catalog, cộng một topic dead letter `gddd.domain.dlt.<service>` cho
  mỗi service tiêu thụ (`dead_letter_topic_pattern`). Kafka tắt tự tạo topic.
- Số phân vùng, hệ số nhân bản, thời gian giữ: `CẦN CHỐT: EV-02`. Máy phát triển dùng
  `KAFKA_TOPIC_PARTITIONS` (mặc định 1), hệ số nhân bản 1.
- RabbitMQ: exchange `gddd.tasks` (direct), `gddd.dlx` (topic); queue quorum `x-delivery-limit = 5`,
  dead letter sang `gddd.dlx`; `gddd.tasks.dlq` nhận mọi khoá từ `gddd.dlx`.

## Giả lập iLIS

Xem `infra/mocks/ilis/README.md`. Thử nhanh:

```bash
curl -s -H "Authorization: Bearer $ILIS_MOCK_TOKEN" localhost:15490/ilis/v1/parcels/ILIS-GL-000001
curl -s -i -H "Authorization: Bearer $ILIS_MOCK_TOKEN" -H 'X-Mock-Scenario: http_503' \
  localhost:15490/ilis/v1/parcels/ILIS-GL-000001
```

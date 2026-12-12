# notification-service

Service Go (bảng 13.3) gửi thông báo theo mẫu có phiên bản qua Zalo, SMS, thư điện tử và trong
ứng dụng (docs/02 mục 4; task T2.4). Không quyết định khi nào có việc xảy ra: nhận tác vụ trên
RabbitMQ, nghe sự kiện hồ sơ trên Kafka.

## Luồng

```
service nguồn ──tác vụ──▶ RabbitMQ gddd.tasks ─┬─ notification.dispatch.zalo   ─▶ Zalo ZNS (giả lập infra/mocks/zalo)
                                               ├─ notification.dispatch.sms    ─▶ SMS brandname (giả lập infra/mocks/sms)
Kafka gddd.domain.case ─▶ events ─tác vụ in_app┤─ notification.dispatch.email  ─▶ SMTP (mailpit ở dev)
  (case.state_changed, case.supplement_        └─ notification.dispatch.in_app ─▶ chỉ ghi bảng notification
   requested, case.rejected)                     lỗi quá 1 + 5 lần giao, hoặc lỗi dữ liệu ─▶ gddd.dlx ─▶ gddd.tasks.dlq
```

Mỗi tác vụ: chọn phiên bản mẫu đang phát hành (hoặc phiên bản ghim), dựng nội dung, ghi một dòng
`notification` (khoá tư vấn theo `dedup_key`, chống trùng kể cả qua phân vùng), gửi qua kênh với
`notification.id` làm khoá chống trùng phía nhà cung cấp, ghi `sent` hoặc `failed` + `retry_count`.

## Mẫu thông báo

`internal/template/catalog/<code>.v<N>.json`, mỗi tệp một phiên bản bất biến. `versions.lock` giữ
SHA-256 nội dung từng phiên bản: sửa hay xoá một phiên bản đã khoá thì kiểm thử và khởi động đều lỗi.
Đổi câu chữ là thêm tệp `v<N+1>` rồi thêm dòng khoá:

```
GDDD_PRINT_TEMPLATE_LOCK=1 go test -run TestBuiltinCatalogMatchesLock -v ./internal/template/
```

Biến thay thế phải khớp đúng danh sách của phiên bản; giá trị chứa số định danh, số điện thoại,
thư điện tử bị từ chối (không gửi dữ liệu cá nhân ngoài mẫu đã duyệt).

## Thông điệp tác vụ (đề xuất, `CẦN CHỐT: T2.4-TASK-SCHEMA`)

```json
{"schema_version": 1, "dedup_key": "case_state_changed:<case_id>:<mốc>", "template_code": "case_state_changed",
 "template_version": 0, "channel": "sms", "recipient": {"kind": "citizen", "id": "<uuid>"},
 "address": "0912345678", "variables": {"case_code": "HS-2026-000123", "state_label": "Đã tiếp nhận"},
 "case_id": "<uuid>", "deep_link": "/ho-so/<uuid>"}
```

AMQP `message_id` là UUID ổn định cho tác vụ (khử trùng Redis 24 giờ), `type` = `notification.dispatch`,
khoá định tuyến = `channel`.

## HTTP

`/healthz`, `/readyz` (PostgreSQL, RabbitMQ, Redis). Hộp thư trong ứng dụng (đề xuất, `CẦN CHỐT:
T2.4-INAPP-API`, chưa có trong OpenAPI): `GET /api/v1/notifications`, `POST /api/v1/notifications/{id}/read`
(token realm công dân), `GET /api/v1/admin/notifications`, `POST /api/v1/admin/notifications/{id}/read`
(token realm cán bộ). Phạm vi theo người nhận lọc ở câu truy vấn.

## Lệnh

```
make build vet test fmt-check
make test-integration   # cần Docker
make lint               # golangci-lint bằng Docker
make docker
```

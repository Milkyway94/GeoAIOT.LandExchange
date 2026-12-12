# notification-service

Service Go (bảng 13.3) gửi thông báo theo mẫu có phiên bản qua Zalo, SMS, thư điện tử và trong
ứng dụng (docs/02 mục 4; task T2.4, T2.4b). Không quyết định khi nào có việc xảy ra: nhận tác vụ trên
RabbitMQ, nghe sự kiện trên Kafka.

## Luồng

```
service nguồn ──tác vụ──▶ RabbitMQ gddd.tasks ─┬─ notification.dispatch.zalo   ─▶ Zalo ZNS (giả lập infra/mocks/zalo)
                                               ├─ notification.dispatch.sms    ─▶ SMS brandname (giả lập infra/mocks/sms)
Kafka gddd.domain.case ─────▶ events ─tác vụ──┤─ notification.dispatch.email  ─▶ SMTP (mailpit ở dev)
Kafka gddd.domain.security ─▶ events ─tác vụ──└─ notification.dispatch.in_app ─▶ chỉ ghi bảng notification
                                                 sai schema, lỗi dữ liệu, hoặc lỗi quá 1 + 5 lần giao ─▶ gddd.tasks.dlq
```

Mỗi tác vụ: kiểm thân theo `contracts/events/tasks/notification.dispatch.v1.schema.json` (bản sao
nhúng ở `internal/dispatch/contract/`, kiểm thử đòi trùng từng byte với hợp đồng), chọn phiên bản mẫu
đang phát hành (hoặc phiên bản ghim) từ `notification_template_version`, dựng nội dung, ghi khoá vào
`notification_dedup_key` rồi dòng `notification` kèm `template_version_no` trong cùng giao dịch, gửi qua
kênh với `notification.id` làm khoá chống trùng phía nhà cung cấp, ghi `sent` hoặc `failed` + `retry_count`.

Sự kiện:

- `case.state_changed`, `case.supplement_requested`, `case.rejected`: mọi công dân là bên của hồ sơ
  (CaseAccessService) nhận trong ứng dụng; kênh ngoài theo `GetCitizenContactPreferences` (kênh công dân
  chọn ∩ kênh của mẫu, chủ đề mẫu thuộc chủ đề công dân chọn, tài khoản ACTIVE, địa chỉ hợp lệ).
- `security.session_revoked` (revoked_by_self = false): chủ tài khoản nhận trong ứng dụng, mẫu
  `officer_session_revoked`, kèm người thực hiện (`actor.label`) và lý do đã che dữ liệu cá nhân (QT-SS8).

## Mẫu thông báo

Lưu ở `notification.notification_template` và `notification_template_version` (db/notification V003).
Phiên bản rời trạng thái nháp không sửa được nội dung (trigger `trg_ntv_content_frozen` và store không
có câu lệnh sửa). Quản lý qua `/api/v1/admin/templates/**` (docs/04 mục 3.19): `template.read`,
`template.draft` (soạn, sửa với `If-Match`, xem thử), `template.publish` (phát hành, thu hồi); người
phát hành khác người soạn (`PUBLISH_SELF_APPROVAL_FORBIDDEN`). Phát hành và thu hồi ghi
`audit.entry_recorded` vào `notification.outbox_event` cùng giao dịch; job phát lên Kafka.

**Nạp mẫu khởi tạo** (không qua migration vì `db/` thuộc contract-owner; OpenAPI không có tuyến tạo
đầu mục mẫu):

```
notification-service -config cau-hinh.env -seed-templates -seed-drafted-by <officer.id người soạn>
```

Lệnh ghi đầu mục và **bản nháp v1** cho bốn mẫu ở `internal/template/seed/` (ba mẫu v1 của T2.4 và
`officer_session_revoked`), chỉ khi mẫu chưa có phiên bản nào; chạy lại không đổi gì. Sau đó một lãnh
đạo khác người soạn phát hành từng bản nháp:
`POST /api/v1/admin/templates/{code}/drafts/{draft_id}/publish`. Chưa phát hành thì tác vụ dùng mẫu đó
vào dead letter.

## HTTP

`/healthz`, `/readyz` (PostgreSQL, RabbitMQ, Redis). Hộp thư trong ứng dụng (docs/04 mục 3.19a):
`GET /api/v1/notifications`, `POST /api/v1/notifications/{id}/read` (realm công dân, tra
`ResolveCitizenBySubject` theo `vneid_subject_id`), `GET /api/v1/admin/notifications`,
`POST /api/v1/admin/notifications/{id}/read` (realm cán bộ, tra `GetOfficerAccessContextByExternalId`
theo `sub`, kiểm phiên theo `sid`). Phạm vi theo người nhận lọc ở câu truy vấn.

## Phân vùng

`notification.ensure_notification_partitions(GDDD_PARTITION_MONTHS_AHEAD)` chạy lúc khởi động (lỗi
thì không khởi động) và mỗi `GDDD_PARTITION_INTERVAL` (mặc định 24h); cảnh báo khi phân vùng DEFAULT có dòng.

## Lệnh

```
make build vet test fmt-check
make test-integration   # cần Docker
make lint               # golangci-lint bằng Docker
make docker
```

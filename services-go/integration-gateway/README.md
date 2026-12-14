# integration-gateway (Go, task T1.7)

Đầu nối VNPT iLIS theo `docs/05-tich-hop.md` mục 5.2 và 5.9. iLIS là nguồn gốc: service chỉ
đọc, so khớp với bản sao trên sàn (qua gRPC `LandParcelService`) và ghi lệch vào
`land_parcel.sync_error_queue`; không ghi đè, không tự hoà giải.

## Thành phần

| Gói | Việc |
|---|---|
| `internal/ilis` | Client HTTP: timeout, giới hạn tần suất, thử lại theo nhóm lỗi (transport, rate_limit; auth và contract không thử lại), bộ ngắt mạch, kiểm lược đồ phản hồi, che đường dẫn |
| `internal/monitor` | Ghi `integration_call_log` cho mọi lần gọi; đánh giá healthy, degraded, down; phát `integration.degraded` |
| `internal/syncer` | Phiên `ilis_full` theo lịch, `ilis_delta` theo lịch và theo webhook; so khớp bốn loại lệch |
| `internal/reconcile` | Quy tắc so khớp: chủ sử dụng, diện tích (ngưỡng tham số), địa chỉ cũ trước 01/7/2025, Giấy chứng nhận |
| `internal/store` | PostgreSQL bằng tài khoản `svc_integration_gateway`; ghi sự kiện vào hộp thư ra cùng giao dịch |
| `internal/outbox` | Chuyển hộp thư ra sang Kafka theo `libs/go/kafka` |
| `internal/grpcapi` | `IlisService.GetIlisParcelSnapshot`, `QueueReconcileRequest` (QT-P5, ghi `sync_error_queue` mỗi `request_id` một mục), `GetIlisAvailability` (QT-P6) |
| `internal/webhook` | `GET /healthz`, `GET /readyz`, `POST /api/v1/webhooks/ilis`; gắn thêm tuyến quản trị |
| `internal/adminapi` | Task T2.10: `GET /api/v1/admin/sync-errors`, `GET /api/v1/admin/sync-errors/{id}`, `POST /api/v1/admin/sync-errors/{id}/resolve` (`parcel.sync.resolve`), `GET /api/v1/admin/sync-jobs` (`integration.log.read`, task T2.10c), `POST /api/v1/admin/sync-jobs` (`parcel.sync.trigger`, bắt buộc `Idempotency-Key`); lỗi PostgreSQL ánh xạ qua `libs/go/apperr/pgerr` |
| `internal/anchor` | Chỉ đọc trạng thái ghi mốc của quyết định (`AnchorService.BatchGetRecordAnchorStatus`, `sync_error_resolution`) cho `SyncError.anchor`: null khi chưa quyết định hoặc không đọc được, `pending` khi chưa vào lô; không mã giả |
| `internal/auth` | Kiểm token realm cán bộ: JWKS, `iss`, `aud` (`gddd-admin-api`), thời hạn |
| `internal/access` | Mã quyền, phạm vi phường xã và trạng thái phiên đọc từ `identity-service` (`AccessService.GetOfficerAccessContextByExternalId` với `sub`, `sid` của token) ở mỗi yêu cầu |
| `internal/partition` | Tạo trước phân vùng tháng của `integration_call_log` (`land_parcel.ensure_integration_call_log_partitions`) khi khởi động và mỗi ngày |
| `internal/resolution` | Quy tắc phán quyết lỗi đồng bộ (hành động theo mã lỗi QT-I7, `no_action` → `ignored` QT-I8, QT-I3), tuần tự hoá chuẩn và băm bản ghi ghi mốc `sync_error_resolution` |
| `internal/idempotency` | Khoá `Idempotency-Key` trên Redis, 24 giờ (docs/04 mục 1.6) |

Tuyến quản trị lọc phạm vi phường xã ở tầng truy vấn: giao dịch đặt sáu biến phiên `app.*` của
cán bộ, chính sách hàng `p_sync_error_scope` (land_parcel V008) lọc theo cột `admin_unit_code` và
`admin_unit_candidate_codes`; tiến trình nền (bộ đồng bộ, monitor, bộ tiêu thụ khoá thửa, hộp thư
ra) chạy với `app.actor_kind = system` (`p_sync_error_system`). Ngoài phạm vi trả 404. Mỗi quyết
định xử lý ghi `audit.entry_recorded` kèm `ledger_record` `sync_error_resolution` và
`sync.error_resolved` (QT-I6) vào hộp thư ra trong cùng giao dịch.

Lệch tái phát (task T2.10e, docs/03 mục 10.5, docs/04 QT-I10, land_parcel V011): mỗi đối tượng
nhiều nhất một dòng mở. Có dòng mở thì gom; không có thì xét dòng đóng gần nhất: quyết định
`confirm_platform` hoặc `ignored` và `platform_value`, `external_value` bằng đúng thì chỉ tăng
`occurrence_count`, `last_seen_at` của dòng đóng (CẦN CHỐT: CC-186); còn lại mở dòng `open` mới,
phát `sync.error_queued` (thửa bị khoá lại). Khoá tư vấn theo đối tượng tuần tự hoá các lượt đồng
bộ chạy cùng lúc. Giá trị đối chiếu không chứa trường đổi theo mỗi lượt; danh sách chủ sử dụng
sắp theo thứ tự cố định để so `jsonb` ổn định.

Không có khoá cấu hình nào tắt nhật ký gọi kết nối hay ghi mốc. Khoá cấu hình xem
`config.example.env` và `internal/config/config.go`.

## Lệnh

```bash
make build vet test fmt-check
make test-integration   # cần Docker: PostGIS, Kafka (testcontainers), giả lập iLIS dựng từ infra/mocks/ilis
make lint               # golangci-lint v2.6.2 trong Docker
make docker             # ngữ cảnh build là gốc kho
```

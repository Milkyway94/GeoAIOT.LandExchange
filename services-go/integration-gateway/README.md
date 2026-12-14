# integration-gateway (Go, task T1.7)

Đầu nối VNPT iLIS theo `docs/05-tich-hop.md` mục 5.2 và 5.9. iLIS là nguồn gốc: service chỉ
đọc, so khớp với bản sao trên sàn (qua gRPC `LandParcelService`) và ghi lệch vào
`land_parcel.sync_error_queue`; không ghi đè, không tự hoà giải.

## Thành phần

| Gói | Việc |
|---|---|
| `internal/ilis` (T4.11) | `previous_certificates` của iLIS (giả lập) vào cùng danh sách Giấy chứng nhận với giấy hiện hành: `ilis.parcel_snapshot_synced.certificates` và `GetIlisParcelSnapshotResponse.certificates`; `replaced_by_certificate_no` chỉ khi iLIS báo trường này và `status = replaced`, không đoán từ giấy hiện hành (docs/05 mục 5.2) |
| `internal/idmask` | Mẫu che số định danh duy nhất (docs/09 mục 9.4, T4.C0): 4 chữ số đầu, mỗi chữ số giữa một `•`, 3 chữ số cuối; không quá 7 chữ số che toàn bộ; chuỗi không toàn chữ số (đã che kiểu khác) không dựng. `owner_ref_masked` của `ilis.parcel_snapshot_synced` và `national_id_masked` của chủ sử dụng iLIS đều dựng lại từ `national_id`, không chuyển `national_id_masked` do iLIS gửi (task T4.11) |
| `internal/ilis` | Client HTTP: timeout, giới hạn tần suất, thử lại theo nhóm lỗi (transport, rate_limit; auth và contract không thử lại), bộ ngắt mạch, kiểm lược đồ phản hồi, che đường dẫn |
| `internal/monitor` | Ghi `integration_call_log` cho mọi lần gọi; đánh giá healthy, degraded, down; phát `integration.degraded` |
| `internal/syncer` | Phiên `ilis_full` theo lịch, `ilis_delta` theo lịch và theo webhook; so khớp bốn loại lệch |
| `internal/reconcile` | Quy tắc so khớp: chủ sử dụng, diện tích (ngưỡng tham số), địa chỉ cũ trước 01/7/2025, Giấy chứng nhận |
| `internal/store` | PostgreSQL bằng tài khoản `svc_integration_gateway`; ghi sự kiện vào hộp thư ra cùng giao dịch |
| `internal/outbox` | Chuyển hộp thư ra sang Kafka theo `libs/go/kafka` |
| `internal/grpcapi` | `IlisService.GetIlisParcelSnapshot`, `QueueReconcileRequest` (QT-P5, ghi `sync_error_queue` mỗi `request_id` một mục), `GetIlisAvailability` (QT-P6) |
| `internal/webhook` | `GET /healthz`, `GET /readyz`, `POST /api/v1/webhooks/ilis`; task T3.1: `POST /api/v1/webhooks/payment-gateway`, `/treasury`, `/notary` (kiểm chữ ký trên thân thô trước khi đọc, sai thì 401 kèm kiểm toán `webhook.signature_invalid`; che dữ liệu cá nhân; biên nhận idempotent theo mã của đối tác; nhật ký gọi chiều vào); gắn thêm tuyến quản trị |
| `internal/adminapi` | Task T2.10: `GET /api/v1/admin/sync-errors`, `GET /api/v1/admin/sync-errors/{id}`, `POST /api/v1/admin/sync-errors/{id}/resolve` (`parcel.sync.resolve`), `GET /api/v1/admin/sync-jobs` (`integration.log.read`, task T2.10c), `POST /api/v1/admin/sync-jobs` (`parcel.sync.trigger`, bắt buộc `Idempotency-Key`); task T3.1: `/api/v1/admin/integrations*` (danh sách tám đầu nối và số liệu, chi tiết, `PATCH` lịch đồng bộ và ngưỡng độ trễ với `If-Match`, nhật ký gọi theo con trỏ và bộ lọc, chi tiết một lần gọi, kết xuất có ngưỡng phê duyệt, bật và tắt ghi tạm nội dung có thời hạn với người duyệt khác người bật); lỗi PostgreSQL ánh xạ qua `libs/go/apperr/pgerr` |
| `internal/anchor` | Chỉ đọc trạng thái ghi mốc của quyết định (`AnchorService.BatchGetRecordAnchorStatus`, `sync_error_resolution`) cho `SyncError.anchor`: null khi chưa quyết định hoặc không đọc được, `pending` khi chưa vào lô; không mã giả |
| `internal/auth` | Kiểm token realm cán bộ: JWKS, `iss`, `aud` (`gddd-admin-api`), thời hạn |
| `internal/access` | Mã quyền, phạm vi phường xã và trạng thái phiên đọc từ `identity-service` (`AccessService.GetOfficerAccessContextByExternalId` với `sub`, `sid` của token) ở mỗi yêu cầu |
| `internal/partition` | Tạo trước phân vùng tháng của `integration_call_log` (`land_parcel.ensure_integration_call_log_partitions`) khi khởi động và mỗi ngày |
| `internal/resolution` | Quy tắc phán quyết lỗi đồng bộ (hành động theo mã lỗi QT-I7, `no_action` → `ignored` QT-I8, QT-I3), tuần tự hoá chuẩn và băm bản ghi ghi mốc `sync_error_resolution` |
| `internal/idempotency` | Khoá `Idempotency-Key` trên Redis, 24 giờ (docs/04 mục 1.6) |
| `internal/connector` | Task T3.1: client HTTP/JSON dùng chung của bốn đầu nối đối tác, cùng khung với `internal/ilis` (thời hạn, giới hạn tần suất, thử lại theo nhóm lỗi, bộ ngắt mạch, kiểm lược đồ, ký thân yêu cầu, ghi `integration_call_log` mọi lần gọi, đường dẫn theo mẫu đã che) |
| `internal/signature` | Ký và kiểm chữ ký HMAC-SHA256 trên `"<unix giây>.<thân thô>"` (`X-Signature`, `X-Signature-Timestamp`), nhiều khoá khi xoay khoá; đề xuất phía sàn, `CẦN CHỐT: CC-16, CC-15, CC-17, CC-18` |
| `internal/payment` | Cổng thanh toán Dịch vụ công quốc gia: tạo yêu cầu (idempotent theo `order_code`, phản hồi lệch số tiền là lỗi lược đồ), tra trạng thái; kết quả chỉ tạm tin, căn cứ là đối soát Kho bạc |
| `internal/treasury` | Kho bạc: mở tài khoản tạm giữ cọc, đọc số dư, gửi **đề nghị** chi (sàn không rút tiền), sao kê cho `treasury_reconcile` |
| `internal/tax` | Thuế: gửi tờ khai, đọc thông báo nghĩa vụ (sàn không tự tính thuế), gửi xác nhận đã nộp (lệch số tiền là `BusinessError`) |
| `internal/notary` | Công chứng: chuyển hồ sơ (bốn khoản Điều 55 cộng kiểm bổ sung thứ năm, chỉ gửi khi kiểm lại ngăn chặn `clear`), tra hồ sơ |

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

Bốn đầu nối đối tác (task T3.1) chưa có dịch vụ gRPC cho `transaction-service` vì `contracts/proto` chưa có
hợp đồng; webhook đối tác ghi biên nhận với `processed_at` rỗng (chờ hợp đồng sự kiện để chuyển tiếp). Bật ghi tạm
nội dung (`integration_verbose_window`) chỉ ghi cửa sổ, kiểm toán `config_change` nhạy cảm; service chưa lưu nội
dung thông điệp (`payload_capture` luôn `none`, `CẦN CHỐT: CC-124`).

Task T3.8 (hợp đồng T3.C2): `SubmitTaxDeclaration` đọc `case_id` (trường 8); metadata `x-gddd-case-id` chỉ còn
dự phòng một mốc, bỏ ở Mốc 4. Giá khai 0 chỉ nhận với `gift`, `inheritance`. `result_code` của nhật ký gọi theo
danh mục `IntegrationResultCode` (QT-IL10, gói `internal/resultcode`): mã ngoài danh mục không ghi được, bộ lọc
trả 400. Mỗi đầu nối có `success_rate_24h`. Kết quả Điều 55 gửi công chứng nguyên giá trị `pass`, `fail`,
`manual_check`. Cảnh báo `security.alert_raised`: bật, tắt ghi tạm (kể cả tự tắt khi hết hạn, `internal/verbosesweep`
quét mỗi phút, ghi kiểm toán `config_change` tác nhân system) và webhook sai chữ ký (cả iLIS lẫn đối tác).

Không có khoá cấu hình nào tắt nhật ký gọi kết nối hay ghi mốc. Khoá cấu hình xem
`config.example.env` và `internal/config/config.go`.

## Lệnh

```bash
make build vet test fmt-check
make test-integration   # cần Docker: PostGIS, Kafka (testcontainers), giả lập iLIS, Cổng thanh toán, Kho bạc, Thuế, công chứng dựng từ infra/mocks
make lint               # golangci-lint v2.6.2 trong Docker
make docker             # ngữ cảnh build là gốc kho
```

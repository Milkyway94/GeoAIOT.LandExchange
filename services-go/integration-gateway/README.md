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
| `internal/grpcapi` | `IlisService.GetIlisParcelSnapshot` |
| `internal/webhook` | `GET /healthz`, `GET /readyz`, `POST /api/v1/webhooks/ilis` |

Không có khoá cấu hình nào tắt nhật ký gọi kết nối hay ghi mốc. Khoá cấu hình xem
`config.example.env` và `internal/config/config.go`.

## Lệnh

```bash
make build vet test fmt-check
make test-integration   # cần Docker: PostGIS, Kafka (testcontainers), giả lập iLIS dựng từ infra/mocks/ilis
make lint               # golangci-lint v2.6.2 trong Docker
make docker             # ngữ cảnh build là gốc kho
```

# libs/go — building blocks cho service Go

Module `gddd-cantho/libs/go` (`CẦN CHỐT: T0.5-GO-MODULE`, tên tạm theo `docs/02` mục 7).
Dùng cho `blockchain-service`, `notification-service`, `integration-gateway` (bảng 13.3).

| Gói | Việc |
|---|---|
| `gen/proto` | Mã Go sinh từ `contracts/proto` (message, client và server gRPC) |
| `config` | Nạp cấu hình từ tệp `KEY=VALUE` và biến môi trường, kiểm khoá bắt buộc; từ chối mọi khoá bật/tắt ghi mốc |
| `log` | `slog` JSON, gắn `request_id`, `trace_id`, `span_id`; che CCCD, số điện thoại, email |
| `masking` | Mẫu che số định danh duy nhất của `docs/09` mục 9.4 (`MaskNationalID`, `MaskNationalIDWith`, `NormalizeMaskedNationalID`; 4 đầu, 3 cuối, `CẦN CHỐT: CC-222`); cùng kết quả với `Gddd.DataMasking` bên .NET, hai bên kiểm trên `libs/testdata/masking/national_id.json` (T4.15). `log.MaskNationalID` là bí danh |
| `requestid` | Mã truy vết `X-Request-Id` trong context |
| `otel` | Khởi tạo OpenTelemetry (OTLP/gRPC), stats handler gRPC, middleware HTTP |
| `apperr` | Mã lỗi `docs/04` mục 1.4–1.5, ánh xạ HTTP và gRPC theo `contracts/proto/LOI.md` (`ErrorInfo`, `BadRequest`; kiểm thử đọc thẳng bảng của LOI.md, cùng cách với `Gddd.Errors` bên .NET) |
| `apperr/pgerr` | Ánh xạ lỗi PostgreSQL (`pgconn.PgError`) sang mã chương 04 theo bảng "Ánh xạ lỗi cơ sở dữ liệu dùng chung" ở `docs/04` mục 1.5 (T2.12); cùng kết quả với `Gddd.Errors.DatabaseConstraintErrors`, `DatabaseErrors` bên .NET |
| `jcs` | Dạng chuẩn JSON RFC 8785 và đối tượng được ký năm khoá của `docs/09` mục 9.4a (`SignedAction`, `NormalizeTargetVersion`, SHA-256); cùng chuỗi byte với `Gddd.Signing` bên .NET, hai bên kiểm trên `libs/testdata/jcs/vectors.json` (T2.15) |
| `grpcserver` | Khung server gRPC: health, reflection chỉ ở `dev`, interceptor log, recover, ánh xạ lỗi |
| `kafka` | Vỏ sự kiện `envelope.v1`, producer, consumer khử trùng theo `event_id`, dead letter `gddd.domain.dlt.<service>` |
| `rabbitmq` | Khai báo `gddd.tasks`, `gddd.dlx`, quorum queue `x-delivery-limit = 5`; publisher confirm; consumer |
| `dedup` | Kho khử trùng (Redis 24 giờ; bản bộ nhớ cho kiểm thử) |
| `retry` | Số lần thử lại (5), `Permanent`, giãn cách (`CẦN CHỐT: EV-04`) |

## Mã sinh từ `.proto`

Mẫu sinh mã là `contracts/proto/buf.gen.go.yaml` (hợp đồng, tách ở T1.C3); `scripts/gen-proto.sh`
dùng thẳng tệp đó, không giữ bản sao trong `libs/go`. Mã sinh **được commit** vào `gen/proto`: service Go và CI build được mà không cần buf và
plugin. Khi `contracts/proto` đổi, chạy `make gen` rồi commit; `make gen-check` (dùng trong CI)
báo lỗi nếu mã đã commit lệch hợp đồng. Script cài buf, `protoc-gen-go`,
`protoc-gen-go-grpc` bằng `go install` với phiên bản ghim vào `libs/go/.bin`, chỉ dùng plugin
cục bộ: không gửi tệp `.proto` ra buf.build.

## Lệnh

```
make build vet test fmt-check
make test-integration   # cần Docker
make gen-check
make lint               # golangci-lint chạy bằng Docker
```

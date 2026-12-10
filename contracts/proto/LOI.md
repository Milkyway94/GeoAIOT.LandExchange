# Mang mã lỗi chương 04 qua gRPC

**Trạng thái: đề xuất của tài liệu** (task T1.C3), dựng lại từ cách `libs/go/apperr` (task T1.3)
đã hiện thực. Bản Technical Design của chủ đầu tư chốt gọi nội bộ bằng gRPC (ADR-006) nhưng
không quy định cách mang mã lỗi; quy ước dưới đây chưa phải bản chốt.

Nguồn của mã lỗi, mã HTTP và câu hiển thị vẫn là [chương 04](../../docs/04-api.md) mục 1.4–1.5.
Tệp này chỉ quy định cách một service trả lỗi cho service khác qua gRPC sao cho bên gọi trả
tiếp ra HTTP mà **không mất mã** và **không mất `reason`** (QT-ER1).

## 1. Cấu trúc lỗi trên dây

Mọi lỗi nghiệp vụ trả bằng `google.rpc.Status` (gRPC rich error model) gồm:

| Phần | Giá trị |
|---|---|
| `code` | Mã gRPC theo bảng mục 3. |
| `message` | Câu tiếng Việt mặc định của mã (QT-ER2), đúng cột "Câu hiển thị" của chương 04 mục 1.5. Không ghép chuỗi cơ sở dữ liệu, không lộ tên bảng, tên cột, dấu vết kỹ thuật. |
| `details[]` một `google.rpc.ErrorInfo` | Bắt buộc với mọi lỗi mang mã chương 04. |
| `details[]` một `google.rpc.BadRequest` | Chỉ khi có lỗi theo trường (tương ứng `details` của chương 04 mục 1.4). |

`google.rpc.ErrorInfo`:

| Trường | Giá trị |
|---|---|
| `reason` | Mã chương 04 nguyên văn, ví dụ `CASE_INVALID_TRANSITION`. Không đặt mã mới ở đây. |
| `domain` | `gddd-cantho`. `CẦN CHỐT: T0.5-GO-MODULE` — domain đi theo tên gốc module; đổi cùng lúc với `go_package_prefix` khi đã chốt. Bên nhận chỉ tin `reason` khi `domain` khớp. |
| `metadata["db_reason"]` | Chuỗi lý do **nguyên văn** do cơ sở dữ liệu trả về. **Bắt buộc** với chín mã nhóm ràng buộc cơ sở dữ liệu (chương 04 mục 1.5: `CASE_TYPE_INCOMPATIBLE`, `CASE_PARTIAL_SCOPE_REQUIRED`, `CASE_PARTIAL_SCOPE_UNDEFINED`, `CASE_PARTIAL_AREA_EXCEEDED`, `CASE_LEASE_TERM_EXCEEDS_LAND_TERM`, `CASE_INHERITANCE_SHARE_INVALID`, `CASE_PARTY_ROLE_MISSING`, `CASE_TYPE_DETAIL_MISSING`, `COMPATIBILITY_MATRIX_NOT_LOADED`); có thể có với `INTERNAL_ERROR` theo QT-ER3. Không tóm lược, không dịch. |

`google.rpc.BadRequest.field_violations[]`: `field` là tên trường (snake_case như chương 04),
`description` là giá trị `issue` của chương 04 mục 1.4.

`request_id` không đi trong lỗi: service ở biên HTTP trả `request_id` của chính yêu cầu HTTP
(chương 04 mục 1.8); truy vết xuyên service đi bằng ngữ cảnh OpenTelemetry trong metadata gRPC.

## 2. Bên nhận

1. Có `ErrorInfo` với `domain = gddd-cantho` và `reason` là mã chương 04: giữ nguyên mã,
   `db_reason` thành `reason` của phản hồi HTTP, `BadRequest` thành `details`. Mã thuộc nhóm
   ràng buộc cơ sở dữ liệu mà thiếu `db_reason` thì coi là lỗi hợp đồng, trả `INTERNAL_ERROR`
   (không trả một trong chín mã khi không có `reason`, theo tinh thần QT-ER3).
2. Không có `ErrorInfo` của sàn (lỗi mạng, hết hạn chờ, lỗi của thư viện gRPC): ánh xạ theo
   mã gRPC ở bảng mục 4.

## 3. Ánh xạ mã chương 04 → mã gRPC

Chọn theo ngữ nghĩa chuẩn của gRPC (tài liệu `google.rpc.Code`), không suy máy móc từ mã HTTP:
`INVALID_ARGUMENT` khi lỗi nằm ở chính đối số, bất kể trạng thái hệ thống;
`FAILED_PRECONDITION` khi trạng thái hệ thống không cho phép và gọi lại y nguyên sẽ vẫn lỗi;
`ABORTED` cho xung đột đồng thời mà bên gọi đọc lại rồi thử lại được; `ALREADY_EXISTS` cho trùng;
`UNAVAILABLE` chỉ khi thử lại có thể thành công.

| HTTP (chương 04) | gRPC mặc định | Ngoại lệ theo mã |
|---|---|---|
| 400 | `INVALID_ARGUMENT` | — |
| 401 | `UNAUTHENTICATED` | — |
| 403 | `PERMISSION_DENIED` | `CONSENT_REQUIRED` → `FAILED_PRECONDITION` (thiếu đồng ý là trạng thái của hồ sơ người dùng, không phải thiếu quyền) |
| 404 | `NOT_FOUND` | — |
| 409 | `ABORTED` | `CONFLICT_DUPLICATE`, `IDEMPOTENCY_KEY_REUSED` → `ALREADY_EXISTS`; `PAYMENT_ALREADY_SETTLED`, `LEDGER_CUTOVER_NOT_READY` → `FAILED_PRECONDITION` (đọc lại rồi gọi lại vẫn lỗi) |
| 422 | `FAILED_PRECONDITION` | `AUTH_PASSWORD_POLICY_VIOLATION`, `SESSION_REVOKE_REASON_REQUIRED`, `CASE_REJECT_REASON_REQUIRED` → `INVALID_ARGUMENT` (lỗi ở chính đối số) |
| 429 | `RESOURCE_EXHAUSTED` | — |
| 500 | `INTERNAL` | — |
| 502 | `UNAVAILABLE` | — |
| 503 | `UNAVAILABLE` | `INTEGRATION_NOT_CONNECTED` → `FAILED_PRECONDITION` (đầu nối chưa kết nối, thử lại không giúp; chương 04: "không thử lại", xử lý thủ công) |

Mã HTTP mà service ở biên trả ra luôn lấy từ cột HTTP của chương 04 theo mã trong
`ErrorInfo.reason`, không suy ngược từ mã gRPC.

## 4. Mã gRPC không kèm `ErrorInfo` → mã chương 04

| gRPC | Mã chương 04 |
|---|---|
| `INVALID_ARGUMENT` | `VALIDATION_FAILED` |
| `NOT_FOUND` | `NOT_FOUND` |
| `PERMISSION_DENIED` | `PERMISSION_DENIED` |
| `UNAUTHENTICATED` | `AUTH_REQUIRED` |
| `ALREADY_EXISTS` | `CONFLICT_DUPLICATE` |
| `ABORTED` | `CONFLICT_STALE_VERSION` |
| `RESOURCE_EXHAUSTED` | `RATE_LIMITED` |
| còn lại, kể cả `UNAVAILABLE` và `DEADLINE_EXCEEDED` | `INTERNAL_ERROR` |

`INTEGRATION_UNAVAILABLE` chương 04 định nghĩa là **hệ thống ngoài** không phản hồi; một service
nội bộ không gọi được không phải hệ thống ngoài, nên không ánh xạ sang mã này. Khi
`integration-gateway` gặp hệ thống ngoài không phản hồi, nó trả `INTEGRATION_UNAVAILABLE` kèm
`ErrorInfo`, và mã đi nguyên vẹn theo mục 2 bước 1.

## 5. Hiện trạng hai thư viện (moc-1, sau task T1.2b)

- `libs/go/apperr` (`grpc.go`, `codes.go`): khớp toàn bộ tệp này; tệp này dựng từ đó (T1.3).
- `libs/dotnet/Gddd.Errors` (`GrpcErrors.cs`, `ErrorCatalog.cs`): khớp tệp này từ commit
  `f287f02` (task T1.2b). Mang lỗi bằng `google.rpc.Status` trong `grpc-status-details-bin`
  với `ErrorInfo` và `BadRequest` như mục 1 (bỏ trailer riêng `gddd-error-code`,
  `gddd-error-reason-bin`, `gddd-request-id`); mã gRPC theo từng mã như mục 3; lỗi không kèm
  `ErrorInfo` ánh xạ theo mục 4 (`UNAVAILABLE`, `DEADLINE_EXCEEDED` thành `INTERNAL_ERROR`).
- Hai thư viện có kiểm thử đọc thẳng bảng mục 3 và mục 4 của tệp này
  (`libs/go/apperr/grpcmap_test.go`, `libs/dotnet/tests/Gddd.Errors.Tests/GrpcErrorsTests.cs`):
  sửa bảng ở đây thì kiểm thử của cả hai bên đỏ cho đến khi thư viện theo kịp. Khi sửa bảng,
  giữ nguyên dạng dòng (cột đầu là HTTP hoặc mã gRPC, mã trong dấu `` ` ``).
- Câu hiển thị (`message`) của từng mã lấy theo cột "Câu hiển thị" của chương 04 mục 1.5
  (task T1.C4); lúc viết hai thư viện còn khác câu ở một số mã, xem báo cáo T1.C4.

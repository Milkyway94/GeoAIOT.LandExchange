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
| 410 | `FAILED_PRECONDITION` | — |
| 422 | `FAILED_PRECONDITION` | `AUTH_PASSWORD_POLICY_VIOLATION`, `SESSION_REVOKE_REASON_REQUIRED`, `CASE_REJECT_REASON_REQUIRED` → `INVALID_ARGUMENT` (lỗi ở chính đối số) |
| 429 | `RESOURCE_EXHAUSTED` | — |
| 500 | `INTERNAL` | — |
| 502 | `UNAVAILABLE` | — |
| 503 | `UNAVAILABLE` | `INTEGRATION_NOT_CONNECTED` → `FAILED_PRECONDITION` (đầu nối chưa kết nối, thử lại không giúp; chương 04: "không thử lại", xử lý thủ công) |

Mã mới thêm ở chương 04 mà gRPC trùng mặc định của dòng HTTP thì **không** thêm dòng hay ngoại lệ
(kiểm thử của hai thư viện đếm đúng chín ngoại lệ). Ví dụ `PRICE_REFERENCE_UNAVAILABLE` (task T1.C6,
HTTP 422) đi theo mặc định dòng 422 là `FAILED_PRECONDITION`: thiếu bảng giá đất cho thửa là trạng thái
hệ thống, gọi lại y nguyên vẫn lỗi.

Task T2.C3 thêm hai mã đi theo mặc định, không thêm ngoại lệ: `AUTH_SIGNATURE_INVALID` (HTTP 403,
chữ ký số sai hoặc chứng thư không hợp lệ) → `PERMISSION_DENIED`; `LEDGER_RECORD_NOT_APPLICABLE`
(HTTP 404, bản ghi nhật ký không thuộc diện ghi mốc) → `NOT_FOUND`. Ánh xạ `SQLSTATE` sang mã chương 04
(23505, 23503, 23514, 23502, 23000/P0001, 40001/40P01, 42501) ở chương 04 mục 1.5, đoạn "Ánh xạ lỗi
cơ sở dữ liệu dùng chung"; hai thư viện lỗi hiện thực một lần cho mọi service (đề xuất, báo cáo T2.6).

Task T4.C2 thêm dòng HTTP 410 (từ báo cáo T4.12, `DOCUMENT_DESTROYED`, chương 04 mục 1.5): tài liệu đã tiêu huỷ
theo thời hạn lưu trữ là trạng thái hệ thống, gọi lại y nguyên vẫn lỗi, nên `FAILED_PRECONDITION` (không
`NOT_FOUND`: bản ghi còn, chỉ nội dung đã huỷ). Đây là dòng mặc định, không thêm ngoại lệ. Hai thư viện
phải xoá `DOCUMENT_DESTROYED` khỏi danh sách chờ `PendingLoiRows` (`libs/dotnet/tests/Gddd.Errors.Tests/GrpcErrorsTests.cs`)
và `pendingLOIRows` (`libs/go/apperr/grpcmap_test.go`); kiểm thử hai bên đỏ nhắc việc này cho tới khi xoá.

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

## 6. Lỗi của `IlisService` theo nhóm lỗi đầu nối (task T1.C5)

**Đề xuất của tài liệu**, từ báo cáo T1.7. Áp mục 1–4 cho năm nhóm lỗi đầu nối ở
[chương 05](../../docs/05-tich-hop.md) mục 5.9, không thêm mã chương 04 mới và không đổi bảng mục 3,
mục 4. Nhóm `data_conflict` không phát sinh ở đây: `GetIlisParcelSnapshot` chỉ trả ảnh dữ liệu,
so khớp và đưa vào hàng đợi là việc của bên gọi (docs/05 mục 5.10).

| Tình huống ở `integration-gateway` | Mã gRPC | `ErrorInfo.reason` | Chi tiết kèm |
|---|---|---|---|
| Thiếu khoá thửa, khoá sai dạng | `INVALID_ARGUMENT` | `VALIDATION_FAILED` | `BadRequest` |
| iLIS trả không có thửa | `NOT_FOUND` | `NOT_FOUND` | — |
| `transport`: hết số lần thử lại, hoặc bộ ngắt mạch đang mở | `UNAVAILABLE` | `INTEGRATION_UNAVAILABLE` | `metadata["integration_error_class"] = "transport"` |
| `rate_limit`: iLIS trả 429 | `UNAVAILABLE` | `INTEGRATION_UNAVAILABLE` | `metadata["integration_error_class"] = "rate_limit"`; `google.rpc.RetryInfo` theo `Retry-After` nếu iLIS trả |
| `auth`: iLIS từ chối thông tin xác thực của sàn (401, 403, chứng thư hết hạn) | `UNAVAILABLE` | `INTEGRATION_UNAVAILABLE` | `metadata["integration_error_class"] = "auth"`; không có `RetryInfo` |
| `contract`: phản hồi sai lược đồ, đối tác đổi phiên bản API | `UNAVAILABLE` | `INTEGRATION_UNAVAILABLE` | `metadata["integration_error_class"] = "contract"`; không có `RetryInfo` |
| Hết thời hạn gọi iLIS (thời hạn của chính `integration-gateway`) | `UNAVAILABLE` | `INTEGRATION_UNAVAILABLE` | `metadata["integration_error_class"] = "transport"` |

Quy tắc kèm theo:

- **Không để `DEADLINE_EXCEEDED` lọt ra.** `integration-gateway` đặt thời hạn gọi iLIS bằng giá
  trị nhỏ hơn giữa cấu hình và thời hạn còn lại của lời gọi gRPC (trừ một khoảng dự phòng), rồi
  trả `INTEGRATION_UNAVAILABLE` như dòng cuối bảng. `DEADLINE_EXCEEDED` chỉ còn xảy ra khi chính
  thời hạn của bên gọi hết trên đường mạng nội bộ; khi đó bên gọi ánh xạ theo mục 4 thành
  `INTERNAL_ERROR`, đúng nghĩa lỗi nội bộ chứ không phải hệ thống ngoài không phản hồi.
- **Bên gọi đọc `integration_error_class` để quyết định thử lại**: thử lại được với `transport`,
  `rate_limit` (theo `RetryInfo` nếu có); **không** thử lại với `auth`, `contract` (docs/05 mục
  5.9: thử lại chỉ làm đối tác khoá tài khoản hoặc ghi dữ liệu sai hàng loạt). Thiếu khoá này thì
  coi như `transport`. Mã chương 04 trả cho người dùng vẫn là `INTEGRATION_UNAVAILABLE` (502) với
  cả bốn nhóm: người dùng không cần phân biệt, cảnh báo cho quản trị hệ thống đi đường riêng.
- `rate_limit` của iLIS **không** ánh xạ sang `RESOURCE_EXHAUSTED`: mục 4 sẽ biến nó thành
  `RATE_LIMITED` (429), nghĩa là chính người dùng gọi quá nhiều, sai bản chất.
- Nếu về sau cần phân biệt "đầu nối từ chối, không thử lại" ở tầng HTTP thì phải thêm mã ở
  chương 04 mục 1.5 trước (việc của task sửa chương 04), không đặt mã ở đây.

## 7. Lỗi của `PaymentGatewayService`, `TreasuryService`, `TaxService`, `NotaryService` (task T3.C1)

**Đề xuất của tài liệu**, theo bộ chuyển đổi đã hợp nhất ở T3.1 và cổng của `transaction-service` ở
T3.2. Áp nguyên mục 6 (năm nhóm lỗi đầu nối, không để `DEADLINE_EXCEEDED` lọt ra, bên gọi đọc
`integration_error_class`) cho bốn dịch vụ. Không thêm mã chương 04 mới. Thêm một giá trị
`integration_error_class = "business"` cho trường hợp đối tác **trả lời có chủ đích** rằng không làm
được (không phải lỗi kết nối, không phải sai lược đồ), để bên gọi không thử lại và không coi đầu nối
là hỏng.

| Tình huống ở `integration-gateway` | Mã gRPC | `ErrorInfo.reason` | Chi tiết kèm |
|---|---|---|---|
| Thiếu trường, sai dạng (số tiền không dương, thiếu `expires_at`, `restriction_recheck_result` khác `clear`, `ListStatementEntries` quá 31 ngày) | `INVALID_ARGUMENT` | `VALIDATION_FAILED` | `BadRequest` |
| Không có bản ghi ở đối tác (`Get*`) hoặc không có mục hàng đợi (`CloseTreasuryRefMismatch`) | `NOT_FOUND` | `NOT_FOUND` | — |
| Cùng khoá idempotent (`payment_transaction_id`, `request_ref`, `client_ref`, `declaration_ref`, `confirmation_ref`, `dossier_ref`, `treasury_reconciliation_id`) khác nội dung; hoặc đối tác trả 409 vì khoá đã dùng | `ALREADY_EXISTS` | `IDEMPOTENCY_KEY_REUSED` | — |
| Đầu nối chưa cấu hình (không có địa chỉ, khoá) hoặc `integration_endpoint.is_active = false` | `FAILED_PRECONDITION` | `INTEGRATION_NOT_CONNECTED` | — |
| Đối tác từ chối có chủ đích: Kho bạc báo số dư không đủ, tài khoản đã đóng; cơ quan thuế từ chối xác nhận nộp; tổ chức công chứng không tiếp nhận hồ sơ (422 phía đối tác) | `FAILED_PRECONDITION` | `INTEGRATION_UNAVAILABLE` | `metadata["integration_error_class"] = "business"`, `metadata["partner_reason"]` là mã lý do của đối tác (không chứa dữ liệu cá nhân); không có `RetryInfo` |
| Phản hồi lệch yêu cầu (sai `order_code`, sai số tiền, tổng thông báo thuế khác tổng các khoản) | `UNAVAILABLE` | `INTEGRATION_UNAVAILABLE` | `metadata["integration_error_class"] = "contract"` |
| `transport`, `rate_limit`, `auth`, hết thời hạn gọi đối tác | như mục 6 | như mục 6 | như mục 6 |

Quy tắc kèm theo:

- Kho bạc từ chối một **đề nghị chi** đã tiếp nhận (`Disbursement.status = rejected`) là dữ liệu trả về,
  không phải lỗi: `RequestDisbursement` vẫn trả `OK`.
- Tờ khai bị cơ quan thuế từ chối (`TaxDeclaration.status = rejected`) và hồ sơ công chứng bị từ chối
  (`NotaryDossier.status = refused`) cũng là dữ liệu, không phải lỗi.
- `business` không thử lại; mã chương 04 trả cho người dùng vẫn là `INTEGRATION_UNAVAILABLE` (502)
  kèm thông điệp do bên gọi soạn từ `partner_reason`. Danh mục `partner_reason` của từng đối tác:
  `CC-15` (Kho bạc), `CC-17` (thuế), `CC-18` (công chứng), `CC-16` (Cổng thanh toán).

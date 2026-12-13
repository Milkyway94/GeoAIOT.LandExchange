# Giả lập TSA theo RFC 3161

Máy chủ cấp dấu thời gian giả lập cho máy phát triển và kiểm thử tự động của `blockchain-service`
(task T2.3), dựng theo `docs/05` mục 5.17. **Khoá và chứng thư đều là GIẢ LẬP**, tổ chức ghi
"GIẢ LẬP - không dùng thật". Không gọi TSA thật. Nhà cung cấp TSA thật còn `[CẦN CHỐT]` ở
`docs/05` mục 5.17.

Viết bằng Go, dùng `github.com/digitorus/timestamp` (cùng thư viện phía `blockchain-service`) để
phân tích `TimeStampReq` và ký `TimeStampResp` (CMS SignedData, ECDSA P-256, SHA-256).

## Chứng thư ký

Chứng thư ký của TSA có đúng một EKU `timeStamping`, **đánh dấu critical** (RFC 3161 mục 2.3; T2.12).
`crypto/x509` của Go luôn ghi EKU non-critical nên phần mở rộng được dựng tay. Trước T2.12 EKU không critical
nên .NET `Rfc3161TimestampToken` từ chối token xin với `certReq = true` (báo cáo T2.5b). Đã thử bằng .NET 10:
cả `certReq = true` và `false` qua `ProcessResponse`, `TryDecode`, `VerifySignatureForHash`.

## Đường dẫn

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck |
| `POST /tsa` | RFC 3161 qua HTTP: thân `application/timestamp-query`, trả `application/timestamp-reply` |
| `GET /ca.pem` | chứng thư gốc giả lập để bên kiểm đưa vào tập tin cậy (chỉ môi trường phát triển) |
| `GET /tsa.pem` | chứng thư ký của TSA (T2.12): bên kiểm ghim khi xin token với `certReq = false` |
| `GET /chain.pem` | chứng thư ký của TSA rồi chứng thư gốc (T2.12) |
| `GET /mock/scenarios` | kịch bản hiện hành, danh sách kịch bản, số dấu đã cấp |
| `PUT /mock/scenario` | đặt kịch bản toàn cục: `{"scenario":"unavailable","flaky_fail_count":2}` |

Từ chối thuật toán băm yếu hơn SHA-256 (trả `PKIStatus rejection`, `badAlg`), đúng quy tắc
"Không dùng SHA-1" của mục 5.17.

## Kịch bản

Chọn bằng header `X-Mock-Scenario` (từng lời gọi), `TSA_MOCK_SCENARIO` (mặc định khi khởi động) hoặc
`PUT /mock/scenario`.

| Kịch bản | Kết quả | Bên kiểm phải |
|---|---|---|
| `normal` | cấp dấu đúng | nhận |
| `unavailable` | HTTP 503 | coi là lỗi `transport`, thử lại, không chặn nghiệp vụ |
| `rejection` | `PKIStatus rejection`, `systemFailure` | từ chối |
| `wrong_nonce` | token mang nonce khác yêu cầu | từ chối (kiểm nonce) |
| `wrong_imprint` | token mang mã băm khác yêu cầu | từ chối (kiểm mã băm) |
| `untrusted_signer` | ký bằng chứng thư tự ký không thuộc gốc | từ chối (kiểm chuỗi chứng thư) |
| `slow` | trễ `TSA_MOCK_SLOW_DELAY` rồi cấp đúng | áp thời hạn gọi |
| `flaky` | 503 cho `TSA_MOCK_FLAKY_FAIL_COUNT` lời gọi đầu rồi cấp đúng | thử lại |

## Biến môi trường

| Biến | Mặc định | Nghĩa |
|---|---|---|
| `TSA_MOCK_ADDR` | `:8080` | địa chỉ lắng nghe |
| `TSA_MOCK_SCENARIO` | `normal` | kịch bản mặc định |
| `TSA_MOCK_SLOW_DELAY` | `1500ms` | độ trễ kịch bản `slow` |
| `TSA_MOCK_FLAKY_FAIL_COUNT` | `2` | số lời gọi lỗi đầu của `flaky` |
| `TSA_MOCK_TSA_CERT_FILE`, `TSA_MOCK_TSA_KEY_FILE` | rỗng | như trên cho chứng thư ký của TSA (T2.12); tệp không do gốc hiện tại cấp hoặc EKU chưa critical thì cấp lại |
| `TSA_MOCK_CA_CERT_FILE`, `TSA_MOCK_CA_KEY_FILE` | rỗng | có giá trị thì đọc chứng thư gốc từ tệp, chưa có tệp thì sinh rồi ghi ra, để tập tin cậy của bên kiểm giữ nguyên qua các lần chạy; rỗng thì sinh mới mỗi lần |

Trong Compose (hồ sơ `v2`, T2.15) bốn biến tệp trỏ vào volume `tsa-mock-data` gắn ở `/data` (`root.pem`, `root.key`, `tsa.pem`, `tsa.key`): khởi động lại giả lập giữ nguyên gốc và chứng thư ký, `trust-init` không lệch. Xoá volume thì khoá sinh lại, chạy lại `trust-init`. Khoá trên volume là khoá GIẢ LẬP, không commit.

Chưa gắn vào `infra/compose/docker-compose.yml` (thư mục của `platform-infra`, ngoài phạm vi task T2.3).

## Lệnh

```
GOTOOLCHAIN=local go test -race ./...
docker build -t gddd/tsa-mock:dev infra/mocks/tsa
```

# Giả lập Cổng thanh toán Dịch vụ công quốc gia (đầu nối `payment_gateway`)

Dịch vụ HTTP nhỏ viết bằng Go (chỉ thư viện chuẩn) cho máy phát triển và kiểm thử tự động của đầu nối
`payment_gateway` của `integration-gateway` (task T3.1). Không gọi cổng thật, **không có dòng tiền thật**. Mọi mã
yêu cầu, mã giao dịch, số biên lai, số tiền là **DỮ LIỆU GIẢ LẬP**, chỉ nằm trong bộ nhớ.

**Đặc tả kết nối thật chưa có** (`CẦN CHỐT: CC-16`: thuật toán và khoá ký, định dạng chữ ký, chính sách idempotency
key, quy trình xoay khoá; `CẦN CHỐT: CC-12`: trục LGSP hay kênh riêng). Đường dẫn, trường dưới đây là **đề xuất phía
sàn** theo docs/05 mục 5.4 và `PaymentWebhookPayload` của `contracts/openapi/integration-gateway.openapi.yaml`.
Webhook kết quả **không phải căn cứ cuối cùng**: nguồn sự thật là đối soát Kho bạc.

## Đường dẫn (đề xuất)

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck |
| `POST /pg/v1/payment-requests` | tạo yêu cầu thanh toán `{order_code, amount_vnd, transfer_memo, expires_at, return_url?}` → `201 {data}`; cùng `order_code` cùng nội dung trả `200` yêu cầu cũ (idempotent), khác nội dung `409 conflicting_request` |
| `GET /pg/v1/payment-requests/{id}` | tra trạng thái `pending`, `succeeded`, `failed`, `expired` |
| `POST /mock/payment-requests/{id}/complete` | chỉ cho kiểm thử: `{status: succeeded\|failed\|expired, channel?}` kết thúc yêu cầu và gửi webhook có chữ ký tới `PAYMENT_MOCK_WEBHOOK_URL` |
| `GET /mock/scenarios`, `PUT /mock/scenario`, `DELETE /mock/state` | chỉ cho kiểm thử |

Tiền là số nguyên đồng (số thực bị từ chối `400`). Mốc thời gian RFC 3339 kèm múi giờ. Yêu cầu từ sàn cần
`Authorization: Bearer $PAYMENT_MOCK_TOKEN` (khi có) và, khi `PAYMENT_MOCK_REQUEST_SECRET` có giá trị, chữ ký thân
`X-Signature: sha256=<hex HMAC-SHA256(khoá, "<unix giây>.<thân thô>")>` cùng `X-Signature-Timestamp` (lệch tối đa
5 phút). Webhook gửi sàn ký cùng cách bằng `PAYMENT_MOCK_WEBHOOK_SECRET`. Nhật ký không ghi thân thông điệp.

## Kịch bản

Chọn bằng header `X-Mock-Scenario`, `PUT /mock/scenario` hoặc biến `PAYMENT_MOCK_SCENARIO`.

| Kịch bản | Kết quả | Nhóm docs/05 mục 5.9 |
|---|---|---|
| `normal` | chạy đúng | — |
| `slow`, `timeout` | trễ `PAYMENT_MOCK_SLOW_DELAY`; giữ kết nối `PAYMENT_MOCK_TIMEOUT_DELAY` rồi 504 | — / `transport` |
| `http_500`, `http_502`, `http_503`, `http_504`, `flaky` | lỗi máy chủ; `flaky` lỗi `X-Mock-Fail-Count` lần đầu cùng `X-Request-Id` | `transport` |
| `http_429` | 429, `Retry-After: 300` | `rate_limit` |
| `http_401`, `http_403` | 401, 403 | `auth` |
| `contract` | 200 sai lược đồ, `X-Pg-Schema-Version: 999` | `contract` |
| `amount_mismatch` | phản hồi ghi số tiền lệch 50.000 đồng so với yêu cầu | `data_conflict` |
| `webhook_bad_signature` | webhook ký bằng khoá sai | `auth` phía sàn (401, kiểm toán `webhook.signature_invalid`) |
| `webhook_duplicate` | gửi cùng webhook hai lần | idempotent phía sàn theo `provider_txn_ref` |

## Biến môi trường

`PAYMENT_MOCK_ADDR` (`:8080`), `PAYMENT_MOCK_TOKEN`, `PAYMENT_MOCK_REQUEST_SECRET`, `PAYMENT_MOCK_WEBHOOK_SECRET`,
`PAYMENT_MOCK_WEBHOOK_URL`, `PAYMENT_MOCK_SCENARIO` (`normal`), `PAYMENT_MOCK_SLOW_DELAY` (1500ms),
`PAYMENT_MOCK_TIMEOUT_DELAY` (35s), `PAYMENT_MOCK_FLAKY_FAIL_COUNT` (2).

## Chạy

```bash
make mocks-test
docker build -t registry.fourier.group/geo/payment-gateway-mock:dev1 infra/mocks/payment-gateway
```

Trong Compose: dịch vụ `payment-gateway-mock` của hồ sơ `v2`, địa chỉ `http://payment-gateway-mock:8080`.

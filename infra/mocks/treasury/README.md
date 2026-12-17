# Giả lập Kho bạc Nhà nước (đầu nối `treasury`)

Dịch vụ HTTP nhỏ viết bằng Go (chỉ thư viện chuẩn) cho máy phát triển và kiểm thử tự động của đầu nối
`treasury` (`integration-gateway`) và phần tiền đặt cọc của `transaction-service` (task T2.15). Không gọi Kho
bạc thật, không có dòng tiền thật (docs/13 mục 13.4 luật 6). **Mọi số tài khoản, mã giao dịch, số tiền là DỮ
LIỆU GIẢ LẬP**, chỉ nằm trong bộ nhớ, mất khi khởi động lại.

**API Kho bạc thật chưa có tài liệu** (`CẦN CHỐT: CC-15`: đối soát qua API hay tệp sao kê, có thông báo biến
động không, đề nghị chi có kèm văn bản ký số không; `CẦN CHỐT: CC-12`: qua trục LGSP hay kênh riêng). Mọi
đường dẫn, trường dưới đây là **đề xuất phía sàn** dựng theo docs/05 mục 5.5 và các bảng `escrow_deposit`,
`escrow_movement`, `treasury_reconciliation` ở `db/transaction`. Nếu Kho bạc chỉ có tệp sao kê thì đầu nối và
giả lập này phải dựng lại theo tệp. Adapter phải đặt sau một interface nội bộ.

Nguyên tắc giữ đúng docs/05 mục 5.5: sàn **không có quyền rút tiền**. Sàn chỉ gửi **đề nghị** giải ngân, hoàn
trả; Kho bạc quyết định (giả lập: thực hiện ngay, hoặc từ chối ở kịch bản `disbursement_rejected`). Giả lập
không có khái niệm tranh chấp: tiền tranh chấp giữ nguyên là việc của sàn không gửi đề nghị.

## Đường dẫn (đề xuất)

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck, không chịu kịch bản |
| `POST /treasury/v1/holding-accounts` | mở tài khoản tạm giữ cọc cho một hồ sơ: `{case_code, expected_amount_vnd, client_ref}` → `201 {data: {account_no, account_masked, case_code, expected_amount_vnd, balance_vnd, status, client_ref, created_at, closed_at}}`. Cùng `client_ref` cùng nội dung trả `200` tài khoản cũ; khác nội dung `409 conflicting_request` |
| `GET /treasury/v1/holding-accounts/{account_no}` | kiểm tài khoản: số dư, `status` (`open`, `closed`: đóng khi số dư về 0 sau giải ngân hoặc hoàn trả), kèm `entries` |
| `POST /treasury/v1/disbursement-requests` | đề nghị chi: `{request_ref, account_no, kind: release\|refund, amount_vnd, beneficiary_ref, legal_basis}` → `201 {data: {request_id, status: executed, treasury_ref, ...}}`; cùng `request_ref` trả `200` đề nghị cũ. `409 insufficient_balance`, `409 account_closed`, `404 not_found`; kịch bản `disbursement_rejected` trả `422` với `status: rejected`, `reject_reason`, số dư giữ nguyên |
| `GET /treasury/v1/disbursement-requests/{request_id}` | truy vấn trạng thái đề nghị |
| `GET /treasury/v1/statements?from=YYYY-MM-DD&to=YYYY-MM-DD` | sao kê cho `treasury_reconcile` (06:00 và 18:00): `items[] {treasury_ref, account_no, direction: credit\|debit, amount_vnd, memo, value_date, occurred_at}`; `value_date` theo giờ Việt Nam |
| `GET /mock/scenarios` | chỉ cho kiểm thử: kịch bản đang đặt và danh sách |
| `PUT /mock/scenario` | chỉ cho kiểm thử: `{"scenario": "..."}` đổi kịch bản mặc định lúc chạy |
| `POST /mock/deposits` | chỉ cho kiểm thử: giả lập tiền về tài khoản tạm giữ `{account_no, amount_vnd, memo?}`; `memo` rỗng thì dùng nội dung chuẩn `GDDD <case_code> NOP TIEN DAT COC` (`CẦN CHỐT: CC-15` định dạng thật) |
| `DELETE /mock/state` | chỉ cho kiểm thử: xoá toàn bộ trạng thái |

Tiền là số nguyên đồng (số thực bị từ chối `400`). Mốc thời gian RFC 3339 kèm múi giờ. Xác thực
`Authorization: Bearer $TREASURY_MOCK_TOKEN` khi biến có giá trị (đường `/mock/*` không cần). Lỗi trả
`{"error":{"code","message","simulated":true}}`. Mọi phản hồi dưới `/treasury/v1` có `X-Mock-Simulated: true`.
Nhật ký không ghi thân thông điệp.

## Kịch bản

Chọn bằng header `X-Mock-Scenario` (từng lời gọi, ưu tiên), `PUT /mock/scenario` hoặc biến
`TREASURY_MOCK_SCENARIO`. Header `X-Mock-Error-Class` cho biết nhóm lỗi ở docs/05 mục 5.9.

| Kịch bản | Kết quả | Nhóm 5.9 / kết quả đối soát |
|---|---|---|
| `normal` | chạy đúng | — |
| `slow` | trễ `TREASURY_MOCK_SLOW_DELAY` (1500ms) rồi trả đúng | — |
| `timeout` | giữ kết nối `TREASURY_MOCK_TIMEOUT_DELAY` (35s) rồi 504 | `transport` |
| `http_500`, `http_502`, `http_503`, `http_504` | mã tương ứng | `transport` |
| `flaky` | 503 cho `X-Mock-Fail-Count` (mặc định 2) lần đầu cùng `X-Request-Id`, sau đó đúng | `transport` |
| `http_429` | 429, `Retry-After: 300` | `rate_limit` |
| `http_401`, `http_403` | 401, 403 | `auth` |
| `contract` | 200 sai lược đồ, `X-Treasury-Schema-Version: 999` | `contract` |
| `memo_mismatch` | sao kê: nội dung chuyển khoản của bút toán ghi có không chứa mã hồ sơ | `data_conflict` / `e_treasury_ref` |
| `amount_mismatch` | sao kê: số tiền ghi có thấp hơn 50.000 đồng (giá trị giả lập) | `data_conflict` / `amount_mismatch` |
| `missing_entry` | sao kê thiếu bút toán ghi có (bút toán đầu tiên, hoặc bút toán `X-Mock-Target`) | `data_conflict` / `missing_in_treasury` |
| `disbursement_rejected` | đề nghị chi bị Kho bạc từ chối (422) | nghiệp vụ |
| `webhook_bad_signature` | chỉ cho `/mock/deposits`: thông báo biến động ký bằng khoá sai | `auth` phía sàn |
| `webhook_duplicate` | chỉ cho `/mock/deposits`: gửi cùng thông báo hai lần | idempotent phía sàn |

`X-Mock-Target: <treasury_ref>` giới hạn ba kịch bản lệch dữ liệu cho một bút toán. Kịch bản không sửa dữ liệu
gốc.

## Thông báo biến động (task T3.1)

`POST /mock/deposits` dựng thêm thông báo ghi có có chữ ký và gửi tới `TREASURY_MOCK_WEBHOOK_URL` (rỗng thì
không gửi, chỉ trả nội dung đã ký trong trường `webhook` của phản hồi): thân `{notification_ref, account_no,
treasury_ref, direction, amount_vnd, memo, value_date, occurred_at}`, header `X-Signature: sha256=<hex
HMAC-SHA256(TREASURY_MOCK_WEBHOOK_SECRET, "<unix giây>.<thân thô>")>` và `X-Signature-Timestamp`. Cách ký là đề
xuất phía sàn (`CẦN CHỐT: CC-15`, `CC-12`); thông báo chỉ là tín hiệu, sàn vẫn đối soát theo sao kê.

## Biến môi trường

`TREASURY_MOCK_ADDR` (`:8080`), `TREASURY_MOCK_TOKEN` (rỗng thì không kiểm), `TREASURY_MOCK_SCENARIO`
(`normal`), `TREASURY_MOCK_SLOW_DELAY`, `TREASURY_MOCK_TIMEOUT_DELAY`, `TREASURY_MOCK_FLAKY_FAIL_COUNT` (`2`),
`TREASURY_MOCK_WEBHOOK_URL`, `TREASURY_MOCK_WEBHOOK_SECRET` (task T3.1), `TREASURY_MOCK_PRESET_ACCOUNTS` (task T3.13).

`TREASURY_MOCK_PRESET_ACCOUNTS` dạng `so_tai_khoan=nhan,so_tai_khoan=nhan` (8 đến 20 chữ số, không trùng): tài khoản
dùng chung mở sẵn lúc khởi động và mở lại sau `DELETE /mock/state`, `shared: true`, không gắn hồ sơ, không tự đóng khi
số dư về 0. Compose mở `999800000001=holding` (tạm giữ cọc) và `999800000002=revenue` (thu ngân sách), khớp
`Finance__HoldingAccount`, `Finance__RevenueAccount` của `transaction-service` (V3 L1). Số sinh cho từng hồ sơ
(`9999xxxxxxxx`) bỏ qua số đã mở sẵn. `CẦN CHỐT: CC-15` — số tài khoản thật, một tài khoản chung hay mỗi hồ sơ một
tài khoản.

## Chạy

```bash
make mocks-test     # go vet + go test -race -cover
docker build -t registry.fourier.group/geo/treasury-mock:dev1 infra/mocks/treasury
```

Trong Compose: dịch vụ `treasury-mock` của hồ sơ `v2`, địa chỉ `http://treasury-mock:8080`. Đầu nối `treasury`
của `integration-gateway` (task T3.1) gọi tới đây; thông báo biến động gửi `POST
http://integration-gateway:8080/api/v1/webhooks/treasury`.

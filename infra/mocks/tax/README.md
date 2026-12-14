# Giả lập cơ quan thuế (đầu nối `tax`)

Dịch vụ HTTP nhỏ viết bằng Go (chỉ thư viện chuẩn) cho đầu nối `tax` của `integration-gateway` (task T3.1). Không
gọi cơ quan thuế thật. Mọi mã tờ khai, số thông báo, số tiền là **DỮ LIỆU GIẢ LẬP**, chỉ nằm trong bộ nhớ. Số tiền
trên thông báo do giả lập sinh (2% thuế thu nhập cá nhân bên chuyển nhượng, 0,5% lệ phí trước bạ bên nhận, trên giá
lớn hơn giữa giá khai và giá tham chiếu, theo docs/05 mục 5.6) chỉ để có dữ liệu kiểm thử; **sàn không tự tính
thuế** (QT-15).

**API thật chưa có** (`CẦN CHỐT: CC-17`: gửi tờ khai điện tử hay chỉ gửi dữ liệu, định danh các bên, thời gian trả
lời cam kết, kênh bất đồng bộ; `CẦN CHỐT: CC-12`). Đường dẫn dưới đây là **đề xuất phía sàn**, theo kênh bất đồng bộ.

## Đường dẫn (đề xuất)

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `POST /tax/v1/declarations` | gửi tờ khai `{declaration_ref, case_code, case_type, parcel_ref, declared_price_vnd, reference_price_vnd, parties[{role, ref}]}` (`declared_price_vnd` > 0, riêng `gift`, `inheritance` được 0 — CC-211) → `202` `processing`; cùng `declaration_ref` cùng nội dung `200`, khác nội dung `409` |
| `GET /tax/v1/declarations/{id}` | sau `TAX_MOCK_PROCESSING_DELAY` trả `determined` kèm `notice {tax_notice_no, determined_at, due_at, items[{fee_type, payer_role, amount_vnd, budget_sub_item}], total_vnd, exemption}`; `fee_type`, `payer_role` theo enum `db/transaction`; `payer_role` theo `case_type` (docs/05 mục 5.7a): `transfer` thuế TNCN `transferor`, trước bạ `transferee`; `gift` cả hai `donee`; `inheritance` cả hai `heir` |
| `POST /tax/v1/notices/{tax_notice_no}/payment-confirmations` | xác nhận đã nộp `{confirmation_ref, amount_vnd, treasury_ref, paid_at}` → `201`; trùng mã `200`; số tiền khác `total_vnd` → `422 amount_mismatch` |
| `GET /mock/scenarios`, `PUT /mock/scenario`, `DELETE /mock/state` | chỉ cho kiểm thử |

Xác thực và chữ ký thân yêu cầu như giả lập Cổng thanh toán (`TAX_MOCK_TOKEN`, `TAX_MOCK_REQUEST_SECRET`).

## Kịch bản

Các kịch bản vận chuyển chung (`slow`, `timeout`, `http_5xx`, `flaky`, `http_429`, `http_401`, `http_403`,
`contract` với `X-Tax-Schema-Version: 999`) cộng:

| Kịch bản | Kết quả |
|---|---|
| `declaration_rejected` | tờ khai bị cơ quan thuế không nhận (`rejected`, `reject_reason`) |
| `amount_mismatch` | xác nhận đã nộp luôn trả `422 amount_mismatch` |

## Biến môi trường

`TAX_MOCK_ADDR`, `TAX_MOCK_TOKEN`, `TAX_MOCK_REQUEST_SECRET`, `TAX_MOCK_SCENARIO`, `TAX_MOCK_PROCESSING_DELAY` (2s),
`TAX_MOCK_SLOW_DELAY`, `TAX_MOCK_TIMEOUT_DELAY`, `TAX_MOCK_FLAKY_FAIL_COUNT`.

Trong Compose: dịch vụ `tax-mock` của hồ sơ `v2`, địa chỉ `http://tax-mock:8080`.

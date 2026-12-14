# Giả lập tổ chức công chứng (đầu nối `notary`)

Dịch vụ HTTP nhỏ viết bằng Go (chỉ thư viện chuẩn) cho đầu nối `notary` của `integration-gateway` (task T3.1).
Không gọi tổ chức công chứng thật. Số hợp đồng, mã kết quả, mã băm tệp là **DỮ LIỆU GIẢ LẬP**, chỉ nằm trong bộ nhớ.

**API thật chưa có** (`CẦN CHỐT: CC-18`: liên thông qua hệ thống công chứng tập trung của Sở Tư pháp hay từng tổ
chức; định dạng chữ ký số trên hợp đồng; `CẦN CHỐT: CC-12`). Đường dẫn dưới đây là **đề xuất phía sàn** theo docs/05
mục 5.7 và 5.12. Sàn không thay công chứng viên kết luận; tệp hợp đồng không đi qua webhook, chỉ mã băm SHA-256.

## Đường dẫn (đề xuất)

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `POST /notary/v1/dossiers` | nhận hồ sơ `{dossier_ref, case_code, case_type, parcel_ref, price_vnd, article55{clause_1..clause_4, not_restricted, court_data_as_of, court_data_note}, restriction_recheck_result, restriction_recheck_at, party_refs[], authorization_document_ref}` → `201 received`; bốn khoản Điều 55 cộng kiểm bổ sung thứ năm `not_restricted`, mỗi giá trị `pass`, `fail` hoặc `manual_check` (enum `verification_result` của sàn; T3.8 đổi từ `manual_review`, docs/05 mục 5.7a); `restriction_recheck_result` khác `clear` → `422 restriction_active` |
| `GET /notary/v1/dossiers/{id}` | tra hồ sơ |
| `POST /mock/dossiers/{id}/decide` | chỉ cho kiểm thử: `{outcome: notarized\|refused, refusal_reason?}` rồi gửi webhook có chữ ký `{notary_ref, dossier_ref, case_code, outcome, notary_office, contract_no, notarized_at, document{sha256, signature_format}, refusal_reason}` tới `NOTARY_MOCK_WEBHOOK_URL` |
| `GET /mock/scenarios`, `PUT /mock/scenario`, `DELETE /mock/state` | chỉ cho kiểm thử |

Xác thực, chữ ký thân yêu cầu và chữ ký webhook như giả lập Cổng thanh toán (`NOTARY_MOCK_TOKEN`,
`NOTARY_MOCK_REQUEST_SECRET`, `NOTARY_MOCK_WEBHOOK_SECRET`, `NOTARY_MOCK_WEBHOOK_URL`).

## Kịch bản

Các kịch bản vận chuyển chung (`slow`, `timeout`, `http_5xx`, `flaky`, `http_429`, `http_401`, `http_403`,
`contract` với `X-Notary-Schema-Version: 999`) cộng `webhook_bad_signature` (webhook ký khoá sai) và
`webhook_duplicate` (gửi hai lần).

Trong Compose: dịch vụ `notary-mock` của hồ sơ `v2`, địa chỉ `http://notary-mock:8080`.

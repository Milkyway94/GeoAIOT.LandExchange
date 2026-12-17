# Giả lập tổ chức chứng thực chữ ký số (CA)

Dịch vụ HTTP nhỏ viết bằng Go cho máy phát triển và kiểm thử tự động của `document-service` (T2.5):
ký số từ xa, kiểm thu hồi qua OCSP (RFC 6960) và CRL. Theo docs/13 mục 13.4 luật 6: không gọi
VNPT-CA, Viettel-CA, BKAV-CA thật.

**Toàn bộ khoá và chứng thư là DỮ LIỆU GIẢ LẬP.** Không đặt `CA_MOCK_STATE_FILE` thì sinh mới mỗi lần
khởi động, chỉ nằm trong bộ nhớ; có biến thì sinh lần đầu, ghi ra tệp đó (quyền 0600) và dùng lại ở các lần
sau (task T2.15). Tệp bị bỏ và sinh lại khi hỏng, khi `CA_MOCK_PUBLIC_URL` khác giá trị lúc sinh (AIA, CDP
ghi trong chứng thư) hoặc khi gốc, CA cấp 2, `officer-valid`, `registry-office-org` đã hết hạn; nhật ký ghi
"sinh cây chứng thư mới" kèm lý do, khi đó chạy lại `trust-init`.
Tên người ký, tổ chức là tên giả lập.

**API thật của nhà cung cấp chưa có** (docs/05 mục 5.16). Đường dẫn, thân yêu cầu dưới đây là
**đề xuất phía sàn**. Hình thức ký (USB token tại máy cán bộ hay ký từ xa) còn `[CẦN CHỐT]` ở
docs/05 mục 5.16; giả lập dựng theo hướng ký từ xa: bên gọi chỉ gửi giá trị băm, khoá không rời CA.

## Cây chứng thư

| Thành phần | Ghi chú |
|---|---|
| `CA GIẢ LẬP - GỐC` | tự ký; là trust anchor của service (`/ca/v1/certs/root.pem`) |
| `CA GIẢ LẬP - CẤP 2` | do gốc ký; AIA OCSP và CDP trỏ về giả lập |
| `CA LẠ GIẢ LẬP - KHÔNG TIN CẬY` | gốc khác, service không tin cậy |

Hồ sơ khoá (`key_id`):

| `key_id` | Kết quả mong đợi khi service kiểm |
|---|---|
| `officer-valid` | hợp lệ |
| `officer-revoked` | bị thu hồi (keyCompromise, 10 ngày trước) → `invalid` |
| `officer-expired` | hết hạn hôm qua → `expired` |
| `officer-no-signing-usage` | không có `digitalSignature`/`nonRepudiation` → `invalid` |
| `notary-valid` | tổ chức công chứng giả lập, hợp lệ |
| `registry-office-org` | chứng thư tổ chức Văn phòng Đăng ký đất đai giả lập, hợp lệ; ký phiếu quyết định (T2.12). `CẦN CHỐT: CC-150` — chứng thư cá nhân của cán bộ hay chứng thư tổ chức |
| `untrusted` | chuỗi không tới gốc tin cậy → `invalid` |
| `officer-gl-01`, `officer-gl-02`, `officer-gl-03` | tài khoản ký từ xa của ba cán bộ dev seed (T2.20), mỗi cán bộ một khoá, một chứng thư; số sê-ri `7a0001`..`7a0003`, hiệu lực cố định 2026-01-01 đến 2031-01-01 (giả lập) để dòng `document.signer_certificate_binding` của `infra/compose/gia-lap/du-lieu-gia-lap.sql` khớp dù cây chứng thư sinh lại. Đổi ở `OfficerAccounts` (`ca.go`) thì đổi cùng tệp dev seed |

Tài khoản ký của **công dân** (T2.20): `signer_ref` là số định danh 12 chữ số; giả lập sinh khoá và chứng thư ở yêu cầu
ký đầu tiên, chủ thể mang thuộc tính UID (`0.9.2342.19200300.100.1.1`) = `CCCD:<12 chữ số>` lấy từ yêu cầu
(`QT-SIG6`; dạng thật theo tổ chức cấp: `CẦN CHỐT: CC-192`), do CA cấp 2 cấp nên OCSP, CRL trả lời như mọi chứng thư.
Có `CA_MOCK_STATE_FILE` thì lưu cùng tệp trạng thái.
Kịch bản `citizen_no_national_id` (T2.22) sinh thêm cho cùng công dân một tài khoản ký có chứng thư **không** mang
số định danh (xem bảng kịch bản), lưu cùng tệp trạng thái.

## Đường dẫn (đề xuất)

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck |
| `GET /ca/v1/certs/{root,intermediate,rogue}.{cer,pem}` | chứng thư CA (AIA caIssuers) |
| `GET /ca/v1/keys`, `GET /ca/v1/keys/{key_id}` | chứng thư và chuỗi của từng hồ sơ khoá |
| `POST /ca/v1/signatures` | ký từ xa: `{"key_id","hash_algorithm":"SHA-256","hash":"<base64>"}` → `{"signature_id","signature","signature_algorithm":"RSASSA-PKCS1-v1_5","certificate_pem","chain_pem","serial_number"}`. Cần `Authorization: Bearer $CA_MOCK_TOKEN` khi biến có giá trị |
| `POST /ca/v1/sign-requests` | yêu cầu ký có xác nhận của người ký (docs/05 mục 5.16, T2.C11): `{"signer_ref","hash_algorithm":"SHA-256","hash":"<base64 32 byte>","display_text","expires_in_seconds"}` → `201 {"request_id","status":"pending","signature_id":null,"reason":null,"expires_at"}`; `signer_ref` không có tài khoản → 404. `expires_in_seconds` 1–3600, mặc định 300. Bearer như trên |
| `GET /ca/v1/sign-requests/{request_id}` | `{"request_id","status","signature_id","reason","expires_at"}`, `status` thuộc `pending`, `signed`, `rejected`, `expired`. Giả lập tự xác nhận sau `CA_MOCK_SIGN_CONFIRM_DELAY`: ký thật mã băm bằng khoá của người ký, `signature_id` tra được ở `GET /ca/v1/signatures/{id}`. Trạng thái cuối không đổi |
| `POST /ca/v1/sign-requests/{request_id}/cancel` | huỷ lời mời còn chờ: `expired`, `reason = cancelled_by_relying_party`; đã kết thúc thì giữ nguyên |
| `GET /ca/v1/signers/{signer_ref}` | chứng thư và chuỗi của một tài khoản ký (QT-SB3), cùng dạng `GET /ca/v1/keys/{key_id}` cộng `issuer` (RFC 4514); công dân chưa có tài khoản → 404. Đường dẫn dựng ở T2.20, docs/05 mục 5.16 ghi từ T2.C12 (đối chiếu lại ở T2.C13) |
| `GET /ca/v1/signatures/{signature_id}` | tra lại một lần ký (T2.12, đề xuất): `{"signature_id","key_id","hash_algorithm","hash","signature","certificate_pem","chain_pem","signed_at"}`; 404 khi không có. Cùng yêu cầu Bearer. Giữ trong bộ nhớ, tối đa 10 000 lần ký gần nhất |
| `POST /ca/v1/ocsp` | OCSP (`application/ocsp-request`), ký bằng khoá CA phát hành, trả lại `nonce` của yêu cầu (đặt ở `singleExtensions` vì `x/crypto/ocsp` không ghi `responseExtensions`; RFC 8954 đặt ở `responseExtensions`) |
| `GET /ca/v1/crl/{root,intermediate,rogue}.crl` | CRL DER |
| `GET`, `PUT /ca/v1/scenario` | đổi kịch bản lỗi lúc chạy (chỉ có ở giả lập) |

Mọi phản hồi dưới `/ca/` có `X-Mock-Simulated: true`.

## Kịch bản

| Kịch bản | Kết quả |
|---|---|
| `normal` | mọi thứ chạy |
| `ocsp_down` | OCSP trả 503, CRL vẫn chạy (kiểm đường dự phòng CRL, docs/05 mục 5.16) |
| `revocation_down` | OCSP và CRL đều 503 |
| `signing_down` | ký từ xa, yêu cầu ký, tra tài khoản ký trả 503 |
| `sign_declined` | người ký từ chối trên thiết bị: `rejected`, `declined_by_signer` |
| `sign_provider_rejected` | nhà cung cấp từ chối: `rejected`, `provider_rejected` |
| `sign_expired` | người ký không xác nhận: còn `pending`, quá `expires_at` thì `expired`, `expired_unconfirmed` |
| `sign_mismatch` | dữ liệu lệch: giả lập ký một mã băm khác mã băm được gửi; bản ghi chữ ký mang mã băm thật đã ký (bên gọi phải phát hiện, `provider_mismatch`) |
| `sign_no_account` | không có tài khoản ký cho `signer_ref`: 404 |
| `sign_timeout` | yêu cầu ký, tra tài khoản ký không phản hồi trong `CA_MOCK_TIMEOUT_DELAY` rồi 504 |
| `citizen_no_national_id` | (T2.22) `signer_ref` là số định danh công dân: giả lập ký bằng **tài khoản thứ hai** của công dân đó, chứng thư do CA cấp 2 cấp, hợp lệ về chuỗi, hiệu lực, thu hồi, nhưng chủ thể chỉ có `CN`, `C`, **không** có UID hay `serialNumber` mang số định danh. Dùng để kiểm `QT-SIG6` bước (c), `failure_reason = signer_identity_unverifiable`. `GET /ca/v1/signers/{số định danh}` kèm kịch bản trả chứng thư của tài khoản này (404 khi chưa sinh). Không áp cho tài khoản cán bộ, tổ chức; tài khoản thường của công dân không đổi |

Kịch bản của yêu cầu ký chọn được cho từng lời gọi bằng header `X-Mock-Scenario` ở `POST /ca/v1/sign-requests`
(kịch bản gắn với yêu cầu đó), hoặc toàn cục bằng `CA_MOCK_SCENARIO`, `PUT /ca/v1/scenario`.

## Biến môi trường

| Biến | Mặc định | Ý nghĩa |
|---|---|---|
| `CA_MOCK_ADDR` | `:8080` | địa chỉ nghe |
| `CA_MOCK_PUBLIC_URL` | `http://ca-mock:8080` | địa chỉ ghi vào AIA, CDP của chứng thư; service phải gọi tới được |
| `CA_MOCK_TOKEN` | rỗng | mã Bearer cho ký từ xa; rỗng thì không kiểm |
| `CA_MOCK_SCENARIO` | `normal` | kịch bản lúc khởi động |
| `CA_MOCK_SIGN_CONFIRM_DELAY` | `1s` | khoảng tự xác nhận yêu cầu ký (thời lượng Go) |
| `CA_MOCK_TIMEOUT_DELAY` | `20s` | độ trễ của kịch bản `sign_timeout` (dài hơn `Signatures:HttpTimeout` 10 giây của document-service) |
| `CA_MOCK_STATE_FILE` | rỗng | tệp lưu cây chứng thư và khoá giả lập; Compose đặt `/data/ca-state.json` trên volume `ca-mock-data` |

## Kiểm thử

`make mocks-test` (gồm thư mục này từ T2.20) hoặc `go vet ./... && go test -race ./...` tại đây.

## Chạy

```bash
docker build -t registry.fourier.group/geo/ca-mock:dev1 infra/mocks/ca
docker run --rm -p 127.0.0.1:15491:8080 -e CA_MOCK_PUBLIC_URL=http://127.0.0.1:15491 registry.fourier.group/geo/ca-mock:dev1
```

Trong Compose: dịch vụ `ca-mock` của hồ sơ `v2` (T2.12), volume `ca-mock-data` (T2.15).

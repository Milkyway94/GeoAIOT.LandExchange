# Giả lập tổ chức chứng thực chữ ký số (CA)

Dịch vụ HTTP nhỏ viết bằng Go cho máy phát triển và kiểm thử tự động của `document-service` (T2.5):
ký số từ xa, kiểm thu hồi qua OCSP (RFC 6960) và CRL. Theo docs/13 mục 13.4 luật 6: không gọi
VNPT-CA, Viettel-CA, BKAV-CA thật.

**Toàn bộ khoá và chứng thư là DỮ LIỆU GIẢ LẬP**, sinh mới mỗi lần khởi động, chỉ nằm trong bộ nhớ.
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

## Đường dẫn (đề xuất)

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck |
| `GET /ca/v1/certs/{root,intermediate,rogue}.{cer,pem}` | chứng thư CA (AIA caIssuers) |
| `GET /ca/v1/keys`, `GET /ca/v1/keys/{key_id}` | chứng thư và chuỗi của từng hồ sơ khoá |
| `POST /ca/v1/signatures` | ký từ xa: `{"key_id","hash_algorithm":"SHA-256","hash":"<base64>"}` → `{"signature_id","signature","signature_algorithm":"RSASSA-PKCS1-v1_5","certificate_pem","chain_pem","serial_number"}`. Cần `Authorization: Bearer $CA_MOCK_TOKEN` khi biến có giá trị |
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
| `signing_down` | ký từ xa trả 503 |

## Biến môi trường

| Biến | Mặc định | Ý nghĩa |
|---|---|---|
| `CA_MOCK_ADDR` | `:8080` | địa chỉ nghe |
| `CA_MOCK_PUBLIC_URL` | `http://ca-mock:8080` | địa chỉ ghi vào AIA, CDP của chứng thư; service phải gọi tới được |
| `CA_MOCK_TOKEN` | rỗng | mã Bearer cho ký từ xa; rỗng thì không kiểm |
| `CA_MOCK_SCENARIO` | `normal` | kịch bản lúc khởi động |

## Chạy

```bash
docker build -t landexchange-dev/ca-mock:local infra/mocks/ca
docker run --rm -p 127.0.0.1:15491:8080 -e CA_MOCK_PUBLIC_URL=http://127.0.0.1:15491 landexchange-dev/ca-mock:local
```

Chưa có trong `infra/compose/docker-compose.yml` (thư mục thuộc task khác); xem báo cáo T2.5.

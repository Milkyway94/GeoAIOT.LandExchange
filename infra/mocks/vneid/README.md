# Giả lập VNeID

Nhà cung cấp OpenID Connect tối thiểu viết bằng Go (chỉ thư viện chuẩn, cùng cách với
`infra/mocks/ilis`), làm IdP môi giới của realm Keycloak `citizens` trên máy phát triển. **Không gọi
VNeID thật.**

**Giao thức VNeID thật chưa có tài liệu** (`docs/04` mục 2.1, `docs/05` mục 5.3:
`CẦN CHỐT: T2.1-VNEID-PROTOCOL`, `T2.1-VNEID-CLAIMS`, `T2.1-VNEID-CLIENT`). Đường dẫn, tên claim dưới
đây là **đề xuất phía sàn** theo OIDC chuẩn; đổi khi có tài liệu của Bộ Công an.

## Dữ liệu

`data/citizens.json`: **DỮ LIỆU GIẢ LẬP**, tám công dân, số định danh `999xxxxxxxxx` trùng chủ sử dụng
giả lập của `infra/mocks/ilis`. Có một người đại diện tổ chức (`vneid-gl-0009`, Công ty Giả Lập M) và
một người VNeID mức 1 (`vneid-gl-0011`) để kiểm `AUTH_IDENTITY_LEVEL_INSUFFICIENT`. Ba công dân
`vneid-ct-0001..0003` là công dân mẫu Đặc khu Cô Tô cho bản demo Cô Tô, đang đứng tên các thửa đất
mẫu do `infra/compose/gia-lap/coto-vneid-demo.sql` nạp.

## Đường dẫn

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck |
| `GET /.well-known/openid-configuration` | discovery |
| `GET /jwks` | khoá công khai RS256 (sinh mới mỗi lần khởi động, không lưu ra đĩa) |
| `GET /authorize` | trang "đồng ý chia sẻ" ghi rõ GIẢ LẬP: chọn công dân, chọn kịch bản lỗi |
| `POST /authorize/decision` | đồng ý hoặc từ chối, chuyển về `redirect_uri` kèm `code` hoặc `error` |
| `POST /token` | authorization code, PKCE S256, `client_secret_post` hoặc `client_secret_basic` |
| `GET`, `POST /userinfo` | claim định danh theo access_token |
| `GET /scenarios` | liệt kê kịch bản |

Claim định danh (id_token, userinfo): `sub`, `personal_id`, `full_name`, `birthdate`,
`permanent_address`, `identity_level` (`level_1`/`level_2`, đúng enum `identity_level` của
`db/identity`), và với người đại diện tổ chức `org_vneid_id`, `org_name`, `org_tax_code`,
`org_title`, `org_identity_level`. Mọi phản hồi có `X-Mock-Simulated: true`, claim có `simulated: true`.

Cấu hình: `VNEID_MOCK_ISSUER` (URL trình duyệt thấy, cũng là `iss`), `VNEID_MOCK_CLIENT_ID`,
`VNEID_MOCK_CLIENT_SECRET`, `VNEID_MOCK_REDIRECT_PREFIXES` (danh sách tiền tố `redirect_uri` cho phép,
cách dấu phẩy), `VNEID_MOCK_SCENARIO`, `VNEID_MOCK_TIMEOUT_DELAY`, `VNEID_MOCK_SLOW_DELAY`.

## Kịch bản (nhóm lỗi `docs/05` mục 5.9)

Chọn theo thứ tự: header `X-Mock-Scenario` ở `/token`, `/userinfo` → ô "Kịch bản" trên trang đồng ý
(đường đi qua Keycloak, trình duyệt không đặt được header) → biến `VNEID_MOCK_SCENARIO`.
Header `X-Mock-Error-Class` cho biết nhóm lỗi.

| Kịch bản | Kết quả | Nhóm |
|---|---|---|
| `normal` | đúng | — |
| `slow` | trễ `VNEID_MOCK_SLOW_DELAY` rồi trả đúng | — |
| `timeout` | giữ kết nối `VNEID_MOCK_TIMEOUT_DELAY` rồi 504 | `transport` |
| `http_500`, `http_502`, `http_503`, `http_504` | mã tương ứng ở `/token`, `/userinfo` | `transport` |
| `http_429` | 429, `Retry-After: 60` | `rate_limit` |
| `http_401` | `/token` trả `invalid_client` | `auth` |
| `access_denied` | công dân từ chối: chuyển về kèm `error=access_denied` | `auth` |
| `contract` | 200 nhưng thiếu `personal_id`, `identity_level` | `contract` |
| `bad_signature` | id_token ký bằng khoá không có trong JWKS | `contract` |
| `wrong_issuer` | id_token mang `iss` khác | `contract` |
| `expired` | id_token đã hết hạn | `contract` |

Với kịch bản lỗi, Keycloak không cấp code cho cổng công dân (kiểm ở `infra/keycloak/tests`).

## Kiểm thử

`make mocks-test` (go vet, go test -race, độ phủ).

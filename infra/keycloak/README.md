# infra/keycloak — realm dạng mã (task T2.1)

Hai realm theo bản chốt D-08 (`docs/13` mục 13.2) và thiết kế ở `docs/06` mục 5, `docs/04` mục 2.
Tên realm `citizens`, `officers` là đề xuất ở `docs/06` mục 5.2.

| Tệp | Nội dung |
|---|---|
| `realms/citizens-realm.json` | Realm công dân: VNeID là IdP môi giới duy nhất |
| `realms/officers-realm.json` | Realm cán bộ: mật khẩu + TOTP bắt buộc, bốn vai trò D-01 |
| `tests/kiem-thu-realm.py` | Kiểm thử trên hạ tầng đang chạy (`make keycloak-test`), chỉ thư viện chuẩn Python |

`make up` chạy Keycloak với `--import-realm`: realm nạp khi **chưa có** trong volume. Sửa tệp realm thì
`make keycloak-reset` (xoá volume Keycloak, nạp lại, khởi động lại hai gateway để bỏ JWKS cũ).
Giá trị `${VAR}` / `${VAR:mặc định}` trong tệp realm do Keycloak thay từ biến môi trường của container
(`.env.example`, `.env`, khối `environment` của dịch vụ `keycloak` trong Compose). Tệp realm không chứa
bí mật, không chứa người dùng có mật khẩu.

## Đường vào

Trình duyệt vào realm qua gateway, không qua cổng Keycloak: realm công dân qua `gateway-public`, realm
cán bộ qua `gateway-admin` (giới hạn dải IP, `docs/06` mục 5.6). `frontendUrl` của từng realm trỏ đúng
gateway nên `iss` của token là `http://localhost:<cổng gateway>/realms/<realm>` trên máy dev
(`CẦN CHỐT: T2.1-OIDC-HOSTNAME` — hostname thật, `docs/04` mục 2.3). `KC_HOSTNAME_BACKCHANNEL_DYNAMIC`
để discovery gọi qua `keycloak:8080` trả `jwks_uri`, `token_endpoint` trong mạng Compose: gateway
và service kiểm token bằng JWKS lấy qua kênh này. Cổng `KEYCLOAK_HOST_PORT` (127.0.0.1) chỉ để vào bảng
điều khiển quản trị trên máy dev.

## Realm `citizens`

- Luồng trình duyệt `citizens-browser`: cookie phiên, hoặc chuyển thẳng sang IdP `vneid`
  (`identity-provider-redirector`). Không có biểu mẫu mật khẩu, không OTP.
- Đăng ký, cấp token bằng mật khẩu (direct grant), quên mật khẩu: tắt ở cờ realm và trỏ luồng
  `citizens-deny-all`. Không hành động bắt buộc nào về mật khẩu, OTP, thư điện tử. Bảng điều khiển
  tài khoản (`account`) tắt.
- IdP `vneid`: OIDC, authorization code + PKCE S256, kiểm chữ ký id_token bằng JWKS và kiểm `iss`.
  Máy dev trỏ `infra/mocks/vneid`. Lần đầu đăng nhập chạy `vneid-first-login`: tạo người dùng ngay,
  không trang xem lại hồ sơ, không liên kết bằng mật khẩu.
- Claim VNeID ghi vào thuộc tính người dùng (chỉ quản trị xem, không ai sửa được qua giao diện; đồng bộ
  lại mỗi lần đăng nhập, `syncMode FORCE`).
- Client `citizen-portal` (bí mật, PKCE S256): identity-service đổi code lấy token ở
  `POST /api/v1/auth/vneid/callback` (`docs/04` mục 2.1). Valid Redirect URIs là danh sách cho phép đúng hai
  giá trị, khớp tuyệt đối, không ký tự đại diện: cổng web `${KC_WEB_ORIGIN}/dang-nhap/xu-ly` (`docs/04` QT-VR1, task
  T2.22) và ứng dụng điện thoại `${KC_CITIZEN_APP_REDIRECT_URI}`, mặc định `sangddcantho://dang-nhap/xu-ly` (`docs/04`
  QT-VR7, task T4.19; đề xuất của tài liệu, CẦN CHỐT: CC-228). Cùng hai giá trị với
  `Gddd__CitizenLogin__AllowedRedirectUris__0`, `__1` của identity-service (Compose: cùng biến; Helm: chart keycloak và
  identity-service cùng dựng từ `global.mobileApp.scheme` của bản triển khai). Valid Post Logout Redirect
  URIs đúng một giá trị `${KC_WEB_ORIGIN}/` (`docs/04` QT-VR6, task T2.24); giá trị khác (kể cả `/*`) bị 400. Client `api-gateway-public`: không có luồng
  cấp token, chỉ để gateway khai `client_id`.
- Client `identity-service-citizen-sessions` (client credentials, T2.15): identity-service đọc phiên của
  công dân cho `GET /api/v1/me/sessions` (`GET admin/realms/citizens/users/{id}/sessions`). Tài khoản dịch
  vụ chỉ có `view-users` của `realm-management` ở realm `citizens`: không sửa, không xoá phiên, không chạm
  realm `officers`. Bí mật `KC_IDENTITY_SERVICE_CITIZEN_SESSIONS_CLIENT_SECRET` (`.env.example`, giá trị `dev-`).

Token công dân (`docs/04` mục 2.3):

| Claim | access_token | id_token |
|---|---|---|
| `iss`, `sub`, `sid`, `aud` = `gddd-public-api` | có | có (`aud` = client) |
| `identity_provider` = `vneid`, `vneid_level` (`level_1`/`level_2`), `vneid_subject_id` | có | có |
| `personal_id`, `full_name`, `birthdate`, `permanent_address`, `org_*` | **không** | có |
| vai trò, mã quyền, phạm vi dữ liệu | không | không |

access_token 15 phút; phiên và refresh_token 30 ngày, quay vòng mỗi lần dùng, dùng lại thì bị từ chối.

## Realm `officers`

- Luồng trình duyệt `officers-browser`: cookie phiên, hoặc (mật khẩu REQUIRED **và** TOTP REQUIRED).
  Không có nhánh CONDITIONAL. Tài khoản chưa có TOTP bị buộc đăng ký trước khi có token
  (`CONFIGURE_TOTP` là hành động mặc định của tài khoản mới). `AC-030`, `docs/06` mục 5.5.
- TOTP: `HmacSHA1`, 6 chữ số, 30 giây, cửa sổ lệch 1, không dùng lại mã — giá trị mặc định của
  Keycloak, không tự đặt. `CẦN CHỐT` (`docs/06` mục 5.9): yếu tố thứ hai dùng TOTP, khoá vật lý hay SMS.
- Chống dò: khoá sau 5 lần sai liên tiếp, tính cả lần sai TOTP; khoá đến khi quản trị mở
  (`permanentLockout`, `maxTemporaryLockouts` = 0, `AC-035`). Tắt kiểm "đăng nhập dồn dập" của Keycloak
  (`quickLoginCheckMilliSeconds` = 0, task T2.16): với giá trị 1000 cũ, hai lần sai cách nhau dưới 1 giây
  (bấm gửi hai lần, hoặc máy chậm làm Keycloak ghi hai lần sai sát nhau) khoá tạm 60 giây ngay từ lần
  sai thứ hai, trái ngưỡng đúng 5 lần của `AC-035`, và trong lúc khoá tạm các lần sai sau không được đếm.
  Tần suất theo địa chỉ IP do gateway giới hạn (`GATEWAY_RL_OFFICER_LOGIN_PER_15MIN`, chỉ đếm hai `POST` gửi bí mật), đúng phần "giới
  hạn tần suất theo địa chỉ IP ở gateway trước Keycloak" của `AC-035`.
- Chính sách mật khẩu đọc từ `KC_OFFICERS_PASSWORD_POLICY` (`.env.example`): băm argon2, không chứa
  tên đăng nhập, thư điện tử, lịch sử, buộc đổi định kỳ — số cụ thể dùng mặc định của Keycloak.
  `CẦN CHỐT: T2.1-PASSWORD-POLICY` (`docs/06` mục 5.9). Danh sách mật khẩu bị cấm chưa có.
- Không tự đăng ký, không quên mật khẩu qua thư (`officers-deny-all`); đặt lại qua identity-service.
- Vai trò realm: `receiving_officer`, `verification_officer`, `unit_leader`, `system_admin` (D-01,
  `docs/06` mục 5.3). `statistics_officer` **chưa tạo** vì chưa có dòng trong bảng `role`.
- Client `officer-portal` (công khai, PKCE S256, `fullScopeAllowed` tắt, chỉ ánh xạ bốn vai trò
  trên): token mang `realm_access.roles`, `acr` = `2fa`, `aud` = `gddd-admin-api`. `acr` là giá trị cố
  định: luồng không có đường nào cấp token mà chưa qua TOTP. Valid Redirect URIs và Valid Post Logout Redirect URIs
  cùng đúng một giá trị `${KC_ADMIN_WEB_ORIGIN}/admin` (`docs/04` QT-VR5, task T2.24), khớp tuyệt đối, không ký tự
  đại diện; giá trị cũ `/admin/auth/callback`, `/*`, đường con `/admin/...` bị 400. access_token 30 phút; phiên không hoạt
  động 30 phút (`QT-A16`), tối đa 8 giờ.
- Client `identity-service-admin` (client credentials): tài khoản dịch vụ có `manage-users`,
  `view-users`, `query-users`, `view-events`, `view-realm` của `realm-management` (`KC-04`).
  Client `api-gateway-admin`: không có luồng cấp token.
- Bật ghi sự kiện đăng nhập và sự kiện quản trị (kèm chi tiết) ở cả hai realm (`KC-05`, `AC-058`).
- Không có tài khoản cán bộ nào cài sẵn (`AC-069`).

## Phạm vi dữ liệu và mã quyền: không nằm trong token

`docs/06` mục 5.3 và `docs/04` mục 2.3 quy định token **không** mang mã quyền, phạm vi dữ liệu hay hình
thức giao dịch được giao: service đọc `role_permission`, `officer_data_scope`,
`officer_assigned_case_type` ở mỗi yêu cầu (`AC-005`). `libs/dotnet/Gddd.DataScope` dựng ngữ cảnh từ
`AccessService.GetOfficerAccessContext` của identity-service rồi đặt biến phiên `app.admin_unit_codes`,
`app.city_wide`, không đọc claim. Vì vậy realm không có claim `admin_unit_codes`, `city_wide`; kiểm
thử khẳng định điều đó.

## Giới hạn dải IP

Theo `docs/06` mục 5.6 không dựa vào Keycloak để chặn IP: chặn ở `gateway-admin`
(`ip-restriction`, `GATEWAY_ADMIN_ALLOW_CIDR_*`, `CẦN CHỐT: T1.9-ADMIN-CIDR`) đặt trước mọi đường dẫn
của realm cán bộ, và ở identity-service khi kiểm phiên.

## IP người dùng sau gateway (T2.17)

Keycloak ghi IP vào phiên (nguồn của `client_ip_masked` ở `GET /api/v1/me/sessions`) và sự kiện đăng nhập
(cảnh báo chống dò `AC-035` kèm địa chỉ IP). Sau gateway, địa chỉ kết nối là IP container gateway, nên Keycloak
đọc `X-Forwarded-For` (`KC_PROXY_HEADERS=xforwarded`), **chỉ** từ hai gateway:

- Hai gateway gọi Keycloak qua bí danh `keycloak-edge` trên mạng Compose riêng `keycloak-edge` (`internal`, chỉ
  `keycloak`, `gateway-public`, `gateway-admin`). Service khác gọi `keycloak:8080` qua mạng mặc định; cổng
  127.0.0.1:`KEYCLOAK_HOST_PORT` cũng đi qua mạng mặc định.
- `scripts/khoi-dong.sh` (entrypoint) tính `KC_PROXY_TRUSTED_ADDRESSES` lúc khởi động: mọi địa chỉ của dải mạng
  `keycloak-edge` trừ địa chỉ cầu nối (địa chỉ máy chủ Docker trong mạng đó), rồi chạy `kc.sh`. Dải do Docker cấp,
  không cố định, để nhiều `COMPOSE_PROJECT` chạy song song không đụng dải. Không tính được thì container thoát
  lỗi: không bao giờ chạy với danh sách rỗng (rỗng là tin mọi nguồn). Dòng `khoi-dong.sh: ...` trong nhật ký
  Keycloak in dải đã tin.
- Gateway ghi đè `X-Forwarded-For` bằng địa chỉ kết nối tới gateway (`infra/gateway/README.md`), nên client
  gửi `X-Forwarded-For` giả qua gateway không đổi được IP Keycloak ghi; gọi thẳng Keycloak kèm header giả thì
  Keycloak bỏ header vì nguồn không tin cậy.
- Trên máy dev, IP ghi nhận là địa chỉ cầu nối của mạng mặc định của dự án Compose (ví dụ `172.x.0.1`): cổng
  công bố trên 127.0.0.1 đi qua cầu nối đó, đó là "IP máy chủ gọi vào", không phải IP container gateway.
- Kiểm tự động: mục 7 của `make smoke-v2`.

Service .NET/Go sau gateway chưa đọc `X-Forwarded-For` (identity-service ghi `officer_session.client_ip_masked`
từ địa chỉ kết nối, tức IP container gateway): việc của service, ghi trong báo cáo T2.17.

## Kiểm thử

```bash
make up                 # hoặc: make up COMPOSE_PROJECT=<tên> khi chạy song song
make keycloak-test
```

Kiểm thử tạo một tài khoản cán bộ tạm qua API quản trị rồi xoá; xoá cả tài khoản công dân do lần chạy
tạo trong Keycloak. Có đoạn chờ qua hai cửa sổ TOTP (khoảng một phút).

Từ T2.20 (hợp đồng T2.C11, `docs/04` mục 1.7 "Đếm lượt đăng nhập cán bộ", đề xuất; ngưỡng thật `CC-130`), qua
`gateway-admin` chỉ `POST /realms/officers/login-actions/authenticate` và
`POST /realms/officers/login-actions/reset-credentials` tính vào `GATEWAY_RL_OFFICER_LOGIN_PER_15MIN` (60 mỗi 15 phút
cho mỗi IP). Các `GET` trang đăng nhập, `POST login-actions/required-action` (đăng ký TOTP), endpoint token, tài nguyên
tĩnh đếm riêng theo `GATEWAY_RL_ANONYMOUS_OTHER_PER_MIN` (`infra/gateway/README.md`). Một lượt đăng nhập cán bộ mới
(gửi mật khẩu rồi đăng ký TOTP) tính 1 yêu cầu; đăng nhập lại có TOTP tính 2; mỗi lần gửi mật khẩu sai tính 1. Chạy
`make keycloak-test`, `make gateway-test`, `make smoke-v2`, `make gateway-route-test` liền nhau không chạm 429.

# infra/gateway — API Gateway (task T1.9)

Apache APISIX 3.14 chế độ DB-less (`deployment.role: data_plane`, `config_provider: yaml`): không
etcd, không Admin API; tuyến khai trong tệp, sửa tệp rồi `make gateway-reload`.

**Chọn APISIX là đề xuất của task T1.9**, không phải quyết định: `docs/02` mục 2.1 và `docs/04`
mục 1.9 còn để mở Kong hay APISIX (`CẦN CHỐT: GW-PLATFORM`). Lý do đề xuất: bản mã nguồn mở
Apache 2.0 có sẵn `openid-connect` kiểm token bằng JWKS của Keycloak; Kong mã nguồn mở không có.

## Hai cụm (docs/04 mục 1.9)

| Dịch vụ Compose | Tệp tuyến | Cổng máy chủ | Phục vụ |
|---|---|---|---|
| `gateway-public` | `apisix/apisix-public.yaml` | 15485 | `/api/v1/**` không tiền tố `admin`, `/realms/citizens/**` |
| `gateway-admin` | `apisix/apisix-admin.yaml` | 15486 | `/api/v1/admin/**`, `/realms/officers/**`; chỉ dải IP `GATEWAY_ADMIN_ALLOW_CIDR_*` |

Đường dẫn không khai báo trả `404 NOT_FOUND` do gateway sinh; `/api/v1/admin/**` không có trên cụm
công khai.

## Việc của gateway

- Định tuyến theo bảng `docs/04` mục 1.9. Chín service chưa chạy: upstream trỏ `<service>:8080`
  (cổng đề xuất), gọi tới trả `503 INTERNAL_ERROR`. Tile có hàm trong `infra/geo-tile` đi thẳng
  `pg-tileserv` (`/api/v1/tiles/{listings,admin-units,parcels}/{z}/{x}/{y}.mvt` → `/geo_tile.<hàm>/...pbf`).
  `/api/v1/admin-units` và `/api/v1/land-types` (danh mục công khai, T1.C6) đi tới
  `land-parcel-service`; `/api/v1/admin-units` khớp đúng, không thuộc nhóm `/api/v1/admin/**`. Hai danh mục
  này cũng có trên cụm quản trị (tuyến `admin-public-catalogs`, T3.6): cổng quản trị đọc chúng cùng nguồn; không
  đòi token, vẫn sau giới hạn dải IP của cụm. Hướng ngược lại (`/api/v1/admin/**` trên cụm công khai) vẫn cấm.
- Webhook đối tác (`/api/v1/webhooks/*`, `docs/04` mục 4.1) ở cụm công khai tới `integration-gateway`, gateway
  không kiểm chữ ký (việc của service). `/api/v1/webhooks/payment-gateway` thêm giới hạn IP nguồn
  `GATEWAY_WEBHOOK_PAYMENT_ALLOW_CIDR_1`, `_2` (mặc định máy phát triển `127.0.0.1/32`, `172.16.0.0/12`; dải thật
  `CẦN CHỐT: T3.6-WEBHOOK-PAYMENT-CIDR`). mTLS của webhook công chứng, Kho bạc, iLIS chưa dựng.
- Bộ định tuyến `radixtree_uri_with_parameter` (`config.yaml`, `apisix.router.http`; task T2.18, V2 L3). Mặc
  định của APISIX 3.14 là `radixtree_host_uri`, không hiểu tham số `:id`: tuyến
  `/api/v1/cases/:id/documents` (tải giấy tờ, giới hạn 30 mỗi giờ) và `.../:parcel_code/allowed-case-types`
  không bao giờ khớp, yêu cầu rơi xuống tuyến bắt rộng `/api/v1/cases/*` tới `transaction-service` và nhận 404.
  `:ten` khớp đúng một đoạn đường dẫn, `*` khớp phần còn lại. Nhiều tuyến cùng khớp: `priority` cao hơn thắng,
  cùng `priority` thì tiền tố dài hơn thắng; tuyến cụ thể trùng tiền tố với tuyến bắt rộng đặt `priority: 10`.
- Kiểm tuyến tĩnh (T4.25, V4 lần 1 L2): `make gateway-route-check`, nằm trong `make check`, không cần cụm
  (`tests/kiem-tra-tuyen-tinh.py`). Mô phỏng bộ định tuyến trên `apisix-*.yaml` và kiểm: mọi đường dẫn + phương
  thức của `contracts/openapi` khớp tuyến ở đúng cụm, tới đúng service; mỗi mẫu của bảng định tuyến docs/04
  mục 1.9 có tuyến ở đúng cụm; GET gốc của mẫu không bị chuyển sang service khác; cụm công khai không khai
  `/api/v1/admin/**`. Hai thứ tự (priority trước hay tiền tố dài trước) phải ra cùng tuyến.
- Kiểm tuyến tự động: `make gateway-route-test` (sau `make up-v2`; `tests/kiem-thu-tuyen.py`). Gửi yêu cầu thật
  tới hai gateway cho mọi đường dẫn + phương thức của `contracts/openapi/*.openapi.yaml`, mỗi yêu cầu một
  `X-Request-Id`, rồi đọc nhật ký truy cập: `route_id` (`-` là 404 do gateway sinh, không tuyến nào khớp),
  `upstream_id` của tuyến phải là service khai đường dẫn đó (tên tệp OpenAPI; ngoại lệ: tile có hàm MVT đi
  `pg-tileserv`), `upstream_addr` phải là địa chỉ container của service đó, cụm đúng (`/admin/**` chỉ ở cụm
  quản trị, cụm kia trả 404 của gateway), đường dẫn công khai không bị đòi token. Phương thức ghi của công dân
  gửi token hỏng (gateway 401 sau khi khớp tuyến, không tạo dữ liệu); của cán bộ gửi token của cán bộ tạm không
  vai trò (service trả 403). `make smoke-v2` có thêm phép tải tệp multipart qua gateway (201).
- Kiểm token (realm `citizens` ở cụm công khai, `officers` ở cụm quản trị) bằng `openid-connect`
  `bearer_only` + JWKS; thiếu hoặc hỏng token trả `401 AUTH_REQUIRED`. Không kiểm mã quyền, không
  kiểm phạm vi (`QT-GW1`). Realm dựng ở T2.1.
- Sổ cái minh bạch công khai (M23/T3, `docs/04` mục 3.13b, màn C-23): cụm công khai có tuyến
  `public-ledger` cho `/api/v1/ledger/*`, chỉ `GET`/`OPTIONS`, không token, tới `blockchain-service`.
  Nhóm đếm riêng `public-ledger`, `GATEWAY_RL_PUBLIC_LEDGER_PER_MIN` = 60 mỗi phút mỗi IP; băm IP làm khoá.
  `/api/v1/admin/ledger/**` không có trên cụm công khai (chỉ khớp `/api/v1/ledger/*`).
- Giới hạn tần suất `limit-count` trong Redis, số từ `.env.example` (`GATEWAY_RL_*`, theo `docs/04`
  mục 1.7); vượt trả `429 RATE_LIMITED` kèm `Retry-After`, `X-RateLimit-Limit`,
  `X-RateLimit-Remaining`. Khoá đếm là băm IP có muối (`GATEWAY_IP_HASH_SALT`).
- `X-Request-Id`: dùng lại giá trị client gửi, không có thì sinh UUID; trả trong phản hồi.
- Plugin riêng `gddd-edge` (`apisix/plugins/apisix/plugins/gddd-edge.lua`): băm IP, header bảo mật,
  bỏ header CORS của upstream, đổi lỗi do gateway sinh sang vỏ lỗi `ErrorEnvelope`.
- Header bảo mật (`gddd-edge`): tuyến API và mọi lỗi do gateway sinh mang
  `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'`, `X-Frame-Options: DENY`.
  Tuyến có upstream trong `browser_page_upstreams` (Keycloak: `/realms/*`, `/resources/*`) giữ CSP,
  `X-Frame-Options` và trang lỗi HTML của Keycloak (T2.1b: CSP của API chặn CSS, JS, ảnh QR TOTP);
  phản hồi Keycloak không kèm CSP (tài nguyên tĩnh, chuyển hướng) nhận `frame-ancestors 'self';
  object-src 'none'` và `X-Frame-Options: SAMEORIGIN`. `nosniff`, `Referrer-Policy`,
  `Cross-Origin-Opener-Policy` và HSTS (khi bật `hsts`) áp cho mọi tuyến. Kiểm: `make gateway-test`.
- Giới hạn đăng nhập cán bộ (T2.20 theo hợp đồng T2.C11, `docs/04` mục 1.7 "Đếm lượt đăng nhập cán bộ", đề
  xuất; ngưỡng thật `CC-130`, khoá đếm `T2.1-RL-KEY`): tuyến `keycloak-officers-login` chỉ khớp
  `POST /realms/officers/login-actions/authenticate` (gửi mật khẩu, mã TOTP) và
  `POST /realms/officers/login-actions/reset-credentials` (yêu cầu đặt lại mật khẩu), tức nơi dò được;
  `GATEWAY_RL_OFFICER_LOGIN_PER_15MIN` = 60 mỗi 15 phút mỗi IP. Một lượt đăng nhập đủ hai yếu tố tốn 2 yêu cầu
  đếm (khoảng 30 lượt mỗi IP mỗi 15 phút). Mọi `GET` tới `/protocol/openid-connect/auth` và `/login-actions/*`,
  `POST /login-actions/required-action` (đăng ký TOTP sau khi đã qua mật khẩu), endpoint token (đổi code,
  `refresh_token`, `client_credentials`), discovery, JWKS, logout, `login-status-iframe.html`, tài nguyên tĩnh
  `/resources/*` đi tuyến `keycloak-officers`, giới hạn theo IP bằng `GATEWAY_RL_ANONYMOUS_OTHER_PER_MIN` (nhóm
  đếm `officer-realm-other`). Realm cán bộ tắt cấp token bằng mật khẩu (`directAccessGrantsEnabled: false`), nên
  endpoint token không dùng để dò mật khẩu; chống dò theo tài khoản là khoá sau 5 lần sai của realm (AC-035).
  Bản T2.18 (20 mỗi 15 phút, đếm mọi `GET`, `POST` của hai nhóm) tốn 4 yêu cầu mỗi lượt, một IP (cả cơ quan sau
  NAT) chỉ đăng nhập được 5 lượt mỗi 15 phút (báo cáo V2 lần 2, G7).
- Ký từ xa (T2.20 theo hợp đồng T2.C11, `docs/04` mục 3.6a, 1.7, đề xuất): cụm công khai
  `POST /api/v1/signing-requests` (tuyến `citizen-signing-requests-create`, `GATEWAY_RL_SIGNING_CREATE_PER_MIN` = 10
  mỗi phút) và `GET /api/v1/signing-requests/*` (`citizen-signing-requests-poll`,
  `GATEWAY_RL_SIGNING_POLL_PER_MIN` = 60 mỗi phút), token công dân; cụm quản trị
  `POST /api/v1/admin/signing-requests`, `GET /api/v1/admin/signing-requests/*` (cùng hai mức, nhóm đếm
  `admin-signing-create`, `admin-signing-poll`) và `/api/v1/admin/signer-bindings`, `/api/v1/admin/signer-bindings/*`
  (tuyến `admin-document`, mức mặc định của cán bộ), token cán bộ, tới `document-service`. Tài liệu đặt khoá đếm
  theo người ký; hiện đếm theo băm IP như mọi tuyến (`CẦN CHỐT: T2.1-RL-KEY`).
- CORS chỉ cho `GATEWAY_CORS_ALLOW_ORIGINS` (máy dev: `http://localhost:3000`).
- Ingress cùng nguồn của cổng web (T2.23, V2 lần 4 L11; `docs/02` mục 2.1, dòng 843–844, 960): tuyến cuối mỗi
  tệp (`citizen-web` ở cụm công khai, `admin-web` ở cụm quản trị) nhận `/` và `/*` với `priority: -100`, chỉ khi
  đường dẫn không bắt đầu bằng `/api`, `/realms`, `/resources` (cụm công khai thêm `/admin`). Vì vậy 404 của
  `/api/**` vẫn là 404 JSON do gateway sinh (`route_id` `-`), và cổng quản trị `/admin/**` không có mặt trên cụm
  công khai (404 của gateway, không tới web). `web/src/api/client.ts` gọi `/api/v1` cùng nguồn với
  `credentials: "include"`; CORS giữ `allow_credential: false`. Upstream web khai ở `web_page_upstreams` của
  `gddd-edge`: phản hồi của web mang `web_csp` (thay CSP API vốn chặn JS, CSS của trang) và `X-Frame-Options:
  DENY`, trang lỗi HTML của web giữ nguyên; web chưa chạy thì lỗi 502/503 do gateway sinh vẫn là vỏ lỗi JSON.
  `script-src 'unsafe-inline'` vì Next.js 14 chèn script nội tuyến; bản nonce cần middleware của web
  (`CẦN CHỐT: T2.23-WEB-CSP`). Tuyến web không giới hạn tần suất (`CẦN CHỐT: T2.23-WEB-RL`). Kiểm: `make web-smoke`.
- IP người gọi gửi cho upstream (T2.17): `config.yaml` không khai `apisix.trusted_addresses` và
  `real_ip_from` chỉ 127.0.0.1, nên lõi APISIX coi mọi client là không tin cậy, bỏ `X-Forwarded-*` client gửi
  và đặt `X-Forwarded-For` = `X-Real-IP` = địa chỉ kết nối tới gateway (ghi đè, không nối thêm). `gddd-edge`
  bỏ thêm header `Forwarded` (RFC 7239) của client, và đặt `X-Forwarded-Host`, `X-Forwarded-Port` theo header
  `Host` (giữ cổng client gọi, thay `$server_port` 9080 trong container): Keycloak dựng `token_endpoint`, `jwks_uri`
  của discovery qua gateway theo hai header này. Upstream Keycloak đi qua bí danh `keycloak-edge` trên mạng
  riêng `keycloak-edge` (xem `infra/keycloak/README.md`): Keycloak chỉ tin `X-Forwarded-For` đến từ mạng đó.
  Môi trường có bộ cân bằng tải trước gateway thì khai đúng địa chỉ của nó ở `trusted_addresses` và
  `nginx_config.http.real_ip_from`.
- Nhật ký truy cập JSON: thời điểm, băm IP, phương thức, đường dẫn gốc (không chuỗi truy vấn), mã
  trạng thái, thời gian, `X-Request-Id`; từ T2.18 thêm `route_id` (tuyến đã khớp, `-` khi không khớp) và
  `upstream_addr` (địa chỉ nội bộ của service đích). Không ghi IP người gọi.

## Chưa đạt so với docs/04 mục 1.7

- `limit-count` đếm cửa sổ cố định, tài liệu ghi cửa sổ trượt.
- Một tuyến một `limit-count`: mức 200/giờ của mã xác minh chưa thực thi (`CẦN CHỐT: T1.9-VERIFY-HOURLY`).
- Người đã đăng nhập đếm theo băm IP, chưa theo `citizen_id`/`officer_id` (`CẦN CHỐT: T2.1-RL-KEY`).
- Nhật ký lỗi của nginx (mức `warn` trở lên) vẫn in `client: <IP>` theo định dạng cố định của nginx.

## Healthcheck

`/status` cổng 7085 trong container. Không dùng `/status/ready`: ở chế độ yaml của APISIX 3.14 worker
thừa hưởng cấu hình từ tiến trình chủ nên luôn báo chưa nhận cấu hình (503).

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
  `land-parcel-service`; `/api/v1/admin-units` khớp đúng, không thuộc nhóm `/api/v1/admin/**`.
- Kiểm token (realm `citizens` ở cụm công khai, `officers` ở cụm quản trị) bằng `openid-connect`
  `bearer_only` + JWKS; thiếu hoặc hỏng token trả `401 AUTH_REQUIRED`. Không kiểm mã quyền, không
  kiểm phạm vi (`QT-GW1`). Realm dựng ở T2.1.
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
  `Cross-Origin-Opener-Policy` và HSTS (khi bật `hsts`) áp cho mọi tuyến. Kiểm: `make gateway-test`
  (gọi tuyến realm cán bộ qua gateway bốn lần, tính vào mức `GATEWAY_RL_OFFICER_LOGIN_PER_15MIN`; chạy
  `make keycloak-test` trước nếu chạy cả hai trong 15 phút).
- CORS chỉ cho `GATEWAY_CORS_ALLOW_ORIGINS` (máy dev: `http://localhost:3000`).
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
  trạng thái, thời gian, `X-Request-Id`. Không ghi IP.

## Chưa đạt so với docs/04 mục 1.7

- `limit-count` đếm cửa sổ cố định, tài liệu ghi cửa sổ trượt.
- Một tuyến một `limit-count`: mức 200/giờ của mã xác minh chưa thực thi (`CẦN CHỐT: T1.9-VERIFY-HOURLY`).
- Người đã đăng nhập đếm theo băm IP, chưa theo `citizen_id`/`officer_id` (`CẦN CHỐT: T2.1-RL-KEY`).
- Nhật ký lỗi của nginx (mức `warn` trở lên) vẫn in `client: <IP>` theo định dạng cố định của nginx.

## Healthcheck

`/status` cổng 7085 trong container. Không dùng `/status/ready`: ở chế độ yaml của APISIX 3.14 worker
thừa hưởng cấu hình từ tiến trình chủ nên luôn báo chưa nhận cấu hình (503).

# infra/compose — hạ tầng máy phát triển

Docker Compose cho đủ hạ tầng bảng 13.3 (`docs/13-ke-hoach-thuc-thi.md`) ở mức máy phát triển: mỗi
thành phần một instance, không Patroni, không TLS. Không dùng cho môi trường nào khác.

## Chạy

```bash
cp .env.example .env        # tuỳ chọn: đổi mật khẩu, đổi cổng
make up                     # dựng, chờ mọi healthcheck (docker compose up -d --wait)
make ps                     # trạng thái
make logs S=ilis-mock       # nhật ký một dịch vụ
make db-reset               # xoá volume PostgreSQL, nạp lại lược đồ db/
make geo-tile-reload        # nạp lại hàm MVT (infra/geo-tile/sql)
make gateway-reload         # khởi động lại hai gateway sau khi sửa infra/gateway
make gateway-test           # kiểm header bảo mật hai gateway (CSP API, CSP của Keycloak)
make up COMPOSE_PROJECT=x   # tên dự án Compose khác (chạy song song nhiều worktree; đổi cả cổng trong .env)
make mocks-test             # test tự động của giả lập iLIS
make down                   # dừng, giữ volume
make down-v                 # dừng và xoá volume ("make down -v" là cờ version của make)
```

Bước init của `make up` (`scripts/chay-init.sh`, T2.1b): chạy sáu dịch vụ init theo đợt
(`db-init,kafka-init,rabbitmq-init,minio-init` rồi `geo-tile-init,dev-seed`) bằng `up -d --no-deps`, hỏi trạng
thái bằng `docker inspect` có hạn chờ `WAIT_TIMEOUT`. Không dùng `docker compose up` gắn đầu ra: khi
máy tải nặng dockerd có lúc mất sự kiện thoát (container báo `Up` mà không còn tiến trình, `docker
exec` báo `cannot exec in a stopped state`), lệnh đó chờ vô hạn. Mỗi init in dòng `gddd-init-ok` khi
thoát 0; container báo `Up`, không tiến trình và đã có dòng này thì coi là xong kèm cảnh báo.

Biến môi trường của container lấy từ `.env.example` ở gốc kho rồi đè bằng `.env` (gitignore).
Cổng máy chủ đọc từ `.env` khi chạy qua Makefile; không có `.env` thì dùng mặc định dưới đây.
Mọi cổng chỉ gắn `127.0.0.1`.

## Dịch vụ

| Dịch vụ | Image | Cổng máy chủ → container | Healthcheck |
|---|---|---|---|
| `postgres` | `postgis/postgis:16-3.4` | 15432 → 5432 | `pg_isready` |
| `db-init` (chạy một lần) | `postgis/postgis:16-3.4` | — | thoát 0 sau khi nạp `db/` bằng `db/nap-thu.sh` và đặt mật khẩu chín `svc_*` |
| `geo-tile-init` (chạy một lần) | `postgis/postgis:16-3.4` | — | thoát 0 sau khi nạp `infra/geo-tile` |
| `dev-seed` (chạy một lần) | `postgis/postgis:16-3.4` | — | thoát 0 sau khi nạp dữ liệu GIẢ LẬP `gia-lap/` |
| `pg-tileserv` | `pramsey/pg_tileserv@sha256:e390…84be` | 15478 → 7800 | `/health` |
| `gateway-public` | `apache/apisix:3.14.1-debian` | 15485 → 9080 | `/status` cổng 7085 |
| `gateway-admin` | `apache/apisix:3.14.1-debian` | 15486 → 9080 | `/status` cổng 7085 |
| `redis` | `redis:7-alpine` | 15479 → 6379 | `redis-cli ping` |
| `elasticsearch` | `elasticsearch:8.17.4` | 15492 → 9200 | `_cluster/health` vàng trở lên |
| `kafka` (KRaft, một broker) | `apache/kafka:3.7.2` | 15494 → 9094 (`localhost:15494`) | `kafka-broker-api-versions.sh` |
| `kafka-init` (chạy một lần) | `apache/kafka:3.7.2` | — | thoát 0 sau khi tạo topic |
| `rabbitmq` | `rabbitmq:4.1-management-alpine` | 15472 → 5672, 15473 → 15672 | `/api/health/checks/port-listener/5672` |
| `rabbitmq-init` (chạy một lần) | `curlimages/curl:8.11.1` | — | thoát 0 sau khi nạp định nghĩa |
| `minio` | `cgr.dev/chainguard/minio@sha256:8f5871e8…` (MinIO RELEASE.2026-12-10T19-06-49Z, xem ghi chú dưới bảng) | 15400 → 9000, 15401 → 9001 | `mc ready local` |
| `minio-init` (chạy một lần, T2.12) | cùng ảnh `minio` | — | thoát 0 sau khi tạo bucket `case-documents`, `land-parcel-restriction-scans` |
| `clickhouse` | `clickhouse/clickhouse-server:24.8-alpine` | 15423 → 8123, 15424 → 9000 | `/ping` |
| `keycloak` (dev mode, realm `citizens`, `officers` nạp từ `infra/keycloak/realms`) | `quay.io/keycloak/keycloak:26.4.7` | 15480 → 8080 | `/health/ready` cổng 9000 |
| `vneid-mock` | dựng từ `infra/mocks/vneid` | 15491 → 8080 | `vneid-mock -healthcheck` |
| `ilis-mock` | dựng từ `infra/mocks/ilis` | 15490 → 8080 | `ilis-mock -healthcheck` |

Ảnh MinIO (task T2.14): `minio/minio` trên Docker Hub đã báo "pull access denied ... repository does not exist",
`quay.io/minio/minio` trả 401 khi kéo không đăng nhập. Đã thay bằng bản dựng MinIO của Chainguard, ghim digest
`cgr.dev/chainguard/minio@sha256:8f5871e8b468f4495c6c25abd7823e8b41dd8e74eb3c6befc0447a22bcb24ad5` (bản miễn phí
của Chainguard chỉ phát thẻ `latest`, nên ghim bằng digest). Ảnh giữ entrypoint `minio`, có sẵn `mc` và `sh`, nên
lệnh `server /data`, healthcheck `mc ready local`, `minio-init` và hai kiểm thử tích hợp
(`DocumentAppFixture.MinioImage`, `ScanStoreTests`) chỉ đổi tên ảnh. Đã kiểm chạy thật: tạo bucket, PUT/GET ký
SigV4, metadata `x-amz-meta-*`, URL ký sẵn (sửa chữ ký thì 403), `/minio/health/ready`. Ứng viên đã thử:
`bitnamilegacy/minio:2025.4.8` kéo được nhưng entrypoint là script Bitnami, `server /data` trong kiểm thử không
chạy nếu không sửa thêm mã kiểm thử, và kho `bitnamilegacy` không còn cập nhật; `bitnami/minio:latest` không còn;
`minio/mc` cũng bị từ chối như `minio/minio`. Khi đổi digest, kéo `cgr.dev/chainguard/minio:latest`, lấy digest
bằng `docker image inspect --format '{{json .RepoDigests}}'`, sửa đồng thời compose và hai tệp kiểm thử trên.

Trong mạng Compose các service gọi nhau bằng tên dịch vụ (`postgres:5432`, `kafka:9092`,
`rabbitmq:5672`, `ilis-mock:8080`...).

Cấu hình `pg_tileserv` ở `infra/geo-tile`, gateway ở `infra/gateway` (T1.9), realm Keycloak ở
`infra/keycloak` (T2.1; trình duyệt vào realm qua hai gateway, cổng 15480 chỉ cho bảng điều khiển
quản trị trên máy dev). Không có ở đây: các node và mạng riêng của Besu (T5.2, `infra/besu`, không chạy
trong cụm của sàn; Compose chỉ khai mạng ngoài `gddd-besu-net` cho `blockchain-service`), Debezium,
Prometheus và Grafana.

RabbitMQ lên 4.1 ở T1.9 (thống nhất với `libs/go/rabbitmq`). Volume tạo bởi 3.13: `make down-v`.

## Hồ sơ v2: service nghiệp vụ (T2.12)

```bash
make up-v2   COMPOSE_PROJECT=x   # make up, bảo đảm mạng ngoài Besu, giả lập, trust-init + reporting-init, chín service, web, mẫu thông báo
make seed-templates-dev COMPOSE_PROJECT=x  # CHỈ cụm dev: soạn + phát hành mẫu thông báo khởi tạo (up-v2 tự gọi)
make smoke-v2 COMPOSE_PROJECT=x  # kiểm khói (scripts/smoke-v2.py)
make web-smoke                   # kiểm cổng web qua hai gateway (scripts/web-smoke.py, T2.23)
make up-web  COMPOSE_PROJECT=x   # build lại riêng citizen-web, admin-web từ repo frontend (FRONTEND_DIR, mặc định ../../../GeoAIOT.LandExchange.Frontend)
make down-v2 COMPOSE_PROJECT=x   # dừng cả hồ sơ v2, xoá volume của dự án
```

`up-v2` bảo đảm mạng ngoài `gddd-besu-net` (của dự án Compose Besu tách riêng) tồn tại trên máy mới: thiếu
thì tạo bridge dải `10.77.26.0/24` với nhãn `gddd-besu` để `make besu-up` sau dùng lại, **không** dựng node
Besu. `up-v2` cũng tạo thư mục rỗng `infra/compose/secrets/` (755) vì `blockchain-service` mount cả thư mục
`./secrets:/besu:ro` (đọc `/besu/signer.key`); thiếu tệp khoá thì không bị Docker tạo thư mục con cùng tên ở
đường dẫn nguồn. Đặt khoá theo `infra/besu/README.md` mục triển khai demo (`infra/compose/secrets/signer.key`,
mode 400, uid 65532).

Cổng web (T2.23, V2 lần 4 L11): `up-v2` dựng thêm `citizen-web`, `admin-web` (build `Dockerfile` của repo `GeoAIOT.LandExchange.Frontend` qua
`FRONTEND_DIR`, mặc định `../../../GeoAIOT.LandExchange.Frontend` tính từ `infra/compose`; Node 22 alpine, chạy
người dùng `node`, không cổng máy chủ). Gateway là ingress cùng nguồn: mở
`http://localhost:15485/` (cổng công dân, cùng nguồn với `/api/v1`, `/realms/citizens`) và
`http://localhost:15486/admin` (cổng quản trị, cùng nguồn với `/api/v1/admin`, `/realms/officers`). Vì vậy
`KC_WEB_ORIGIN`, `KC_ADMIN_WEB_ORIGIN` trong `.env.example` là địa chỉ hai gateway; redirect URI công dân là
`http://localhost:15485/dang-nhap/xu-ly`, redirect URI và địa chỉ quay về sau đăng xuất cán bộ là
`http://localhost:15486/admin` (QT-VR5), quay về sau đăng xuất công dân `http://localhost:15485/` (QT-VR6). Giá trị dự
phòng khi chưa đặt hai biến là địa chỉ gateway (không còn cổng 3000, T2.24). `citizen-web` chạy với
`ADMIN_PORTAL_URL=${KC_ADMIN_WEB_ORIGIN}/admin` (liên kết "cổng quản trị nội bộ" ở `/dang-nhap`). Web đọc các URL này lúc chạy
(biến `environment` trong compose, T4.20); sửa mã frontend ở repo `GeoAIOT.LandExchange.Frontend` rồi `make up-web`.

`smoke-v2` có mục đăng nhập công dân đầu-cuối (T2.16): `GET /api/v1/auth/vneid/authorize-url` → realm
`citizens` → giả lập VNeID → `POST /api/v1/auth/vneid/callback` → `GET /api/v1/me/sessions`. `redirect_uri`
được phép của identity-service đặt bằng `Gddd__CitizenLogin__AllowedRedirectUris__0`
(`${KC_WEB_ORIGIN}/dang-nhap/xu-ly`, docs/04 QT-VR1, task T2.22; cùng giá trị duy nhất trong Valid Redirect URIs của
client `citizen-portal`, không ký tự đại diện). Giá trị cũ `/auth/callback` phải bị từ chối (400, smoke-v2 mục 6). Mục 7 (T2.17) gửi `X-Forwarded-For`,
`X-Real-IP`, `Forwarded` giả qua hai gateway và thẳng vào Keycloak, kiểm Keycloak ghi IP máy chủ gọi vào (cầu nối
mạng mặc định của dự án), không ghi IP giả hay IP container gateway.

Giới hạn đăng nhập cán bộ (T2.20, `docs/04` mục 1.7, đề xuất; `infra/gateway/README.md`): chỉ
`POST login-actions/authenticate` và `POST login-actions/reset-credentials` của realm cán bộ đếm vào
`GATEWAY_RL_OFFICER_LOGIN_PER_15MIN` (60 mỗi 15 phút mỗi IP). Mỗi lượt đăng nhập cán bộ mới của `smoke-v2` (mật
khẩu rồi đăng ký TOTP) tính 1; `smoke-v2` đăng nhập hai cán bộ tạm (mục 3, mục 6c) và gửi một lần sai (mục 7).

Mục 6b (T2.18, V2 G6, L2, L3; T2.21 G-SEED): tạo hồ sơ trên dev seed nguyên bản qua gateway công khai. Dev seed
ghi `national_id_hash` của chủ sử dụng giả lập (`GL-000002`, `GL-000003`) bằng đúng công thức của identity-service
(SHA-256 của số định danh giả `999000000001` nối `GDDD_NATIONAL_ID_PEPPER`; dịch vụ `dev-seed` truyền muối vào psql,
không ghi trong tệp SQL). Sau khi công dân giả lập `vneid-gl-0001` đăng nhập, `smoke-v2` không sửa CSDL: kiểm băm
của chủ sử dụng giả lập trùng `identity.citizen.national_id_hash`, gọi `GET /me/parcels` và kiểm land-parcel-service
tự gắn `parcel_owner.citizen_id` theo `docs/04` QT-P1a (thấy cả hai thửa), rồi gọi `GET /document-types` (không token), `POST /cases` (mã `CT-GL-901-xxx`), `PATCH /cases/{id}`
(giá tham chiếu từ kỳ bảng giá giả lập), `POST /cases/{id}/documents` dạng multipart (201 từ document-service)
và cuối cùng huỷ hồ sơ. Kiểm tuyến gateway so với OpenAPI: `make gateway-route-test`.

Mục 6c, 6d (T2.20, V2 lần 2 L4, G13; hợp đồng T2.C11, docs/04 mục 3.6a): ký từ xa qua `ca-mock`.
- 6d: bốn dòng `document.signer_certificate_binding` của dev seed (cán bộ giả lập `gia-lap-can-bo-gl-01`, `-gl-02`,
  `-gh-03`, `-gl-04`, tài khoản ký `officer-gl-01..04`) phải trùng số sê-ri, tổ chức cấp, chủ thể, hiệu lực của chứng thư ở
  `ca-mock` (`GET /ca/v1/signers/{ref}`, gọi trong mạng Compose bằng ảnh `trust-init`).
- 6c: trên thửa `GL-000003`, công dân tạo hồ sơ, `PATCH` giá khai cùng bên nhận chuyển nhượng (`parties`: vai
  `transferee`, công dân giả lập `999000000002`; hồ sơ `transfer` phải đủ cặp `transferor`, `transferee`, thiếu thì
  `422 CASE_PARTY_ROLE_MISSING`, docs/04 QT-C15a), tải đủ giấy tờ bắt buộc, `POST /api/v1/signing-requests`
  (ca-mock tự xác nhận sau `CA_MOCK_SIGN_CONFIRM_DELAY`), thăm dò, `POST /cases/{id}/submit` với chữ ký; cán bộ
  GL 01 của dev seed (không có tài khoản Keycloak cài sẵn, AC-069: `smoke-v2` gắn tạm `external_id` với một tài khoản
  Keycloak tạm rồi trả lại) tiếp nhận, nhận xử lý (`verification/claim`), `POST /api/v1/admin/signing-requests`,
  thăm dò, `approve` với chữ ký; kiểm `case_state_history.signature_id`, chờ mã xác minh của quyết định rồi tra qua
  gateway công khai (G13: mục kiểm ĐẠT hoặc LỖI). `document-service` chưa có đường ký thì mục ký báo CHƯA CÓ và
  tự chuyển ĐẠT khi có. Hồ sơ công bố không thu hồi được nên mỗi stack chỉ chạy trọn luồng một lần; lần sau báo
  CHƯA CÓ cho luồng và vẫn tra mã thật của hồ sơ đã công bố. Lần chạy trước dừng sau bước gửi (hồ sơ còn
  `submitted`) thì lần sau chạy tiếp phía cán bộ trên chính hồ sơ đó; hồ sơ dở ở trạng thái khác thì báo CHƯA CÓ.
  Cán bộ gọi `GET /admin/me` trước (mở phiên ở identity-service, như cổng quản trị), rồi mới tiếp nhận.
  T2.22 (docs/04 QT-AC10a, V2 lần 3 L10): khi hồ sơ ở `verifying`, cán bộ gửi `reject` với mẫu `supplement_expired`
  và chữ ký giữ chỗ (không ký thật, để service còn hành vi cũ không từ chối nhầm hồ sơ của luồng), mong
  `422 CASE_REJECT_REASON_REQUIRED`, `details` `reject_reason_code`/`inactive`, hồ sơ giữ `verifying`; `GET
  /admin/reject-reasons` không liệt kê mẫu đó; CSDL `reject_reason.is_active = false` (transaction V007).
- 6e (T2.22, docs/04 QT-SIG6 nhánh công dân, V2 lần 3 G-SEC1): hồ sơ nháp trên `GL-000004` (thửa riêng của dev seed:
  service hành vi cũ nhận chữ ký thì hồ sơ thành `submitted`, công dân không huỷ được) đủ điều kiện nộp trừ chữ
  ký; chữ ký lấy thẳng ở `ca-mock` trên mã băm JCS (RFC 8785, SHA-256) của đối tượng nộp: (a) `POST /ca/v1/signatures`
  bằng `officer-gl-01` (chứng thư có dòng gắn `active`) → nộp phải `403 AUTH_SIGNATURE_INVALID`, `signer_mismatch`;
  (b) `POST /ca/v1/sign-requests` kèm `X-Mock-Scenario: citizen_no_national_id` (chứng thư công dân không mang số định
  danh) → `403 AUTH_SIGNATURE_INVALID`, `signer_identity_unverifiable`. Hồ sơ huỷ ở bước dọn.
- Ca nào phụ thuộc `transaction-service`, `document-service` chưa sửa theo hợp đồng T2.C12 (hành vi cũ) thì báo
  CHƯA CÓ kèm kết quả thật và tự chuyển ĐẠT khi có; hành vi sai không chấp nhận được (hồ sơ bị từ chối bằng lý do
  ngừng dùng) là LỖI.

Gắn chứng thư cán bộ của dev seed (T2.20): chèn thẳng bằng siêu người dùng (chính sách hàng chỉ cho `system_admin`
khai); người khai là tác nhân dev seed giả lập `00000000-0000-4000-8000-0000000b0000`, không phải tài khoản. Không còn
cấu hình `Signatures:SignerBindings` (QT-SIG6); Compose đặt rõ `Signatures__RemoteSigningProviderCode=ca_mock` (khớp
`provider_code` của dòng gắn) và `Signatures__SigningRequestTtl`, `__SigningRequestPollAfterSeconds`,
`__SigningRequestSweepInterval` bằng mặc định của `appsettings.json` (đề xuất, `CẦN CHỐT: CC-194`). `ca-mock` cấp chứng thư cán bộ với số sê-ri `7a0001..7a0003` và hiệu
lực cố định 2026-01-01 đến 2031-01-01 (giả lập) nên dòng gắn vẫn khớp khi cây chứng thư sinh lại; tổ chức cấp, chủ
thể ghi dạng RFC 4514 (`CN=...,O=...,C=VN`, không khoảng trắng sau dấu phẩy) như Go in ra.

Dữ liệu giả lập cho luồng này (`gia-lap/du-lieu-gia-lap.sql`, T2.18): mã viết tắt `GL`, `GH` của hai đơn vị giả
lập đang hiệu lực; tờ bản đồ `901` (mã hồ sơ cần số tối đa 3 chữ số, `CẦN CHỐT: T2.6-MAP-SHEET-FORMAT`); giấy
chứng nhận và chủ sử dụng giả lập của `GL-000002`; một kỳ bảng giá giả lập (vùng `GL-Z01`, ODT vị trí 1, hệ số K
1,0000). Vùng giá của thửa khai ở `Pricing__ZoneDeclarations__Items__0__*` của `pricing-service`
(`CẦN CHỐT: CC-104`). `admin_unit` không sửa được sau khi nạp (CC-107): volume nạp trước T2.18 phải xoá
(`make down-v2` hoặc `make db-reset`) mới có mã viết tắt.

Nhật ký ứng dụng của service .NET ra stdout dạng JSON một dòng mỗi bản ghi, đã che dữ liệu cá nhân và token
(`libs/dotnet/Gddd.Observability`, T2.18): `docker compose logs <service>`. Tắt bằng
`Gddd__Observability__UseConsoleExporter=false`.

Mạng `keycloak-edge` (T2.17, `internal`): chỉ `keycloak`, `gateway-public`, `gateway-admin`; đường duy nhất mà
Keycloak tin `X-Forwarded-For` (`infra/keycloak/README.md`, mục "IP người dùng sau gateway").

Ảnh do Compose dựng đặt tên `registry.fourier.group/geo/<servicename>:dev<tag>` (thẻ đổi được bằng
`GEO_IMAGE_TAG`, mặc định `dev1` — ví dụ `registry.fourier.group/geo/identity-service:dev1`). Đẩy lên
registry bằng `docker compose -f infra/compose/docker-compose.yml --env-file .env.example push <service…>` sau khi
`docker login registry.fourier.group` (hoặc `make up`/`make up-v2` để dựng ảnh trước). Ảnh `reporting-dbt` của
lớp phủ `infra/etl/docker-compose.etl.yml` cũng theo quy ước này.

Triển khai một lệnh: `./deploy_dev.sh` ở gốc kho — hỏi tên dự án Compose, thẻ ảnh `dev<tag>`, đăng nhập
`registry.fourier.group`, kéo ảnh, bật/tắt lớp ETL, kiểm khói; đọc `.env.dev` (gitignore) đè `.env.example`.

Hồ sơ Compose `v2` (`make up` không dựng nhóm này). Service build từ Dockerfile của chính nó (ngữ cảnh
gốc kho), không lộ cổng máy chủ: gọi qua `gateway-public`, `gateway-admin` (tên dịch vụ trùng node
upstream trong `infra/gateway/apisix`). Cấu hình theo `appsettings.json` của từng service; giá trị bí mật
(chuỗi kết nối `SVC_*_PG_CONNECTION`, bí mật client Keycloak, khoá MinIO, `GDDD_*`) lấy từ biến môi
trường của container bằng `export` trong entrypoint, không ghi trong `docker-compose.yml`.

| Dịch vụ | Dựng từ | Healthcheck |
|---|---|---|
| `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `document-service` | `services/<tên>/Dockerfile` | `/healthz` cổng 8080 (bash `/dev/tcp`) |
| `blockchain-service`, `notification-service`, `integration-gateway` | `services-go/<tên>/Dockerfile` | `<tên> -healthcheck` |
| `ca-mock`, `tsa-mock`, `treasury-mock` (T2.15), `sms-mock`, `zalo-mock` | `infra/mocks/<tên>` | `<tên> -healthcheck` |
| `mailpit` (hộp thư SMTP máy dev, `CẦN CHỐT: T2.4-EMAIL-RELAY`) | `axllent/mailpit:v1.27.4` | `mailpit readyz` |
| `trust-init` (chạy một lần) | `curlimages/curl:8.11.1` | thoát 0 sau khi chép gốc CA, gốc TSA, chứng thư ký TSA vào volume `trust-bundle` |

Service .NET: bí mật lấy từ biến môi trường của container bằng `export` trong entrypoint. Service Go (ảnh
distroless, không shell): `GDDD_*` đặt ở `environment`, bí mật nội suy từ `.env.example`/`.env` — Makefile
luôn truyền `--env-file .env.example` (và `.env` nếu có); gọi `docker compose` tay thì thêm cờ này. Cổng gRPC
nội bộ của mọi service là 8081. `iss` của token là URL realm qua gateway (`KC_*_FRONTEND_URL`), JWKS lấy qua
`keycloak:8080`.

Dữ liệu dev cho Mốc 3 (T3.13, V3 L1, G-03, G-06, G-07, G-08; mọi giá trị là GIẢ LẬP):
- `transaction-service` có `Finance__HoldingAccount`, `Finance__RevenueAccount`, `Finance__OnlineOrderLifetime` (từ
  `TREASURY_HOLDING_ACCOUNT`, `TREASURY_REVENUE_ACCOUNT`, `TRANSACTION_ONLINE_ORDER_LIFETIME` của `.env.example`);
  `treasury-mock` mở sẵn hai tài khoản cùng số (`TREASURY_MOCK_PRESET_ACCOUNTS`). `CẦN CHỐT: CC-15`,
  `T3.2-ORDER-EXPIRY`.
- Dev seed có bảy thửa GL-000001..GL-000007; mọi thửa khai vùng giá giả lập `GL-Z01` vị trí 1
  (`Pricing__ZoneDeclarations`), có dòng giá ODT và CLN giả lập. Bốn cán bộ giả lập được giao đủ năm hình thức;
  `gia-lap-can-bo-gl-04` là lãnh đạo đơn vị phạm vi toàn thành phố, thấy dòng đối soát Kho bạc lệch không gắn hồ sơ
  (`CẦN CHỐT: T3.13-RECON-OWNER`).
- Dev seed đặt ngưỡng duyệt hai cấp GIẢ LẬP `two_level_approval_vnd = 5.000.000.000` đồng khi khoá còn JSON null
  (T4.40; giá trị lớn hơn giá hồ sơ smoke 1 tỷ để `smoke-v2` duyệt thường). Đây **không phải** ngưỡng chính thức:
  ngưỡng thật là cấu hình của bản triển khai (`docs/04` QT-S10), không có trong mã hay lược đồ. Chạy lại seed không
  đổi giá trị và không thêm dòng `system_setting_history`; bản triển khai đã đặt ngưỡng khác thì không bị ghi đè.
- Bước 7: iLIS giả lập cấp Giấy chứng nhận mới bằng `POST http://localhost:${ILIS_MOCK_HOST_PORT}/mock/certificates`
  rồi báo `integration-gateway` qua webhook iLIS (xem `infra/mocks/ilis/README.md`).

`ca-mock`, `tsa-mock` sinh khoá lần đầu rồi giữ trong volume `ca-mock-data`, `tsa-mock-data` (T2.15): khởi động
lại giả lập không đổi gốc tin cậy, `trust-init` không lệch. Xoá volume (`make down-v2`) thì khoá sinh lại cùng
`trust-bundle`; `ca-mock` cũng sinh lại khi `CA_MOCK_PUBLIC_URL` đổi hoặc chứng thư hợp lệ hết hạn (nhật ký ghi
"sinh cây chứng thư mới"), khi đó chạy lại `make up-v2` (chạy lại `trust-init`) rồi khởi động lại
`document-service`, `blockchain-service`.

`reporting-service` (T4.1) đọc kho báo cáo ClickHouse (database `reporting`, `reporting-init` tạo database rỗng)
và ghi tệp kết xuất (bucket `report-exports`), Data Lake (bucket `data-lake`) vào MinIO; service tự tạo hai bucket.
Chưa chạy ETL thì API báo cáo trả 502 `INTEGRATION_UNAVAILABLE` (chưa có lần tổng hợp nào), không trả số giả.
`up-v2` chạy `reporting-init` cùng đợt với `trust-init`, trước chín service (T4.25, V4 lần 1 L1: service dựng với
`--no-deps` nên `depends_on` không chờ init). Healthcheck của `reporting-service` gọi `/readyz` (PostgreSQL, database
ClickHouse `reporting`, bucket kết xuất), nên thiếu database thì `up --wait` báo lỗi thay vì đánh dấu `healthy`.
Dev seed có một lịch báo cáo định kỳ GIẢ LẬP `gia_lap_bao_cao_thang` (T4.25, V4 G-03): hợp đồng chưa có đường tạo
lịch, danh sách báo cáo thật `CẦN CHỐT` (docs/03 mục 10.21); tác vụ nền mở kỳ tháng vừa kết thúc cho lịch này.

Mẫu thông báo khởi tạo (T4.25, V4 lần 1 G-02): bước cuối của `up-v2` là `make seed-templates-dev`
(`scripts/nap-mau-thong-bao.py`). Chỉ cho cụm máy phát triển: script dừng nếu `notification-service` không ở
`GDDD_ENV=dev`. Hai bước theo `services-go/notification/README.md`, giữ luật hai người (QT-TP2):
1. `notification-service -seed-templates -seed-drafted-by <GL 02>` (container dùng một lần cùng ảnh): bản nháp v1
   của các mẫu khởi tạo, người soạn là cán bộ dev seed GL 02 (DỮ LIỆU GIẢ LẬP);
2. cán bộ dev seed GL 04 (`unit_leader`, có `template.publish`, khác người soạn) phát hành từng bản nháp do GL 02
   soạn qua `POST /api/v1/admin/templates/{code}/drafts/{draft_id}/publish` của gateway quản trị; service ghi
   nhật ký kiểm toán như mọi lần phát hành. Như `smoke-v2`, GL 04 được gắn tạm với tài khoản Keycloak tạm rồi trả
   lại `external_id` giữ chỗ và xoá tài khoản.
Staging, prod không dùng bước này: lãnh đạo đọc và phát hành từng mẫu trên màn A-15. Chạy lại không đổi gì.
Đường CDC đầy đủ (Debezium, dbt) chạy bằng lớp phủ `infra/etl/docker-compose.etl.yml`, xem `infra/etl/README.md`.

Kiểm khói: mọi dịch vụ healthy; `/readyz` của service có điểm này; lấy token cán bộ thật (tài khoản tạm
trong realm `officers`, đăng nhập mật khẩu + đăng ký TOTP qua `gateway-admin`, đổi code + PKCE); thêm
bản ghi `identity.officer` GIẢ LẬP có `external_id` = `sub`; `/api/v1/admin/me` 401 khi không token, 200
khi có; `/api/v1/admin/sync-errors` tới `integration-gateway` (403 khi chưa có `parcel.sync.resolve`); gán vai trò `system_admin` thì `/api/v1/admin/cases` trả 403 (`AC-010`); tra
`/api/v1/verification-codes/{mã}` qua `gateway-public` (400 sai định dạng, 200 `is_valid = false` khi không có; tra ra mã thật chưa
được vì `blockchain-service` chưa có nguồn mã, `CẦN CHỐT: CC-103`). Cuối lần chạy xoá tài khoản và bản ghi tạm.

## Tài khoản cơ sở dữ liệu

Chín tài khoản `svc_*` do `db/common/migrations/V002__roles.sql` tạo với `PASSWORD NULL`.
`scripts/db-accounts.sh` (chạy trong `db-init`, mọi lần) đặt mật khẩu từ `SVC_<TÊN>_PG_PASSWORD`
bằng chuỗi SCRAM băm phía máy khách (`scripts/pg-scram.pl`), như `db/README.md` yêu cầu. Chuỗi kết
nối mẫu: `SVC_<TÊN>_PG_CONNECTION` (Npgsql) và `SVC_<TÊN>_PG_URL` (pgx) trong `.env.example`.
Kết nối không đặt biến phiên `app.*` thì chính sách hàng không cho thấy dòng nào.

## Lược đồ

`db-init` mount `db/` chỉ đọc, chạy `db/nap-thu.sh` theo `db/thu-tu-nap.txt`. Chạy lại an toàn:
đủ mười schema thì bỏ qua; nạp dở thì dừng và yêu cầu `make db-reset`.

## CDC

`db/common/migrations/V003__cdc.sql` (chạy trong `db-init`) tạo publication `gddd_cdc_publication`
và vai trò `gddd_cdc` cho Debezium. `postgres` chạy với `wal_level=logical` (tham số `command` trong
`docker-compose.yml`) để publication dùng được ngay khi thêm Debezium. Volume tạo trước T1.9b vẫn
dùng được: tham số đọc lúc khởi động, `make down && make up` là đủ. Debezium (T4.1) ở lớp phủ
`infra/etl/docker-compose.etl.yml`, hồ sơ `etl`: `cdc-login` mở đăng nhập `gddd_cdc` bằng mật khẩu từ biến môi
trường, `debezium-init` đăng ký connector; tệp Compose này không bật Debezium.

## Sự kiện

`kafka/topics.txt` và `rabbitmq/definitions.json` là tệp **sinh** từ `contracts/events/catalog.yaml`
và `contracts/events/rabbitmq.yaml` bằng `scripts/sinh-cau-hinh-su-kien.py`. Hợp đồng đổi thì chạy
`make gen-events`; `make gen-events-check` báo lệch.

- Topic: mỗi `kafka_topic` của catalog, cộng một topic dead letter `gddd.domain.dlt.<service>` cho
  mỗi service tiêu thụ (`dead_letter_topic_pattern`). Kafka tắt tự tạo topic.
- Số phân vùng, hệ số nhân bản, thời gian giữ: `CẦN CHỐT: EV-02`. Máy phát triển dùng
  `KAFKA_TOPIC_PARTITIONS` (mặc định 1), hệ số nhân bản 1.
- RabbitMQ: exchange `gddd.tasks` (direct), `gddd.dlx` (topic); queue quorum `x-delivery-limit = 5`,
  dead letter sang `gddd.dlx`; `gddd.tasks.dlq` nhận mọi khoá từ `gddd.dlx`.

## Giả lập iLIS

Xem `infra/mocks/ilis/README.md`. Thử nhanh:

```bash
curl -s -H "Authorization: Bearer $ILIS_MOCK_TOKEN" localhost:15490/ilis/v1/parcels/ILIS-GL-000001
curl -s -i -H "Authorization: Bearer $ILIS_MOCK_TOKEN" -H 'X-Mock-Scenario: http_503' \
  localhost:15490/ilis/v1/parcels/ILIS-GL-000001
```

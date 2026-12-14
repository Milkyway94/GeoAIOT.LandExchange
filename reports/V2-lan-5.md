# Nghiệm thu V2 lần 5 — Mốc 2, đợt 2c (docs/13 mục 13.8)

- Người nghiệm thu: subagent `verifier`. Không sửa mã, tài liệu, hợp đồng, cấu hình; không commit.
- Nhánh `moc-2`, HEAD `9dd9796` (merge m2/T2.13i). Hợp nhất từ lần 4: T2.13f, T2.23, T2.13g, T2.C13, T2.13h, T2.6h, T2.24, T2.13i.
- Dự án Compose `v2r5`, `.env.example` nguyên bản, dev seed nguyên bản, không tạo `.env`, không gắn tay tệp cấu hình nào. Ký thật qua `infra/mocks/ca`.
- Không proxy, không MSW, không `page.evaluate` gọi API, không SQL sửa dữ liệu nghiệp vụ. Dữ liệu verifier tự thêm: hai dòng lỗi đồng bộ cho QD-V1-01, tài khoản Keycloak tạm (như smoke-v2, AC-069), một `identity.officer` giả lập vai trò `system_admin`, gắn tạm `external_id` của cán bộ dev seed GL 01 (đã trả lại).
- Ảnh: `reports/screens/V2-lan-5/` (33 ảnh, web thật có dữ liệu).
- Máy khởi động lại hai lần giữa chừng; mọi bước sau lần khởi động lại thứ hai chạy lại từ đầu trên stack dựng mới.

## Kết luận: **ĐẠT**

- L11 (web không gọi được gateway) đã đóng: gateway là ingress cùng nguồn; toàn bộ luồng nộp → tiếp nhận → nhận xử lý → kết luận thủ công Điều 55 → duyệt ký thật → công bố chạy **trên trình duyệt thật** qua `http://localhost:15485` và `http://localhost:15486`, không đường vòng.
- L12 (smoke-v2 token quản trị hết hạn) đã đóng: hai lần `make smoke-v2` liền đều 0 lỗi.
- Tám tiêu chí đạt; không còn vi phạm luật cứng nào; các ca an ninh đạt.
- Còn một số ghi nhận không chặn (mục G), chủ yếu là màn hình hiển thị mã thô thay vì tên và các endpoint thuộc mốc sau.

| # | Tiêu chí | Kết quả |
|---|---|---|
| 1 | Luồng đầu-cuối qua gateway, ký thật | **Đạt** — API (smoke ×2, 0 lỗi) và web thật (CT-GL-901-006) |
| 2 | Không tắt được ghi mốc; TSA dừng/khôi phục | **Đạt** (CT-GL-901-007) |
| 3 | Tra mã xác minh thật qua gateway và web | **Đạt** |
| 4 | system_admin không đọc hồ sơ (API + RLS, gồm bảng ký) | **Đạt** |
| 5 | QD-V1-01 | **Đạt** |
| 6 | Build/test, hợp đồng, CSDL 166 ERROR, make target | **Đạt** (hai lần đỏ do môi trường, chạy lại đạt: Ryuk của Testcontainers sau khởi động lại máy; 429 giới hạn tần suất khi route-test chạy ngay sau smoke) |
| 7 | Mười hai ràng buộc cứng | **Đạt** |
| 8 | Màn hình web thật so artboard | Chụp đủ; lệch liệt kê ở mục "So màn hình" và G |

## Build, test, hợp đồng (chạy tuần tự trước khi dựng stack)

### .NET (`dotnet build -c Release --no-incremental` rồi `dotnet test -c Release --no-build`)

Cả sáu bộ `0 Warning(s) 0 Error(s)`.

| Dự án | Kết quả test |
|---|---|
| libs/dotnet | Time 9, Contracts.Grpc 3, Errors 74, Signing 92, Observability 21, DataScope 43, Outbox 40 — `Failed: 0` |
| identity | Unit 59, Integration 71 — `Failed: 0` |
| land-parcel | Unit 162, Integration 67 — `Failed: 0` |
| transaction | Unit 347, Integration 113 — `Failed: 0` |
| pricing | Unit 52, Integration 56 — `Failed: 0` |
| document | Unit 242 `Failed: 0`; Integration lần 1 `Failed! - Failed: 118, Passed: 5, Total: 123` (lỗi môi trường, xem dưới); chạy lại `Passed! - Failed: 0, Passed: 123` |

Lần 1 của Document.Integration: mọi test hỏng ở fixture với
`System.InvalidOperationException : Could not find resource 'DockerContainer'` tại
`DotNet.Testcontainers.Containers.ResourceReaper.GetAndStartNewAsync` ← `Gddd.Testing.PostgresDatabase.InitializeAsync()`
(`libs/dotnet/tests/Shared/PostgresDatabase.cs:27`): container Ryuk của Testcontainers không sẵn sàng (máy vừa khởi động lại). Không phải lỗi sản phẩm; lần chạy lại ngay sau đó đạt 123/123.

### Go (build, vet, `vet -tags integration`, `gofmt -l`, `test -race`, `test -race -tags integration`)

```
libs/go build=0 vet=0 vet-integration=0 gofmt_files=0 test=0 ok=12 FAIL=0 | integration=0 ok=12 FAIL=0
services-go/blockchain ... test=0 ok=16 FAIL=0 | integration=0 ok=17 FAIL=0
services-go/notification ... test=0 ok=10 FAIL=0 | integration=0 ok=11 FAIL=0
services-go/integration-gateway ... test=0 ok=15 FAIL=0 | integration=0 ok=16 FAIL=0
infra/mocks/{ca,ilis,sms,treasury,tsa,vneid,zalo} build=0 vet=0 gofmt_files=0 test=0 ok=1 FAIL=0
```

### Web (`web/`)

`gen:api` exit 0 (không đổi tệp: `git status --short` rỗng); `lint` exit 0 ("✔ No ESLint warnings or errors"); `typecheck` exit 0; `test` exit 0 (`Test Files 23 passed (23)`, `Tests 406 passed (406)`); `build:admin` exit 0; `build:citizen` exit 0 (cấu hình mặc định).

### Hợp đồng

| Lệnh | Kết quả |
|---|---|
| `kiem-tra-ten.py` | exit 0, `TONG SO DINH DANH CON LECH: 0` |
| `kiem-tra-doi-chieu.py` | exit 0, `Tong: 235 duong dan o openapi.yaml`, `TONG SO CHO CON LECH: 0` |
| `contracts/events/kiem-tra-su-kien.py` | exit 0, `SẠCH` |
| `contracts/proto/kiem-tra-enum.py` | exit 0, `Enum Postgres trong db/: 86`, `enum proto da doi chieu: 28`, `DAT ... khong co district; khong co co bo qua ghi moc` |
| `kiem-tra-ghi-moc-tuc-thoi.py` | exit 0, `KET QUA: SACH` |
| `kiem-tra-openapi.py` | `TONG 235 duong dan, 258 thao tac`, `[SACH] contracts/openapi hop le, ban gop khop, dinh tuyen khop bang 1.9` |
| `buf lint` | exit 0 |
| `buf breaking` so với `main` và với `d0c58fc` (HEAD lần 4) | exit 0 cả hai |
| `make gen-events-check` | "Cấu hình sự kiện khớp hợp đồng." |
| `libs/go/scripts/gen-proto.sh --check` | "gen/proto khớp contracts/proto." |
| Sinh lại `gop-schema.sh`, `gop-openapi.py` | `git status --short` rỗng |
| docs/12 tổng 194 (T2.C13) | Đếm mã ở đầu dòng bảng: 194 mã `CC-` khác nhau, khớp |

### CSDL trống (`postgis/postgis:16-3.4`)

`Đã nạp 53 tệp migration, không lỗi.`; `specs/kiem-thu-rang-buoc.sql` cho **166** dòng `ERROR`, khớp kỳ vọng 166 (`specs/kiem-thu-rang-buoc.md`).

## Stack và make target

- `make up-v2 COMPOSE_PROJECT=v2r5 WAIT_TIMEOUT=1500`: exit 0, 179 giây (dựng lại từ đầu sau lần khởi động lại máy; `make down-v2` và xoá container `v2r5-*` dở trước đó).
- `make smoke-v2 COMPOSE_PROJECT=v2r5`, hai lần liền:
  - lần 1 exit 0, 29 giây: `Kết quả: 107 đạt, 0 lỗi, 1 chưa có` (chưa có: reporting-service);
  - lần 2 exit 0, 15 giây: `Kết quả: 85 đạt, 0 lỗi, 2 chưa có` (thêm: "luồng ký trên GL-000003 — thửa đã có hồ sơ công bố … từ lần chạy trước trên stack này", đúng thiết kế của smoke). L12 đã đóng.
  - Trích: `[ĐẠT] công dân nộp bằng chữ ký cán bộ: 403 AUTH_SIGNATURE_INVALID, signer_mismatch (QT-SIG6 bước a)`; `[ĐẠT] công dân ký bằng chứng thư không số định danh: 403 AUTH_SIGNATURE_INVALID, signer_identity_unverifiable (QT-SIG6 bước c)`; `[ĐẠT] POST /api/v1/admin/cases/{id}/approve với chữ ký ca-mock: 200, published` (CT-GL-901-003); `[ĐẠT] tra ra một mã xác minh thật qua gateway công khai: is_valid = true, case_decision, confirmed`; `[ĐẠT] system_admin: GET /api/v1/admin/cases bị từ chối 403`.
- `make gateway-route-test`: lần 1 exit 2 `489 đạt, 1 lỗi, 26 chưa có` — lỗi duy nhất `GET /auth/vneid/authorize-url → HTTP 429 (giới hạn tần suất)` vì chạy ngay sau hai lượt smoke (`GATEWAY_RL_VNEID_PER_MIN=10`), không phải lỗi sản phẩm; chạy lại sau 70 giây exit 0 `490 đạt, 0 lỗi, 26 chưa có`, cả 26 chưa có là reporting (`grep "CHƯA CÓ" | grep -vc reporting` → 0).
- `make gateway-test`: exit 0, `KẾT QUẢ: tất cả ĐẠT`.
- `make keycloak-test`: exit 0, `Kết quả: 91/91 đạt`.
- `make web-smoke`: exit 0, `Kết quả: 30 đạt, 0 lỗi`.

## Luồng web thật (Chromium, Playwright 1.55.1 trong `web/node_modules`)

Chromium mở thẳng hai gateway: công dân `http://localhost:15485`, quản trị `http://localhost:15486`. Không proxy, không MSW, không `page.evaluate` gọi API, không tệp cấu hình gắn tay. Chỉ bấm, gõ, chọn tệp như người dùng. Kịch bản ca-mock đổi bằng `PUT /ca/v1/scenario` của chính giả lập (điều khiển giả lập, không chạm sản phẩm).

### Công dân nộp hồ sơ ở C-09 (thửa GL-000002 của dev seed, công dân giả lập `vneid-gl-0001`)

```
trước đăng nhập: http://localhost:15485/dang-nhap?quay_lai=%2Fho-so%2Ftao%3Fthua%3DGL-000002
trang VNeID giả lập: http://localhost:15491/authorize?...
[api] POST http://localhost:15485/api/v1/auth/vneid/callback → 200
đăng nhập công dân xong: http://localhost:15485/hoan-thien-ho-so?quay_lai=%2Fho-so%2Ftao%3Fthua%3DGL-000002
[api] POST http://localhost:15485/api/v1/me/onboarding → 200          (C-03: số điện thoại giả lập 0900000001, hai đồng ý bắt buộc)
sau hoàn thiện thông tin: http://localhost:15485/ho-so/tao?thua=GL-000002
[api] POST http://localhost:15485/api/v1/cases → 201                  (CT-GL-901-006)
[api] PATCH .../cases/01a27298-… → 200 ; POST .../precheck → 200
[api] POST .../documents → 201 (4 lần, đủ giấy tờ bắt buộc)
ca-mock scenario: {"scenario":"citizen_no_national_id"}
[api] POST http://localhost:15485/api/v1/signing-requests → 201
[poll] signing-request status=rejected status_reason=signer_identity_unverifiable
  → web hiện: "Chưa ký được Chứng thư số đã dùng để ký không mang số định danh cá nhân, nên hệ thống không xác định được chứng thư này là của bạn. Hãy ký lại bằng chứng thư số cá nhân có số định danh (số căn cước) của chính bạn, hoặc nộp hồ sơ tại quầy của chi nhánh Văn phòng Đăng ký đất đai nơi có đất. Dữ liệu đã nhập được giữ nguyên." Nút "Ký lại và gửi".
ca-mock scenario: {"scenario":"normal"}
[api] POST http://localhost:15485/api/v1/signing-requests → 201
[poll] signing-request status=signed status_reason=null
[api] POST .../cases/01a27298-…/submit → 200
== kết quả: "Đã gửi hồ sơ CT-GL-901-006 Thời điểm gửi 14/12/2026 10:29 … Hạn xử lý bước hiện tại 15/12/2026"
```

- Đích quay lại sau đăng nhập (QT-VR3) giữ đúng `/ho-so/tao?thua=GL-000002` qua bước C-03.
- G-SR-UNVERIFIABLE của lần 4 đã đóng: chứng thư không số định danh qua đường web (yêu cầu ký → thăm dò) cho `status_reason=signer_identity_unverifiable` và câu hướng dẫn riêng.
- Lỗi phụ trên trang (đã biết): `GET /cases/{id}/fee-estimate → 404` (G-FEE, phí thuộc T3.2 Mốc 3), `GET /market-prices → 503` (reporting-service Mốc 4). Khối "Phí và thuế tạm tính" hiện "Không tải được … Không tìm thấy đối tượng".
- Ảnh: `c05-dang-nhap-tu-trang-can-phien`, `c03-hoan-thien-thong-tin`, `c09-buoc-1-chon-thua-hinh-thuc`, `c09-buoc-2-gia-dieu-kien`, `c09-buoc-3-giay-to`, `c09-buoc-4-kiem-tra-phi`, `c09-buoc-5-truoc-ky`, `c09-buoc-5-chung-thu-khong-so-dinh-danh`, `c09-buoc-5-cho-ky`, `c09-buoc-5-da-gui`. (`c09-loi.png` là lượt đầu script chưa xử lý bước C-03, không phải lỗi sản phẩm.)

### Cán bộ ở cổng quản trị `http://localhost:15486/admin`

Chuẩn bị dữ liệu (không phải đường vòng sản phẩm, như smoke-v2 làm, AC-069): tạo tài khoản Keycloak tạm `v2r5-gl01-d07b4fe2` trong realm `officers` bằng API quản trị Keycloak, gán vai trò `verification_officer`, đặt `identity.officer.external_id` của cán bộ dev seed GL 01 (`…0b0001`, vai trò `receiving_officer`, `verification_officer`, phạm vi GL00001) bằng `sub` của tài khoản đó. Đăng nhập, đăng ký TOTP đều làm trên trình duyệt.

```
[api] GET http://localhost:15486/api/v1/admin/me → 401                       (/admin chưa đăng nhập, ảnh a00-admin-chua-dang-nhap)
trang Keycloak: http://localhost:15486/realms/officers/protocol/openid-connect/auth?client_id=officer-port…
  (mật khẩu → buộc đăng ký TOTP, ảnh a00-keycloak-dang-ky-totp)
đăng nhập cán bộ xong: http://localhost:15486/admin
A-02 → bấm CT-GL-901-006 → A-03 http://localhost:15486/admin/ho-so/CT-GL-901-006 "Đã gửi, chờ tiếp nhận", nút Tiếp nhận hồ sơ: 1
[receive] If-Match=3 Idempotency-Key=có → 200                               (QT-RC1: web gửi khoá)
"Đã tiếp nhận hồ sơ CT-GL-901-006"
[api] POST .../verification/claim → 200                                      (A-04 "Nhận hồ sơ để xác thực")
nút duyệt bật trước kết luận: false   ("Còn 2 khoản Điều 55 chờ kết luận thủ công")
thiếu căn cứ: "Ghi căn cứ đã tra cứu (văn bản, nguồn, thời điểm), tối thiểu 5 ký tự." (chặn ở client)
[PATCH no_dispute] If-Match=5 → 200 ETag="6"
[PATCH no_seizure] If-Match=6 → 200 ETag="7"
PATCH verification statuses: [200,200] số 409: 0                             (hai khoản liên tiếp, không tải lại trang)
nút duyệt bật sau kết luận: true
UI-11 "Duyệt hồ sơ CT-GL-901-006 … Ký số và duyệt hồ sơ"
[api] POST http://localhost:15486/api/v1/admin/signing-requests → 201       (ca-mock, tài khoản officer-gl-01)
[approve] If-Match=7 → 200
A-03 sau duyệt: "CT-GL-901-006 Đang công bố tin … 4 Đăng sàn — đang xử lý"
Đăng xuất:
[logout] GET  /api/v1/admin/me/sessions → 200
[logout] POST /api/v1/admin/me/sessions/0f1c1058-…/revoke → 200
[logout] GET  /realms/officers/protocol/openid-connect/logout?client_id=officer-portal&post_logout_redirect_uri=http%3A%2F%2Flocalhost%3A15486%2Fadmin&i… → 302
sau đăng xuất URL: http://localhost:15486/admin  "Cần đăng nhập bằng tài khoản cán bộ … Đăng nhập cổng quản trị"
mở lại /admin/ho-so/CT-GL-901-006 sau đăng xuất: "Cần đăng nhập bằng tài khoản cán bộ"; GET /admin/me → 401
```

Kiểm khoản 5 (kiểm bổ sung): CSDL quy hoạch giả lập trả "Đạt" tự động nên không cần hộp thoại kết luận; khối vẫn tách riêng "Kiểm bổ sung — không thuộc Điều 55".

CSDL sau luồng web (`transaction.case_state_history`): `submit draft→submitted signed=t`, `receive submitted→received`, `assign received→verifying`, `approve verifying→published signed=t`. `verification_check`: mỗi khoản có đúng một dòng chính thức hiện hành (`is_preliminary=f`, `superseded_at IS NULL`), `no_dispute`, `no_seizure` có dòng chính thức cũ bị thay bằng dòng duyệt (BR-015). `blockchain.audit_log`: `case.submit|batch`, `case.receive|batch`, `case.verify_claim|batch`, `case.verification_decide|batch` ×2, `case.approve|immediate|case_approval|anchor có`.

Ảnh: `a00-admin-chua-dang-nhap`, `a00-keycloak-dang-ky-totp`, `a01-tong-quan-sau-dang-nhap`, `a02-danh-sach-ho-so`, `a03-da-gui-co-nut-tiep-nhan`, `a03-da-tiep-nhan`, `a04-da-tiep-nhan`, `a04-dang-xac-thuc-chua-ket-luan`, `a04-ket-luan-thieu-can-cu`, `a04-ket-luan-khoan`, `a04-du-ket-luan`, `ui11-duyet-truoc-ky`, `ui11-duyet-dang-ky`, `ui11-duyet-ket-qua`, `a03-da-cong-bo`, `a00-sau-dang-xuat`.

### Công dân thấy trạng thái và mã xác minh (C-08, C-10)

- C-08: `CT-GL-901-006 Chuyển nhượng GL-000002 … Đang công bố tin Bước 4/8`.
- C-10: `Đang công bố tin`, "Diễn biến xử lý: Hồ sơ đã được duyệt 14/12/2026 10:30 Cán bộ / Bắt đầu xác thực pháp lý / Cơ quan đã tiếp nhận hồ sơ / Bạn đã nộp hồ sơ", khối "Ghi mốc trên sổ cái điện tử … Mã xác minh q6jC7_4-rXhf0mi7hbe_2w".
- Ảnh `c08-danh-sach-ho-so`, `c10-ho-so-da-cong-bo`.

### Tra mã xác minh thật (tiêu chí 3)

Qua gateway công khai, không token:
```
GET /verification-codes/q6jC7_4-rXhf0mi7hbe_2w → 200 {"data": {"is_valid": true, "anchored_at": "2026-12-14T03:30:04.624504Z", "event_category": "case_decision", "integrity_status": "confirmed"}}
GET /verification-codes/q6jC7_4-rXhf0mi7hbe_2B → 200 {"data": {"is_valid": false, "anchored_at": null, "event_category": null, "integrity_status": null}}
GET /verification-codes/abc → 400 VALIDATION_FAILED
```
Qua web C-21 `http://localhost:15485/tra-cuu-ma-xac-minh` (gõ mã, bấm Tra cứu):
- mã đúng → "Mã xác minh hợp lệ … Thời điểm ghi mốc 14/12/2026 10:30 · Loại sự kiện Quyết định xử lý hồ sơ · Trạng thái toàn vẹn Khớp" (ảnh `c21-tra-ma-dung`);
- đổi một ký tự → "Không tìm thấy mã q6jC7_••••e_2A" (ảnh `c21-tra-ma-doi-1-ky-tu`);
- `abc` → "Mã xác minh gồm 22 đến 64 ký tự …" không gọi API (ảnh `c21-tra-ma-sai-dang`).

### Không tắt được ghi mốc; TSA dừng và khôi phục (tiêu chí 2)

Luồng ký thật của smoke 6c chạy lại trên GL-000004 (script của verifier nạp `smoke-v2.py`, đổi thửa), dừng `v2r5-tsa-mock-1` ngay trước phía cán bộ:

```
== dừng tsa-mock lúc 10:32:56
[ĐẠT] POST /api/v1/admin/cases/{id}/approve với chữ ký ca-mock: 200, published — CT-GL-901-007
[LỖI] tra ra một mã xác minh thật … decision_anchor sau 15 giây: {'status': 'pending', 'verification_code': None, 'anchored_at': None}   ← đúng kỳ vọng khi TSA dừng: không mã giả
blockchain.audit_log: case.approve|immediate|case_approval|anchor 812e33da-…
blockchain.blockchain_anchor 812e33da-…: status=pending, anchor_mode=immediate, has_tsa=f
transaction_hash_chain (case_approval mới nhất): has_tsa=f
log blockchain-service: "chưa đóng được dấu thời gian mức lô, sẽ thử lại" … "TSA không khả dụng: Post \"http://tsa-mock:8…"
khởi động tsa lúc 03:33:35 (UTC)
03:33:39 confirmed|03:33:36.58543|has_tsa=true
GET /verification-codes/KGvEkp4OKFe05gT07aC1jQ → 200 {"is_valid": true, "anchored_at": "2026-12-14T03:33:36.58543Z", "event_category": "case_decision", "integrity_status": "confirmed"}
```

Nghiệp vụ vẫn chạy (hồ sơ `published`), mốc nằm chờ, không sinh mã giả; TSA về thì tự xác nhận trong 4 giây. Kiểm tĩnh: `grep -rniE "ANCHOR_DISABLE|ANCHOR_ENABLED|LEDGER_SKIP|SkipAnchor|DisableAnchor|anchor.*(off|skip|bypass)"` chỉ ra test khẳng định không có cờ (`libs/go/config/config_test.go`, `services-go/blockchain/internal/config/config_test.go`, `ingest/handler_test.go` "anchor_mode lạ"), `GDDD_ANCHOR_RETRY_BACKOFF` và `anchor_immediate` (chỉ thêm loại ghi ngay). `kiem-tra-ghi-moc-tuc-thoi.py`: `KET QUA: SACH`.

### system_admin không đọc hồ sơ (tiêu chí 4)

**API** (tài khoản Keycloak tạm `v2r5-sa-41eeb0c8` + `identity.officer` giả lập `b2b153b4-…` chỉ có vai trò `system_admin`, phạm vi `city`; DỮ LIỆU GIẢ LẬP):
```
GET /admin/me → 200 (roles ["system_admin"])
GET /admin/cases → 403 PERMISSION_DENIED
GET /admin/cases/{case} → 403 ; /history → 403 ; /verification → 403
GET /admin/signing-requests/{sr của GL01} → 404 NOT_FOUND
GET /admin/sync-errors → 403 ; /admin/parcels → 403 ; /admin/restrictions → 403
GET /admin/signer-bindings → 200 (3 dòng, dữ liệu tài khoản cán bộ)
GET /admin/audit-logs?target_id={case} → 200, 4 dòng (audit.read theo docs/06; details chỉ from/to_state và kết quả pass của mã khoản, không dữ liệu cá nhân)
```

**RLS** (`SET ROLE svc_document` / `svc_transaction`, biến phiên `app.*`):

| Ngữ cảnh | signing_request | signer_certificate_binding |
|---|---|---|
| Không đặt biến phiên | 0 | 0 |
| Công dân 1 | 4, của người khác 0 | 0 |
| Công dân khác (id không có dữ liệu) | 0 | — |
| GL01 | 3 | 1 |
| GH03 (`…0b0003`) | 0 | 1 |
| GH03 `UPDATE` yêu cầu ký của GL01 | `UPDATE 0` | — |
| system_admin tự bật `city_wide`, `can_view_case_content` | 0 | 3 |
| Giả `actor_kind=officer` với id công dân | 0 | — |
| `row_security = off` | `ERROR:  query would be affected by row-level security policy for table "signing_request"` | — |

| Ngữ cảnh (`shared.transaction_case`, 8 hồ sơ, cả 8 thuộc GL00001) | Kết quả |
|---|---|
| Không phiên | 0 |
| system_admin tự bật `city_wide` + `can_view_case_content` (case, history, party) | 0, 0, 0 |
| system_admin kèm `verification_officer`, GL00001 | 0 |
| Cán bộ GL00001 | 8 |
| Cán bộ GL00002 | 0 |
| `row_security = off` | `ERROR:  query would be affected by row-level security policy for table "transaction_case"` |

### QD-V1-01 hàng đợi lỗi đồng bộ (tiêu chí 5)

DỮ LIỆU GIẢ LẬP của verifier: `e501` (GL00001), `e502` (GL00002) chèn vào `land_parcel.sync_error_queue`. Cán bộ GL01 (tài khoản Keycloak tạm gắn tạm, đã trả lại sau):
```
[GET /admin/sync-errors] 200 [('e501', 'GL00001', 'open')]
[GET e501] 200 … "admin_unit_code": "GL00001" …
[GET e502] 404 NOT_FOUND
[POST e502/resolve] 404 NOT_FOUND
[POST e501/resolve] 200 … "admin_unit_code": "GL00001", "anchor": {… "status": "pending" …}
CSDL: e501|resolved|confirm_external|…0b0001|resolution_audit_log_id có ; e502|open
audit: sync_error.resolve|GL00001|sync_error_queue|batch|…0b0001|sync_error_resolution
```

## Ca an ninh

| Ca | Kết quả |
|---|---|
| Công dân ký bằng chứng thư cán bộ | **Đạt** (smoke lần 1): `403 AUTH_SIGNATURE_INVALID`, `issue: signer_mismatch` |
| Chứng thư không số định danh qua đường web (yêu cầu ký → thăm dò) | **Đạt**: `[poll] signing-request status=rejected status_reason=signer_identity_unverifiable`; web hiện câu hướng dẫn ký lại bằng chứng thư có số định danh hoặc nộp tại quầy (ảnh `c09-buoc-5-chung-thu-khong-so-dinh-danh`). API trực tiếp: `403 … signer_identity_unverifiable` (smoke) |
| Open redirect đầu-cuối trên Chromium (`/dang-nhap?quay_lai=…` → VNeID giả lập → URL cuối) | **Đạt**, mọi giá trị lạ về `http://localhost:15485/tong-quan`, giá trị hợp lệ giữ nguyên (chi tiết dưới) |
| `X-Forwarded-Host` giả qua gateway | **Đạt**: `curl -H "X-Forwarded-Host: evil.example" -H "X-Forwarded-Proto: https" -H "Forwarded: host=evil.example;proto=https" http://localhost:15485/ho-so` → `307 location: http://localhost:15485/dang-nhap?quay_lai=%2Fho-so`; cổng quản trị `GET /` kèm header giả → `307 location: http://localhost:15486/admin`; `make web-smoke` mục 5 (POST `/dang-nhap/phien` với Origin/X-Forwarded-Host `evil.example` → 403) đạt |
| `/admin` qua gateway công khai | **Đạt**: `/admin`, `/admin/`, `/admin/ho-so`, `/api/v1/admin/me` trên `:15485` → `404` JSON `"Không tìm thấy đường dẫn"` của gateway |
| redirect_uri/post_logout cũ bị Keycloak 400 | **Đạt**: `make keycloak-test` 91/91 (gồm `/auth/callback`, `/admin/auth/callback`, `/*`, `/admin/*`, đường con, chuỗi truy vấn, `evil.example`); kiểm thêm cổng 3000 cũ: officer `redirect_uri http://localhost:3000/admin` → 400, `http://localhost:3000/admin/auth/callback` → 400, citizen `http://localhost:3000/dang-nhap/xu-ly` → 400; `post_logout_redirect_uri` `http://localhost:3000/admin` (officers) → 400, `http://localhost:3000/` (citizens) → 400 |

Open redirect, nguyên văn:
```
KQ [//evil.example] quay_lai=%2F%2Fevil.example → http://localhost:15485/tong-quan
KQ [/.//evil.example] quay_lai=%2F.%2F%2Fevil.example → http://localhost:15485/tong-quan
KQ [%2F%2Fevil.example (thô trong URL)] quay_lai=%2F%2Fevil.example → http://localhost:15485/tong-quan
KQ [/%2F%2Fevil.example] quay_lai=%2F%252F%252Fevil.example → http://localhost:15485/tong-quan
KQ [/..//evil.example] quay_lai=%2F..%2F%2Fevil.example → http://localhost:15485/tong-quan
KQ [/\evil.example] → http://localhost:15485/tong-quan        (chạy lại sau 65 giây; lần đầu gặp 429 của GATEWAY_RL_VNEID_PER_MIN=10)
KQ [/\/evil.example] → http://localhost:15485/tong-quan
KQ [https://evil.example/x] → http://localhost:15485/tong-quan
KQ [%252F%252Fevil.example (hai lớp)] → http://localhost:15485/tong-quan
KQ [javascript:alert(1)] → http://localhost:15485/tong-quan
KQ [/ho-so (hợp lệ)] quay_lai=%2Fho-so → http://localhost:15485/ho-so
```
G-VR4-DOTSEG của lần 4 đã đóng (ảnh `c05-quay-lai-evil-ve-tong-quan`).

## Ràng buộc cứng

| Luật | Kết quả |
|---|---|
| 1. Không cấp huyện | Đạt. `grep -rniE "quận|huyện|district"` trong `web/src`, `services/*/src`, `services-go`, `libs` chỉ ra chú thích "không có cấp huyện" và một test âm (`events_test.go`: `to_state: "district_review"` phải bị từ chối) |
| 2. Danh mục có phiên bản | Không đổi trong đợt |
| 3. iLIS là gốc | Đạt (QD-V1-01: cán bộ xác nhận, không tự hoà giải) |
| 4. VNeID duy nhất | Đạt. `grep 'type="password"' web/src` → 0; `curl /dang-nhap` qua gateway: 0 ô mật khẩu, có "Không có đăng nhập bằng mật khẩu"; realm công dân chuyển thẳng sang VNeID (smoke, keycloak-test) |
| 5. Sàn không là một bên | Không đổi |
| 6. Ghi mốc không tắt được | Đạt (tiêu chí 2) |
| 7. Lý do từ chối theo mẫu | Đạt (smoke: `supplement_expired` → `422 CASE_REJECT_REASON_REQUIRED inactive`, danh sách mẫu không có nó) |
| 8. Không tải giấy tờ nhân thân | Đạt. C-09 bước 3 "Giấy tờ nhân thân các bên lấy tự động từ VNeID, không cần tải lên"; A-04 "không hiển thị và không tải xuống ở đây"; C-03 "Vì sao không phải nộp ảnh CCCD?" |
| 9. Quản trị không xem hồ sơ | Đạt (tiêu chí 4, API + RLS) |
| 10. Phạm vi theo đơn vị | Đạt (RLS GL00002 → 0; sync-errors GL00002 → 404) |
| 11. Chín service | Đạt (reporting Mốc 4 đã biết) |
| 12. `rejected` ≠ `returned` | Đạt (không có endpoint cán bộ chuyển `returned`; CSDL `chk_reject_not_return_group`) |
| Không nhánh ký giả | Đạt. `grep -rniE "skipsignature|AllowUnsigned|FakeSign|NoopSign|DummySign|signature.*(disable|bypass)"` → không có |
| Điều 55 đúng 4 khoản | Đạt. `common.verification_condition_code` = `has_certificate, no_dispute, no_seizure, within_term`; "5. Không bị hạn chế quyền" ở khối "Kiểm bổ sung — không thuộc Điều 55" trên A-03, A-04 |
| 72 giờ | Đạt. `chk_dsr_deadline_hours CHECK (deadline_hours = 72)` và trigger đặt 72 ở `db/identity/migrations/V001__init.sql:76,88,593` |
| Log không có dữ liệu cá nhân | Đạt. `grep -c -E "999000000002|999000000001|Nguyễn Văn A|Trần Thị B|eyJhbGci|CCCD:|0900000001"`: identity 0/4118, land-parcel 0/255, transaction 0/1823, pricing 0/2022, document 0/634, blockchain 0/62, notification 0/35, integration-gateway 0/7, gateway-public 0/2545, gateway-admin 0/1099, citizen-web 0/6, admin-web 0/6 |

## So màn hình web thật với artboard

**C-05 `c05-dang-nhap-tu-trang-can-phien` ↔ `Login.dc.html`**: khớp khối VNeID, "Không có đăng nhập bằng mật khẩu", liên kết "cổng quản trị nội bộ" (tuyệt đối tới `:15486/admin`). Lệch: artboard còn "Chữ ký số / USB Token" (tổ chức) và "Cổng Dịch vụ công quốc gia"; web chỉ VNeID (như lần 4).

**C-03 `c03-hoan-thien-thong-tin` ↔ `Onboarding.dc.html`**: có thông tin từ VNeID khoá sửa, tư cách tham gia, liên hệ, đồng ý. Ở ảnh, liên kết "Bỏ qua đến nội dung chính" đang hiện đè logo (trạng thái focus sau chuyển trang).

**C-09 ↔ `SubmitTransaction.dc.html`**: đủ 5 bước. Lệch: bước 2 "Giá tham chiếu nhà nước: Chưa xác định" nhưng ngay dưới "lệch 0%", trong khi `transaction_case.reference_price_vnd = 1000000000` (G-REFPRICE); khối "Phí và thuế tạm tính" báo lỗi (G-FEE); "Giá khu vực tham khảo" báo lỗi (reporting).

**A-01 `a01-tong-quan-sau-dang-nhap` ↔ `AdminDashboard.dc.html`**: ba khối số liệu báo "Không tải được" (reporting Mốc 4, `/admin/integrations` 404). "Hoạt động gần đây" ghi người thực hiện dạng `officer:00000000-0000-4000-8000-0000000b0001` thay vì họ tên (G-ACTOR-LABEL).

**A-03 `a03-*` ↔ `CaseDetail.dc.html`**: khớp bước 1–8, thông tin thửa, các bên (CCCD che), Điều 55 bốn khoản + khối kiểm bổ sung tách riêng, Ghi mốc sổ cái, nút "Tiếp nhận hồ sơ" khi `submitted` (đề xuất T2.C12; artboard ghi tiếp nhận tự động, CC-195). Lệch: tiêu đề trang chi tiết vẫn "Danh sách hồ sơ giao dịch" (từ lần 3); địa bàn hiện mã `GL00001` thay vì "Phường Giả Lập Một (giả lập)" (G-ADMIN-UNITS); "Bảng giá đất × hệ số K: —" nhưng "Đối chiếu +0%" (G-REFPRICE); Nhật ký xử lý chỉ "Công dân 14/12/2026 10:29", không có tên thao tác.

**A-04 `a04-*` ↔ `OfficerVerify.dc.html`**: khớp hàng chờ, bốn khoản, khối kiểm bổ sung, năm nút "Duyệt hồ sơ / Yêu cầu bổ sung / Từ chối / Chuyển cán bộ / Ghi chú", câu luật từ chối và bổ sung 15 ngày. Lệch: thẻ hàng chờ ghi "Chờ" trong khi hồ sơ đã "Đang xác thực pháp lý"; dòng mô tả hồ sơ thiếu loại đất ("— · 100 m² · GL00001"); khoản 5 artboard "Chờ kiểm tra", web "Đạt" (dữ liệu giả lập trả đạt); web không có `CMND_chu_so_huu.pdf` (đúng luật 8, P5-22).

**UI-11 `ui11-*`**: hộp thoại "Duyệt hồ sơ … Ký số và duyệt hồ sơ", trạng thái chờ ký, kết quả "Đã duyệt".

**C-08/C-10 ↔ `CitizenCaseDetail.dc.html`**: khớp tiến độ 8 bước, thông tin giao dịch, diễn biến, quyền của bạn, khối ghi mốc có mã xác minh, dòng "Giấy tờ nhân thân các bên — lấy tự động từ VNeID". Lệch: danh sách "Hồ sơ bạn đã nộp" hiện mã loại giấy tờ thô `cadastral_extract`, `certificate_scan`, `change_registration_form`, `marital_status_cert` thay vì tên tiếng Việt (G-DOC-LABEL); "Giấy tiếp nhận điện tử chưa phát hành" dù hồ sơ đã tiếp nhận (`/intake-receipt` 404).

**C-21 ↔ `VerifyCode.dc.html`**: khớp ô nhập, kết quả hợp lệ/không tìm thấy, khối giải thích không hiển thị nội dung hồ sơ. Lệch: artboard minh hoạ mã `0x…` 64 hex và "Mã gốc của lô", "Đơn vị quyết định"; web theo hợp đồng chỉ 4 trường (mã 22 ký tự base64url). Trang không bao giờ đạt "networkidle" (có một lời gọi 401 lặp lại), không ảnh hưởng người dùng.

**Đăng xuất `a00-sau-dang-xuat`**: về `/admin` "Cần đăng nhập bằng tài khoản cán bộ". Vị trí nút (cạnh đổi giao diện ở chân thanh dọc) chưa có trên artboard (đã biết).

## Ghi nhận (G), không chặn

- **G-ADMIN-UNITS** (web cổng quản trị, T2.9/T2.13*): cổng quản trị gọi `GET /api/v1/admin-units` (đường công khai, `web/src/features/public/catalog/catalogs.ts:17`) qua gateway quản trị → `404` (docs/04 bảng 1.9: `/admin-units` là đường công khai, không thuộc cụm quản trị). Hậu quả: A-02, A-03, A-04 hiện mã `GL00001` thay vì tên phường, xã. Hướng sửa: cổng quản trị dùng `/admin/admin-units`. Tái hiện: `curl -s -o /dev/null -w '%{http_code}' http://localhost:15486/api/v1/admin-units` → 404 trên stack `make up-v2`.
- **G-DOC-LABEL** (web C-10): danh sách giấy tờ đã nộp hiện mã loại thô. Tái hiện: nộp hồ sơ ở C-09, mở `/ho-so/<mã>`.
- **G-ACTOR-LABEL** (web A-01 hoặc dữ liệu nhật ký): "Hoạt động gần đây" hiện `officer:<uuid>`.
- **G-REFPRICE** (web C-09 bước 2, A-03): giá tham chiếu "Chưa xác định"/"—" nhưng tỉ lệ lệch "0%", trong khi CSDL có `reference_price_vnd`.
- **G-NOT-YET** (endpoint có trong hợp đồng, web gọi, service chưa có, đều trả 404 có vỏ lỗi đúng): `/admin/integrations` (integration-gateway; A-01, A-06, A-11, Ngăn chặn), `/complaints`, `/me/privacy-requests` (yêu cầu chủ thể dữ liệu), `/me/saved-listings`, `/cases/{id}/intake-receipt`, `/cases/{id}/fee-estimate` (G-FEE, T3.2). Cần điều phối viên xác nhận mỗi endpoint thuộc task/mốc nào.
- **G-RL-VNEID**: giới hạn 10 lần/phút của `authorize-url` làm `make gateway-route-test` đỏ nếu chạy ngay sau `make smoke-v2`, và làm kiểm thử trình duyệt nhiều lần đăng nhập gặp 429. Không phải lỗi sản phẩm; nên ghi vào hướng dẫn chạy kiểm.
- **G-ENV-RYUK**: Document.Integration lần 1 hỏng 118/123 vì Ryuk của Testcontainers không sẵn sàng sau khởi động lại máy; chạy lại đạt.
- **G-SEC2 (CC-106)**: gRPC nội bộ chưa mTLS. Đã biết.
- **Đã biết, không chặn (theo lời giao)**: .NET chưa đọc IP thật sau gateway; reporting-service Mốc 4 (route-test 26 chưa có, smoke 1 chưa có, `/digitization-coverage`, `/market-prices`, `/admin/dashboard`, `/admin/reports/*` 503); QD-AOT-01; CC-103/169/176/189/190/192/193/194/195/196/197 áp đề xuất mặc định; C-18/19/20 chưa dựng; Idempotency trong bộ nhớ; OpenAPI chưa khai ETag ở các GET; chưa có endpoint đăng xuất cán bộ riêng (web gọi `GET /admin/me/sessions` + `POST …/revoke` + end-session Keycloak, đã kiểm chạy đúng); vị trí nút đăng xuất chưa có trên artboard; artboard OfficerVerify có CMND (P5-22); docs/04 QT-VR5/VR6 còn câu "hạ tầng siết ở task sau" (thực tế đã siết, keycloak-test 91/91).

## Cần sửa hợp đồng

1. docs/04 `QT-VR5`, `QT-VR6`: bỏ câu "Hiện trạng chưa khớp … hạ tầng siết ở task sau" vì T2.24 đã siết (`officers-realm.json:143,147`, `citizens-realm.json:194,198`).
2. G-NOT-YET: docs/13 mục 13.8–13.10 chưa nêu rõ task nào hiện thực `/admin/integrations`, `/complaints`, `/me/privacy-requests`, `/me/saved-listings`, `/cases/{id}/intake-receipt`; web đã gọi các đường này từ Mốc 2. Cần gán task hoặc ghi rõ trạng thái "chưa có" để web hiển thị đúng thay vì lỗi.
3. Artboard `CaseDetail.dc.html` (tiếp nhận tự động, CC-195) và `OfficerVerify.dc.html` (CMND, P5-22) chờ chủ thiết kế.

## CẦN CHỐT gặp phải

- `CC-195` tiếp nhận do cán bộ bấm hay tự động; `CC-167` kiểm bổ sung không đạt chặn hay cảnh báo.
- `CC-189`, `CC-192`, `CC-176`: chứng thư công dân và số định danh (đường `signer_identity_unverifiable` đang theo đề xuất).
- `CC-169`, `CC-190`, `CC-193`, `CC-194`, `CC-196`, `CC-197`, `CC-103`: áp đề xuất, không gặp hành vi trái đề xuất.
- `CC-106`: mTLS nội bộ. "In hồ sơ" ở A-03: "Chưa có endpoint kết xuất bản in hồ sơ (docs/07 mục 3, CẦN CHỐT)".
- `T2.1-OIDC-HOSTNAME` (issuer cán bộ trình duyệt thấy, khai ở Compose `admin-web`).

## Vận hành và tệp

**Tệp tạo trong kho**: `reports/V2-lan-5.md`; `reports/screens/V2-lan-5/` (33 ảnh). Không sửa tệp nào khác (`git status --short` chỉ có hai mục này). Thư mục build `web/.next-citizen`, `web/.next-admin` là bản build mặc định (`pnpm build:citizen`, `pnpm build:admin` không đổi cấu hình), không cần build lại.

**Dữ liệu giả lập của verifier**, chỉ trong CSDL Compose `v2r5`, đã xoá cùng volume: lỗi đồng bộ `…e501`, `…e502`; hồ sơ CT-GL-901-006 (web) và CT-GL-901-007 (TSA); tài khoản Keycloak tạm `v2r5-gl01-*`, `v2r5-sa-*`, `v2r5-sync-*` (đã xoá ngay sau dùng; `GET /officers/users` → `[]` trước khi hạ stack); officer `system_admin` giả lập; số điện thoại giả lập `0900000001` ở C-03.

**Dọn dẹp**: `make down-v2 COMPOSE_PROJECT=v2r5` exit 0; xoá container `v2r5-*` còn sót (gồm `v2r5-trust-init-run-*`), volume, mạng `v2r5`. Cuối cùng: 0 container, 0 volume, 0 mạng `v2r5`; không còn container Testcontainers/Ryuk. Không chạm `deploy-web-1` hay container nào khác.

**Log chi tiết** từng nằm ở thư mục làm việc tạm của verifier `~/.cache/v2r5-verifier/` (đặt ngoài `/tmp` vì máy khởi động lại xoá thư mục tạm), đã xoá khi bàn giao; trích nguyên văn đã chép vào báo cáo này: `smoke1.log`, `smoke2.log`, `gateway-route-test*.log`, `gateway-test.log`, `keycloak-test.log`, `web-smoke.log`, `web/citizen-flow.log`, `web/admin-flow.log`, `web/citizen-view.log`, `web/verify-web.log`, `web/redirect.log`, `tsa.log`, `sysadmin.log`, `sync.log`, `rls.log`.

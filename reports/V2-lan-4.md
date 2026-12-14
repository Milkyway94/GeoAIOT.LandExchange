# Nghiệm thu V2 lần 4 — Mốc 2, đợt 2c (docs/13 mục 13.8)

- Người nghiệm thu: subagent `verifier`. Không sửa mã, tài liệu, hợp đồng hay cấu hình; không commit.
- Nhánh `moc-2`, HEAD `d0c58fc` (merge m2/T2.22). Hợp nhất từ lần 3: T2.21, T2.C12, T2.6g, T2.13e, T2.22.
- Dự án Compose `v2r4`, dev seed nguyên bản, `.env.example` nguyên bản, không gắn tay tệp cấu hình nào. Ký thật qua `infra/mocks/ca`.
- Không proxy, không MSW, không `page.evaluate` gọi API, không SQL sửa dữ liệu nghiệp vụ. Dữ liệu verifier tự thêm chỉ có hai dòng lỗi đồng bộ cho QD-V1-01 (mục 2.5) và tài khoản Keycloak tạm (như smoke-v2 làm, AC-069).
- Ảnh: `reports/screens/V2-lan-4/` (3 ảnh, web thật).

## Kết luận: **KHÔNG ĐẠT**

Lỗi chặn của lần 3 đã đóng ở tầng API, CSDL và mã web:
- L1: smoke 6c có bên nhận, chạy tới `published`.
- L6: `redirect_uri` công dân thống nhất `http://localhost:3000/dang-nhap/xu-ly` ở web, identity-service và Keycloak.
- L7: A-03 có nút "Tiếp nhận hồ sơ".
- L8: A-04 có hộp thoại "Kết luận" gọi `PATCH verification`.
- L10 (luật cứng `rejected`/`returned`): đóng ở API và CSDL.
- G-SEC1: đã đóng.

Không còn vi phạm luật cứng nào.

Còn **hai lỗi chặn mới**:
- **L11:** cổng web thật không gọi được API khi không có proxy. Vì vậy tiêu chí 1 và 3 **phần web** không chạy được như lời giao. Phần web của L6, L7, L8 chỉ kiểm được bằng mã, test đơn vị và lời gọi API tương đương, chưa kiểm được đầu-cuối trên trình duyệt.
- **L12:** `make smoke-v2` không ổn định trên stack mới. Lần chạy đầu đỏ 5 lỗi vì token quản trị Keycloak hết hạn.

---

## 1. Lỗi chặn (L)

### L11 — Cổng web không gọi được gateway nếu không có proxy (web T2.8 `credentials: "include"`; gateway T1.9/T2.22 `allow_credential: false`; Compose không có ingress cho web)

Web chỉ có hai cách triển khai, và trong kho cả hai đều không chạy được:

1. **Cùng nguồn** (mặc định `API_BASE_URL = "/api/v1"`, docs/07 mục 6.1): cần một ingress phục vụ web và `/api/v1` trên cùng origin.
   - Compose và `infra/gateway` không có tuyến hay dịch vụ nào cho web: `grep -rln "ingress\|citizen-web\|admin-web" infra` chỉ ra `officers-realm.json`.
   - Muốn chạy thì phải dựng proxy tự viết. Lời giao việc cấm cách này, và lớp an toàn của phiên cũng chặn verifier khởi chạy proxy.
2. **Khác nguồn** (`NEXT_PUBLIC_API_BASE_URL=http://localhost:15485/api/v1`; `.env.example` đã khai `GATEWAY_CORS_ALLOW_ORIGINS=http://localhost:3000` "chỉ nguồn web máy phát triển"): mọi lời gọi API bị trình duyệt chặn.
   - Nguyên nhân: `web/src/api/client.ts:28` đặt `credentials: "include"` cho mọi client.
   - `infra/gateway/apisix/apisix-public.yaml:77` và `apisix-admin.yaml:72` đặt `allow_credential: false`.

Bằng chứng (Chromium thật, `next start` bản build `pnpm build:citizen` với `NEXT_PUBLIC_API_BASE_URL=http://localhost:15485/api/v1`, Compose nguyên bản):

```
[api] GET http://localhost:15485/api/v1/auth/vneid/authorize-url?redirect_uri=http%3A%2F%2Flocalhost%3A3000%2Fdang-nhap%2Fxu-ly
[CORS] Access to fetch at 'http://localhost:15485/api/v1/auth/vneid/authorize-url?redirect_uri=http%3A%2F%2Flocalhost%3A3000%2Fdang-nhap%2Fxu-ly' from origin 'http://localhost:3000' has been blocked by CORS policy: The value of the 'Access-Control-Allow-Credentials' header in the response is '' which must be 'true' when the request's credentials mode is 'include'.
```

- Ảnh `c05-dang-nhap-khac-nguon-cors-chan.png`: web hiện "Hệ thống định danh VNeID chưa phản hồi…". Câu này nói sai nguyên nhân: lỗi nằm ở CORS, không ở VNeID.
- Cổng quản trị (`build:admin` với `NEXT_PUBLIC_API_BASE_URL=http://localhost:15486/api/v1`) cho cùng lỗi trên `GET /api/v1/admin/me`:
  ```
  [CORS] Access to fetch at 'http://localhost:15486/api/v1/admin/me' from origin 'http://localhost:3000' has been blocked by CORS policy: The value of the 'Access-Control-Allow-Credentials' header in the response is '' which must be 'true' when the request's credentials mode is 'include'.
  ```
  Ảnh `a01-dang-nhap-can-bo-khac-nguon.png` hiện "Không tải được khối “Thông tin cán bộ” — Không kết nối được máy chủ" và không có nút đăng nhập.
- Bước đổi code lấy token của cán bộ ở Keycloak (`officer-portal` có `webOrigins: []`) cũng gọi khác nguồn. Bước này chưa kiểm được vì luồng dừng trước đó ở `/admin/me`.
- Phía máy chủ trả đúng `Access-Control-Allow-Origin: http://localhost:3000` nhưng không có `Access-Control-Allow-Credentials` (`curl -D - -H "Origin: http://localhost:3000" .../authorize-url`).
- Tái hiện:
  1. `make up-v2 COMPOSE_PROJECT=x`.
  2. `cd web && NEXT_PUBLIC_API_BASE_URL=http://localhost:15485/api/v1 pnpm build:citizen && NEXT_PUBLIC_PORTAL=citizen npx next start -p 3000` (cổng 3000 trống).
  3. Mở `http://localhost:3000/dang-nhap`, bấm "Đăng nhập bằng VNeID", xem console.
- Hướng sửa (chọn một, cần hợp đồng ghi rõ topology, xem mục 4):
  - (a) bỏ `credentials: "include"` ở client API, vì API dùng Bearer, không dùng cookie;
  - (b) thêm vào Compose một ingress cùng nguồn cho web, định tuyến `/api/v1/admin/**` và `/realms/**` sang gateway quản trị, `/api/v1/**` sang gateway công khai.

Ghi chú môi trường: `127.0.0.1:3000` trên máy này bị container `deploy-web-1` của một dự án khác chiếm. Verifier không chạm container đó; `next start` nghe ở `[::1]:3000` và Chromium phân giải `localhost` về `[::1]`. Kiểm bằng `response.serverAddr()`: 5/5 lần là `[::1]`, tiêu đề trang "Đăng nhập — Sàn giao dịch đất đai TP. Cần Thơ".

### L12 — `make smoke-v2` đỏ ở lần chạy đầu trên stack mới: token quản trị Keycloak 60 giây bị dùng lại (T2.20/T2.22, `infra/compose/scripts/smoke-v2.py`)

- `main()` tạo `admin = kc.Admin()` một lần (dòng 1008). Sau đó `signed_case_flow(admin, …)` (mục 6c') và `client_ip(admin)` (mục 7) dùng lại token đó, lúc này đã quá 60 giây.
- Token `admin-cli` của realm `master` sống đúng 60 giây:
  ```
  master admin token lifespan (exp-iat) = 60 giây
  ```
- Lần chạy đầu trên stack mới thứ nhất (`smoke.log`):
  ```
  [LỖI] tạo tài khoản cán bộ tạm trong realm officers — 401
  [LỖI] không thử được phía cán bộ vì không lấy được token
  [LỖI] phiên công dân trong Keycloak ghi IP máy chủ gọi vào — ghi nhận None, mong đợi 172.19.0.1; …
  [LỖI] sự kiện LOGIN_ERROR của realm cán bộ ghi IP máy chủ gọi vào — ghi nhận None, …
  [LỖI] gọi thẳng Keycloak kèm header giả: Keycloak bỏ header, ghi IP kết nối — ghi nhận None, …
  Kết quả: 85 đạt, 5 lỗi, 1 chưa có
  ```
- Bước dọn cũng dùng token hết hạn, nên để lại tài khoản tạm `smoke-v2-bd2b99aa` trong realm `officers`. Tài khoản này làm `make keycloak-test` báo lỗi AC-069, đúng như lần 3 đã gặp.
- Hai lần chạy khác đạt:
  - chạy lại trên cùng stack: `Kết quả: 97 đạt, 0 lỗi, 1 chưa có`, `real 0m21.920s`;
  - lần đầu trên stack mới thứ hai: `Kết quả: 104 đạt, 0 lỗi, 1 chưa có`, `real 0m29.306s`.
- Lỗi phụ thuộc thời gian chạy (khởi động lạnh, chờ cửa sổ TOTP 30 giây, độ trễ xác nhận ký của ca-mock). Sản phẩm không lỗi ở đây.
- Tái hiện: `make up-v2 COMPOSE_PROJECT=x && make smoke-v2 COMPOSE_PROJECT=x` trên stack vừa dựng, khi tổng thời gian trước mục 6c' vượt 60 giây.
- Sửa: lấy token quản trị mới ngay trước mỗi lượt gọi API quản trị Keycloak, hoặc làm mới khi gặp 401.

---

## 2. Tiêu chí nghiệm thu

| # | Tiêu chí | Kết quả |
|---|---|---|
| 1 | Luồng đầu-cuối qua gateway, ký thật | API: **đạt** (smoke 6c và luồng riêng của verifier, kết luận thủ công Điều 55 bằng `PATCH`). Web: **không chạy được** khi không có proxy (L11). Mã web của L6/L7/L8 có và test đơn vị đạt |
| 2 | Không tắt được ghi mốc; TSA dừng/khôi phục | **Đạt** |
| 3 | Tra mã xác minh thật | Gateway **đạt**. Web không gọi được API (L11) |
| 4 | system_admin không đọc hồ sơ (API + RLS, gồm bảng ký) | **Đạt** |
| 5 | QD-V1-01 | **Đạt** |
| 6 | Build/test toàn bộ, make target | Build/test, hợp đồng, CSDL 166 ERROR, `gateway-route-test`, `gateway-test`, `keycloak-test`: **đạt**. `smoke-v2`: **không ổn định** (L12) |
| 7 | Mười hai ràng buộc cứng | **Đạt**: L10 đã đóng, không còn vi phạm |
| 8 | Màn hình so artboard | Không chụp được màn web thật có dữ liệu (L11). So ảnh T2.13e (MSW) với artboard ở mục 2.8 |

### 2.1 Luồng đầu-cuối

**smoke-v2, lần đầu trên stack mới thứ hai** (`smoke4.log`, `Kết quả: 104 đạt, 0 lỗi, 1 chưa có`). Trích nguyên văn:

```
[ĐẠT] GET /api/v1/auth/vneid/authorize-url (redirect_uri http://localhost:3000/dang-nhap/xu-ly) 200, có authorize_url và state
[ĐẠT] QT-VR2: authorize-url với redirect_uri /auth/callback: 400 VALIDATION_FAILED, redirect_uri not_allowed
[ĐẠT] QT-VR2: authorize-url với redirect_uri /dang-nhap/xu-ly?quay_lai=%2Ftong-quan: 400 VALIDATION_FAILED, redirect_uri not_allowed
[ĐẠT] VNeID giả lập đồng ý: Keycloak trả code về redirect_uri, state khớp — 302 http://localhost:3000/dang-nhap/xu-ly?state=…
[ĐẠT] dev seed: national_id_hash của hai chủ sử dụng giả lập trùng băm của công dân vneid-gl-0001 (G-SEED) — trùng
[ĐẠT] QT-P1a: land-parcel-service tự gắn parcel_owner.citizen_id = identity.citizen.id cho hai dòng
[ĐẠT] công dân nộp bằng chữ ký cán bộ: 403 AUTH_SIGNATURE_INVALID, signer_mismatch (QT-SIG6 bước a)
[ĐẠT] công dân ký bằng chứng thư không số định danh: 403 AUTH_SIGNATURE_INVALID, signer_identity_unverifiable (QT-SIG6 bước c)
[ĐẠT] GET /api/v1/admin/reject-reasons 200, không liệt kê supplement_expired (QT-AC10a)
[ĐẠT] từ chối bằng supplement_expired: 422 CASE_REJECT_REASON_REQUIRED, issue inactive, hồ sơ giữ verifying
[ĐẠT] POST /api/v1/admin/cases/{id}/approve với chữ ký ca-mock: 200, published (không signer_mismatch)
[ĐẠT] tra ra một mã xác minh thật qua gateway công khai: is_valid = true, case_decision, confirmed
```

**Luồng riêng của verifier** (`e2e4.py`, gọi qua hai gateway; hồ sơ CT-GL-901-004 trên thửa GL-000002 của dev seed):

```
[c1 GET /me/parcels] HTTP 200 :: ["GL-000002", "GL-000003", "GL-000004"]
[POST /cases] HTTP 201 :: … "case_code": "CT-GL-901-004" …
[PATCH giá + bên nhận] HTTP 200 :: {"state": "draft", "declared_price_vnd": 1000000000, "reference_price_vnd": 1000000000, "version": 2}
[upload certificate_scan|change_registration_form|cadastral_extract|marital_status_cert] HTTP 201 (4/4)
[submit c1 với chữ ký cán bộ GL01] HTTP 403 :: AUTH_SIGNATURE_INVALID … "issue": "signer_mismatch" ; trạng thái hồ sơ sau: draft
(ca-mock citizen_no_national_id) c1 sign: 201 rejected provider_mismatch signature_id=None
[submit c1 chữ ký c1] HTTP 403 :: AUTH_SIGNATURE_REQUIRED      ← chưa có chữ ký hợp lệ, hồ sơ giữ draft
(ca-mock normal) [submit c1 chữ ký c1] HTTP 200 :: … "state": "submitted" …
[o1 GET /admin/cases trước /admin/me] HTTP 401 :: "AUTH_REQUIRED"     ← đúng QT-A20
[o1 GET /admin/me] HTTP 200 :: {"id": "…0b0001", "roles": ["receiving_officer", "verification_officer"]}
[receive] HTTP 200 :: "received"
[claim] HTTP 200 :: "ok"
  trước: no_dispute manual_check court
[PATCH verification no_dispute] HTTP 200 :: … "result": "pass", "source_reference": "V2 lần 4 tra cứu thủ công (giả lập)" …
  trước: no_seizure manual_check enforcement_agency
[PATCH verification no_seizure] HTTP 200 :: … "result": "pass" …
[o3 GET /admin/signing-requests/{id của GL01}] HTTP 404
[approve GL01 chữ ký GL01] HTTP 200 :: … "state": "published" … "listing_id": "01a27006-5174-75be-8f59-41d99d51b20e"
```

- Tin công khai: `{'status': 'published', 'article55_passed_count': 4, 'blockchain_anchor': {'status': 'confirmed', 'verification_code': '4-fmsv3u7EoM9BYqiME-fA', …}, 'case_code': 'CT-GL-901-004'}`.
- Lịch sử hồ sơ trong CSDL: `submit|submitted`, `receive|received`, `assign|verifying`, rồi `approve`.

**Web** (chỉ những gì kiểm được khi không có proxy):
- Middleware chuyển `/ho-so/tao?thua=GL-000002` sang `/dang-nhap?quay_lai=%2Fho-so%2Ftao%3Fthua%3DGL-000002` (ảnh `c05-dang-nhap-tu-trang-can-phien.png`).
- Web gửi `redirect_uri=http%3A%2F%2Flocalhost%3A3000%2Fdang-nhap%2Fxu-ly` đúng một giá trị, không kèm `quay_lai`. identity-service nhận đúng giá trị này (smoke mục 6). L6 đã đóng về hợp đồng và cấu hình.
- Phần còn lại dừng ở L11.
- Đối chiếu mã:
  - `ReceiveButton.tsx` (L7) chỉ hiện khi `can("case.intake") && state === "submitted"` và gọi `POST /admin/cases/{id}/receive` kèm `If-Match`.
  - `ConcludeDialog.tsx` (L8) gọi `PATCH /admin/cases/{id}/verification/{condition_code}` với `source_reference` bắt buộc.
  - `approveGate` chặn Duyệt khi còn `manual_check` hoặc kiểm bổ sung chưa kết luận.
  - `buildApproveBody` giữ lại `source_reference` và `evidence_note` (G-APPROVE-NOTE).
  - `pnpm test`: `Test Files 19 passed (19)`, `Tests 337 passed (337)`, gồm `t213e-logic.test.ts` và `t213e-screens.test.tsx`.

### 2.2 Không tắt được ghi mốc; TSA dừng và khôi phục

- 15:29:49 UTC: dừng `tsa-mock`.
- 15:29:51: duyệt CT-GL-901-004 → 200 `published`. Trạng thái lúc TSA đang dừng:
  ```
  case.approve|immediate|case_approval|15:29:51.987|t
  ae257293-0a26-40c0-ad6e-cc4c73a7a9c0|pending|immediate||f
  ma_xac_minh 0
  transaction_hash_chain: 20|case_approval|f   (mắt chuỗi đã ghi, chưa có tsa)
  [công dân decision_anchor] {"status": "pending", "verification_code": null, "anchored_at": null}
  [cán bộ blockchain_anchor] {"status": "pending", "anchor_mode": "immediate", "confirmed_at": null}
  ```
- Log blockchain-service: `"chưa đóng được dấu thời gian mức lô, sẽ thử lại" … TSA không khả dụng`. Không sinh mã giả.
- 15:31:36: bật lại TSA. 15:31:39 thấy `confirmed`:
  ```
  ae257293-…|confirmed|immediate|15:31:36.552|t
  ma_xac_minh 1
  [công dân decision_anchor] {"status": "confirmed", "verification_code": "4-fmsv3u7EoM9BYqiME-fA", …}
  ```
- Kiểm tĩnh:
  - `grep -rniE "ANCHOR_DISABLE|ANCHOR_ENABLED|LEDGER_SKIP|SkipAnchor|DisableAnchor|anchor.*(off|skip|bypass)"` chỉ ra `config_test.go` và `libs/go/config/config_test.go` (test khẳng định không có cờ), cùng `GDDD_ANCHOR_RETRY_BACKOFF`.
  - `anchor_immediate` trong `Settings.cs` chỉ thêm loại ghi mốc ngay. `AuditRecorder.MandatoryImmediateTypes` không cho bớt.
- `kiem-tra-ghi-moc-tuc-thoi.py`: năm dòng `[KHOP]`, `KET QUA: SACH`.

### 2.3 Tra mã xác minh qua gateway

```
GET /api/v1/verification-codes/4-fmsv3u7EoM9BYqiME-fA → {"data":{"is_valid":true,"anchored_at":"2026-12-13T15:31:36.552717Z","event_category":"case_decision","integrity_status":"confirmed"}}
đổi 1 ký tự → {"data":{"is_valid":false,"anchored_at":null,"event_category":null,"integrity_status":null}}
GET …/abc → 400
```

Web C-21: không gọi được API vì L11.

### 2.4 system_admin không đọc hồ sơ

**API** (tài khoản o3 chuyển sang `system_admin`, phạm vi `city`):

```
GET /admin/me → 200
GET /admin/cases → 403 PERMISSION_DENIED
GET /admin/cases/{id} → 403 PERMISSION_DENIED
GET /admin/cases/{id}/history → 403 PERMISSION_DENIED
GET /admin/cases/{id}/verification → 403 PERMISSION_DENIED
GET /admin/signing-requests/{id của GL01} → 404 NOT_FOUND
GET /admin/sync-errors → 403 ; /admin/parcels → 403 ; /admin/restrictions → 403
GET /admin/signer-bindings → 200 data len 3
GET /admin/audit-logs?target_id={id} → 200, 6 dòng, "details": {} (chỉ mã thao tác, không nội dung hồ sơ; system_admin có audit.read theo docs/06 dòng 147)
```

smoke 4b: `system_admin: GET /api/v1/admin/cases bị từ chối 403 ở transaction-service`.

**RLS, `svc_document`** (`rls4.log`):

| Ngữ cảnh | signing_request | signer_certificate_binding |
|---|---|---|
| Không đặt biến phiên | 0 | 0 |
| Công dân 1 | 3, của người khác 0 | 0 |
| Công dân 2 | 0 | — |
| GL01 | 7 | 1 |
| GL02 | 0 | 1 |
| system_admin | 0 | 3 |
| Giả `actor_kind=officer` với id công dân | 0 | — |
| GL02 `UPDATE` yêu cầu của GL01 | `UPDATE 0` | — |
| `row_security = off` | `ERROR:  query would be affected by row-level security policy for table "signing_request"` | — |

**RLS, `svc_transaction` trên `shared.transaction_case`** (`rls-tx.log`; tổng 5 hồ sơ, cả 5 thuộc GL00001):

| Ngữ cảnh | Kết quả |
|---|---|
| Không phiên | 0 |
| system_admin (`transaction_case`, `case_state_history`, `case_party`) | 0, 0, 0 |
| system_admin tự bật `can_view_case_content` | 0 |
| Cán bộ GL00001 | 5 |
| Cán bộ GL00002 | 0 |
| `row_security = off` | `ERROR:  query would be affected by row-level security policy for table "transaction_case"` |

### 2.5 QD-V1-01

Dữ liệu giả lập của verifier (`gia-lap-sync.sql`): lỗi `e1001` thuộc GL00001, `e1002` thuộc GL00002.

```
GET /admin/sync-errors → 200 [['1001', 'GL00001']]
GET e1002 (GL00002) → 404
POST e1002/resolve → 404
POST e1001/resolve → 200 {"data": {…, "admin_unit_code": "GL00001", "anchor": {… "status": "pending" …
```

CSDL:
- `1001|resolved|confirm_external|00000000-0000-4000-8000-0000000b0001`; `1002|open`.
- audit `sync_error.resolve|GL00001|sync_error_queue|batch|…0b0001|sync_error_resolution`.

### 2.6 Build, test, hợp đồng, make target

Mọi lệnh chạy tuần tự trước khi dựng stack.

**.NET**: `dotnet build -c Release --no-incremental` rồi `dotnet test -c Release --no-build`. Cả sáu bộ `0 Warning(s) 0 Error(s)`, mọi bộ test `Failed: 0`.

| Dự án | Passed |
|---|---|
| libs/dotnet | Time 9, Contracts.Grpc 3, Signing 92, Errors 68, Observability 21, DataScope 37, Outbox 40 |
| identity | Unit 59, Integration 71 |
| land-parcel | Unit 162, Integration 67 |
| transaction | Unit 344, Integration 95 |
| pricing | Unit 52, Integration 56 |
| document | Unit 238, Integration 122 |

**Go**: build, vet, `vet -tags integration`, `gofmt -l`, `test -race` và `-race -tags integration`.

```
libs/go build=0 vet=0 vet-integration=0 gofmt_files=0 test=0 ok=12 FAIL=0 | integration=0 ok=12 FAIL=0
services-go/blockchain … test=0 ok=16 FAIL=0 | integration=0 ok=17 FAIL=0
services-go/notification … test=0 ok=10 FAIL=0 | integration=0 ok=11 FAIL=0
services-go/integration-gateway … test=0 ok=15 FAIL=0 | integration=0 ok=16 FAIL=0
infra/mocks/{ca,ilis,sms,treasury,tsa,vneid,zalo} build=0 vet=0 gofmt_files=0 test=0 ok=1 FAIL=0
```

**Web**: `pnpm lint` exit 0 ("✔ No ESLint warnings or errors"); `typecheck` exit 0; `test` exit 0 (19 tệp, 337 test); `build:admin` exit 0; `build:citizen` exit 0.

**Hợp đồng**:

| Lệnh | Kết quả |
|---|---|
| `kiem-tra-ten.py` | exit 0, `TONG SO DINH DANH CON LECH: 0` |
| `kiem-tra-doi-chieu.py` | exit 0, `Tong: 235 duong dan o openapi.yaml`, `TONG SO CHO CON LECH: 0` |
| `kiem-tra-su-kien.py` | exit 0, 47 schema, `SẠCH` |
| `kiem-tra-enum.py` | exit 0, `Enum Postgres trong db/: 86`, `enum proto da doi chieu: 28`, `DAT … khong co district; khong co co bo qua ghi moc` |
| `kiem-tra-ghi-moc-tuc-thoi.py` | exit 0, `SACH` |
| `kiem-tra-openapi.py` | `TONG 235 duong dan, 258 thao tac`, `[SACH]` |
| `buf lint` | exit 0 |
| `buf breaking` so với `main` và với `ed99880` | exit 0 |
| `make gen-events-check` | "Cấu hình sự kiện khớp hợp đồng." |
| `gen-proto.sh --check` | "gen/proto khớp contracts/proto." |

Sinh lại hai bản gộp (`gop-schema.sh`, `gop-openapi.py`) không đổi tệp nào: `git status --short` rỗng.

**CSDL trống** (`postgis/postgis:16-3.4`):
- `Đã nạp 53 tệp migration, không lỗi.`
- `Số dòng ERROR: 166; kỳ vọng 166 (nguồn: specs/kiem-thu-rang-buoc.md) Đạt.`

Hai con số 53 migration và 166 ERROR khớp đúng con số trong báo cáo T2.C12. Kiểm thêm: bật lại mẫu `supplement_expired` bằng siêu người dùng → `ERROR: … violates check constraint "chk_reject_not_return_group"`.

**Make target**

| Lệnh | Kết quả |
|---|---|
| `make up-v2 COMPOSE_PROJECT=v2r4` | exit 0, ba lần dựng mới: `2m33s`, `1m38s`, `1m33s` |
| `make smoke-v2` | lần 1 exit 2 `85 đạt, 5 lỗi`; lần 2 exit 0 `97 đạt, 0 lỗi`; lần đầu trên stack mới thứ hai exit 0 `104 đạt, 0 lỗi, 1 chưa có` (L12) |
| `make gateway-route-test` | exit 0, `490 đạt, 0 lỗi, 26 chưa có`; cả 26 là reporting (`grep CHƯA CÓ \| grep -vc reporting` → 0) |
| `make gateway-test` | exit 0, `KẾT QUẢ: tất cả ĐẠT` |
| `make keycloak-test` | exit 0, `Kết quả: 67/67 đạt` (sau khi xoá tài khoản tạm của verifier) |

**Log không chứa dữ liệu cá nhân**: `grep -c -E "999000000002|999000000001|Nguyễn Văn A|Trần Thị B|eyJhbGci|CCCD:"` cho 0 dòng ở cả tám service:

| Service | Dòng khớp / tổng dòng log |
|---|---|
| identity | 0/3181 |
| land-parcel | 0/152 |
| transaction | 0/1025 |
| pricing | 0/2078 |
| document | 0/523 |
| blockchain | 0/127 |
| notification | 0/23 |
| integration-gateway | 0/6 |

### 2.7 Ràng buộc cứng

| Luật | Kết quả |
|---|---|
| 1. Không cấp huyện | Đạt. `grep -rniE "quận\|huyện\|district"` trong `web/src`, `services/*/src`, `services-go` chỉ ra chú thích "không có cấp huyện" |
| 2. Danh mục có phiên bản | Không đổi trong đợt |
| 3. iLIS là gốc | Đạt (2.5) |
| 4. VNeID duy nhất | Đạt. `grep 'type="password"' web/src` không ra gì. C-05 chỉ có VNeID và câu "Không có đăng nhập bằng mật khẩu" |
| 5. Sàn không là một bên | Không đổi |
| 6. Ghi mốc không tắt được | Đạt (2.2) |
| 7. Lý do từ chối theo mẫu | Đạt. Body chỉ nhận `reject_reason_code` và `signature`; trường lạ (`note`) → `400 VALIDATION_FAILED unknown_field` |
| 8. Không tải và không hiển thị giấy tờ nhân thân | Đạt. Danh mục `document-types` không có loại nhân thân. `web/src/features/admin/common/documents.ts` lọc tên CMND/CCCD/hộ khẩu. A-04 ghi "Giấy tờ nhân thân của các bên lấy từ VNeID, không hiển thị và không tải xuống ở đây" |
| 9. Quản trị không xem hồ sơ | Đạt (2.4) |
| 10. Phạm vi theo đơn vị | Đạt (2.4, 2.5) |
| 11. Chín service | Đạt |
| 12 / quy ước `rejected` ≠ `returned` | **Đạt (L10 đóng)**, chi tiết sau bảng |
| Không nhánh ký giả | Đạt. `grep -rniE "skipsignature\|AllowUnsigned\|FakeSign\|NoopSign\|DummySign\|signature.*(disable\|bypass)"` trong `libs/dotnet`, `services/*/src`, `services-go`, `libs/go`, `web/src` không ra gì |
| Điều 55 đúng 4 khoản | Đạt. `common.verification_condition_code` = `has_certificate, no_dispute, no_seizure, within_term`; "Không bị hạn chế quyền" tách ở khối kiểm bổ sung |
| 72 giờ | Đạt. `chk_dsr_deadline_hours CHECK (deadline_hours = 72)`, `chk_dsr_due_at` ở `db/identity/migrations/V001__init.sql:593-595`; không có cấu hình nào nới |

Chi tiết luật phân biệt `rejected`/`returned` (L10 đóng):
- Từ chối bằng `supplement_expired`, **ký thật** qua ca-mock → `422 CASE_REJECT_REASON_REQUIRED`, `issue: inactive`.
- Mã lạ → `422 … issue: unknown`.
- Sau cả hai lần, hồ sơ giữ `verifying` version 5. `audit_log` không có dòng `case.reject%`.
- `GET /admin/reject-reasons` không còn mẫu này.
- Không có endpoint cán bộ nào chuyển hồ sơ sang `returned`.

### 2.8 So màn hình với artboard

Không chụp được màn web thật có dữ liệu vì L11. Dưới đây so các ảnh T2.13e (MSW) trong `reports/screens/T2.13e/` với artboard.

**A-03 `a03-cho-tiep-nhan-1440.png` so với `CaseDetail.dc.html`**
- Có nút "Tiếp nhận hồ sơ" khi `submitted`, đúng docs/07 bản T2.C12. Artboard vẫn ghi "tiếp nhận tự động", CC-195 còn mở.
- Ở trạng thái `submitted`, panel Hành động hiện thêm "Yêu cầu bổ sung hồ sơ" và "Từ chối hồ sơ". Cần xác nhận hai nút này có nghiệp vụ ở bước 2: thiếu thành phần hoặc không thuộc thẩm quyền.
- Tiêu đề trang chi tiết vẫn là "Danh sách hồ sơ giao dịch" (như lần 3).
- Mã hồ sơ giả lập dạng `GL-HS-2026-0006`, khác dạng thật `CT-GL-901-xxx`. Chỉ lệch ở fixture MSW.

**A-04 `a04-cho-ket-luan-1440.png`, `a04-ket-luan-khoan-2-1440.png` so với `OfficerVerify.dc.html`**
- Khớp năm nút Duyệt hồ sơ / Yêu cầu bổ sung / Từ chối / Chuyển cán bộ / Ghi chú.
- Khớp bốn khoản và khối kiểm bổ sung tách riêng.
- Lệch nhãn trạng thái khoản 5: artboard "Chờ kiểm tra", web "Đang kiểm tra".
- Web không có "CMND_chu_so_huu.pdf" của artboard. Đúng luật 8 (P5-22).

**C-05 `c05-dang-nhap-tu-trang-can-phien.png` so với `Login.dc.html`**
- Artboard có ba phương thức: VNeID, "Chữ ký số / USB Token" (tổ chức), "Cổng Dịch vụ công quốc gia". Web chỉ có VNeID.
- Khớp khối "Không có đăng nhập bằng mật khẩu" và liên kết cổng quản trị nội bộ.

**C-10 (T2.13e `c10-giay-tiep-nhan-*`) so với `CitizenCaseDetail.dc.html`**
- Artboard liệt kê "Giấy tờ nhân thân hai bên — lấy tự động từ VNeID | Hợp lệ"; web không hiện dòng này.
- Nút "Tải giấy tiếp nhận" chỉ hiện khi đã phát hành, nên G2 cũ đã xử lý ở web.

---

## 3. Ghi nhận (G), không chặn

- **G-SR-UNVERIFIABLE** (hợp đồng QT-SR6/QT-SR10; web T2.13e)
  - Theo đường ký số web dùng (`POST /signing-requests` rồi thăm dò), chứng thư công dân không mang số định danh kết thúc ở `rejected`/`provider_mismatch`. Kết quả ghi nhận: `c1 sign: 201 rejected provider_mismatch signature_id=None`, sau đó nộp → `403 AUTH_SIGNATURE_REQUIRED`.
  - Đúng chữ QT-SR6. Nhưng câu riêng "Chứng thư số đã dùng để ký không mang số định danh cá nhân…" (`remoteSigning.ts:237`) chỉ hiện khi nộp bằng chữ ký lấy ngoài signing-request, tức đường mà web không dùng.
  - Công dân sẽ thấy câu `provider_mismatch` ("…không thuộc chứng thư của bạn…") thay vì hướng dẫn nộp tại quầy.
  - Ảnh T2.13e `c09-buoc-5-chung-thu-khong-mang-so-dinh-danh` dựng trên MSW nên không phản ánh đường thật.
- **G-VR4-DOTSEG** (web T2.13e)
  - Gọi thẳng hàm thật `safeReturnPath`, đóng gói từ `web/src/features/citizen/session/session.ts` bằng esbuild của dự án.
  - Mọi giá trị dưới đây về `/tong-quan`: `//evil.example/x`, `/\evil.example/x`, `https://evil.example/x`, `http:evil.example`, `javascript:alert(1)`, `%2F%2Fevil…` (sau giải mã tham số), `%2F%5Cevil`, `/\t/evil`, `/\n/evil`, `///evil`, `/dang-nhap`, `/%64ang-nhap`, `/DANG-NHAP`, chuỗi quá 512 ký tự.
  - `/%2F%2Fevil.example` và `/%5Cevil.example` được giữ nguyên nhưng phân giải thành `http://localhost:3000/%2F%2Fevil.example`, vẫn cùng origin. Đây không phải chuyển hướng mở.
  - `/.//evil.example` và `/..//evil.example` cũng được giữ nguyên và phân giải thành `http://localhost:3000//evil.example`, vẫn cùng origin.
  - Hàm trả **chuỗi gốc** thay vì đường dẫn đã chuẩn hoá. Kết quả là đường dẫn đích bắt đầu bằng `//` sau chuẩn hoá. Nên trả `url.pathname + url.search + url.hash`.
  - Chưa kiểm được đầu-cuối trên trình duyệt (L11).
- **G-SEC2 (CC-106)**: gRPC nội bộ chưa mTLS. Đã biết.
- **G-BATCH**: `case.verification_decide` (kết luận thủ công Điều 55) ghi mốc chế độ `batch`, đúng tập tức thời hiện hành theo `kiem-tra-ghi-moc-tuc-thoi.py`.
- **G-WHEN-PRESENT**: `Signatures:CitizenCertificateIdentity` nhận `when_present` (bỏ kiểm gắn, `not_checked_cc189`). Mặc định `required` trong `appsettings.json` và Compose không ghi đè. Đây là tham số QT-SIG6 hợp đồng cho phép, chờ CC-189. Bước (a), chặn chứng thư cán bộ, không có tham số bỏ.
- **Đã biết, không chặn** (theo lời giao):
  - .NET chưa đọc IP thật sau gateway; reporting thuộc Mốc 4 (route-test 26, smoke 1 chưa có); QD-AOT-01.
  - CC-103/169/176/189/190/192/193/194/195 áp đề xuất mặc định; CC-106.
  - C-18/C-19/C-20 chưa dựng; Idempotency của document giữ trong bộ nhớ.
  - Redirect URI cổng quản trị còn `/*`.
  - `/receive` không có Idempotency-Key, `PATCH verification` không có If-Match.
  - Artboard OfficerVerify có CMND (P5-22).

## 4. Cần sửa hợp đồng

1. **L11 — topology web và gateway.**
   - docs/07 mục 6.1 nói "cùng origin qua gateway", nhưng không tài liệu nào quy định thành phần nào phục vụ web cùng origin với `/api/v1` (ingress, tuyến APISIX tới web, hay CDN).
   - `.env.example` lại khai CORS cho web khác nguồn ở `localhost:3000`.
   - Cần chốt một trong hai rồi giao task:
     - (a) cùng nguồn: thêm ingress vào Compose và docs/02, docs/10;
     - (b) khác nguồn: client không gửi `credentials`, docs/04 mục 1.x ghi rõ API không dùng cookie, Keycloak `officer-portal` khai `webOrigins`.
2. **G-SR-UNVERIFIABLE**: QT-SR10 cần một `status_reason` riêng (ví dụ `signer_identity_unverifiable`) cho trường hợp chứng thư của yêu cầu ký không chứng minh được danh tính. Hiện trường hợp này bị gộp vào `provider_mismatch`, nên web không hiện được hướng dẫn đúng.
3. Artboard `CaseDetail.dc.html` "tiếp nhận tự động" vẫn chờ CC-195. Artboard `OfficerVerify.dc.html` có CMND (P5-22). Cả hai do chủ thiết kế quyết.

## 5. CẦN CHỐT gặp phải

- `CC-189`, `CC-192`, `CC-176`: chứng thư công dân và số định danh (G-WHEN-PRESENT, G-SR-UNVERIFIABLE).
- `CC-195`: tiếp nhận do cán bộ bấm hay tự động.
- `CC-169`, `CC-194`, `CC-193`, `CC-190`, `CC-103`: đang áp đề xuất, không gặp hành vi trái đề xuất.
- `CC-106`: mTLS nội bộ.
- `CC-167`: kiểm bổ sung không đạt thì chặn hay chỉ cảnh báo (`decisions.ts:156`).
- `T2.1`: tên cookie phiên, issuer cán bộ.

## 6. Vận hành và tệp

**Tệp tạo trong kho**
- `reports/V2-lan-4.md`.
- `reports/screens/V2-lan-4/`: `c05-dang-nhap-tu-trang-can-phien.png`, `c05-dang-nhap-khac-nguon-cors-chan.png`, `a01-dang-nhap-can-bo-khac-nguon.png`.
- Không sửa tệp nào khác.
- Thư mục build `web/.next-citizen`, `web/.next-admin` (không theo dõi bởi git) đang là bản build khác nguồn dùng để tái hiện L11. Chạy lại `pnpm build:citizen` và `pnpm build:admin` để về bản mặc định.

**Dựng stack.** Ba lần dựng `v2r4` mới. Lần thứ hai thử đổi origin web sang 3210 bằng biến môi trường shell. Không được: container đọc thẳng `env_file` `.env.example`, Keycloak báo 400. Verifier bỏ cách này, dựng lại nguyên bản. Không tạo `.env`.

**Dữ liệu giả lập của verifier**, chỉ nằm trong CSDL Compose `v2r4` và đã xoá cùng volume:
- lỗi đồng bộ `e1001`, `e1002`;
- hồ sơ CT-GL-901-004;
- tài khoản Keycloak tạm `v2r4-*`;
- officer tạm `v2r4-nobind-*`.

**Dọn dẹp**
- `make down-v2 COMPOSE_PROJECT=v2r4` exit 0 sau mỗi lần.
- Xoá container `v2r4-trust-init-run-*`, volume `v2r4_trust-bundle`, mạng còn lại. Cuối cùng `docker ps -a --filter name=v2r4` và `docker volume ls --filter name=v2r4` đều rỗng.
- Đã dừng các tiến trình `next-server` của verifier.
- Không chạm `deploy-web-1` hay container nào khác.

**Log chi tiết** ở `/tmp/claude-1000/s/278216883055/scratchpad/v2r4/` (thư mục tạm, có thể bị xoá):
- `smoke.log` (L12), `smoke2.log`, `smoke4.log`;
- `route.log`, `gw.log`, `kc.log`;
- `e2e-*.log`, `rls4.log`, `rls-tx.log`;
- `dn/summary.txt`, `go/summary.txt`, `web_*.log`, `contracts.log`, `buf.log`, `nap.log`, `rb.log`;
- `web/*.mjs`, `rd/test.mjs`.

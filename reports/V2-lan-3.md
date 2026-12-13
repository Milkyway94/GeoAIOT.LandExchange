# Nghiệm thu V2 lần 3 — Mốc 2, đợt 2c (docs/13 mục 13.8)

- Người nghiệm thu: subagent `verifier`. Không sửa mã, tài liệu hay hợp đồng; không commit.
- Nhánh `moc-2`, HEAD `ed99880` (merge m2/T2.5g). Các task hợp nhất từ lần 2: T2.7f, T2.19, T2.C11, T2.3f, T2.2h, T2.20, T2.13d, T2.5g.
- Dự án Compose `v2r3`, dev seed nguyên bản, không gắn tay tệp cấu hình nào. Ký thật qua `infra/mocks/ca`.
- Ảnh chụp: `reports/screens/V2-lan-3/` (38 ảnh). Đây là web thật, không MSW: `next start` bản build sản phẩm, gọi qua hai gateway APISIX.

## Kết luận: **KHÔNG ĐẠT**

Lỗi L4 và L5 của lần 2 đã được sửa:
- Dev seed gắn đúng chứng thư cán bộ (smoke 6d đạt 3/3).
- Cán bộ GL01 duyệt được hồ sơ bằng chữ ký ca-mock, cả qua API lẫn web.
- Web đã có đường ký số ở C-09 bước 5 và UI-11.

Còn sáu lỗi chặn. Một lỗi là luật cứng: L10, phân biệt `rejected`/`returned`. Năm lỗi còn lại làm luồng đầu-cuối không chạy được nguyên bản (tiêu chí 1 và 6):
- L1: smoke-v2 mục 6c đỏ.
- L6: công dân không đăng nhập được trên web.
- L7: web không có thao tác tiếp nhận.
- L8: web không có thao tác kết luận thủ công Điều 55.
- L9: không chặn ở mức lỗi, đã hạ xuống ghi nhận G-SEC1, lý do ở mục 3.

---

## 1. Lỗi chặn (L)

### L1 — smoke-v2 mục 6c đỏ: hồ sơ thiếu bên nhận (T2.20)

`make smoke-v2 COMPOSE_PROJECT=v2r3` → exit 2:

```
[LỖI] POST /api/v1/cases/{id}/submit với chữ ký ca-mock: 200, submitted — 422 {'error': {'code': 'CASE_PARTY_ROLE_MISSING', 'message': 'Hồ sơ còn thiếu bên tham gia bắt buộc theo hình thức giao dịch.', ...
Kết quả: 74 đạt, 1 lỗi, 1 chưa có
```

- Nguyên nhân: mục 6c của `infra/compose/scripts/smoke-v2.py` chỉ PATCH `declared_price_vnd`, không thêm bên `transferee`.
- `shared.check_case_submit_requirements` buộc hồ sơ chuyển nhượng có đủ hai vai. Ràng buộc này đúng hợp đồng.
- Verifier chạy lại cùng luồng và có thêm PATCH bên nhận (CCCD giả lập 999000000002). Kết quả: nộp 200, tiếp nhận 200, nhận xử lý 200, duyệt 200 `published`. Như vậy chỉ script hỏng, sản phẩm không lỗi ở đây.
- Tái hiện: `make up-v2 COMPOSE_PROJECT=v2r3 && make smoke-v2 COMPOSE_PROJECT=v2r3`.

### L6 — Công dân không đăng nhập được trên web với Compose nguyên bản (web T2.8 và cấu hình Compose/identity T2.16/T2.20)

- Web gửi `redirect_uri=http://localhost:3000/dang-nhap/xu-ly?quay_lai=...` (`web/src/features/login/VneidLoginButton.tsx:23-24`).
- identity-service so khớp tuyệt đối với `AllowedRedirectUris` (`services/identity/src/Identity.Application/Citizens.cs:110-115`).
- Compose chỉ cho phép một giá trị (`infra/compose/docker-compose.yml:475`):
  `Gddd__CitizenLogin__AllowedRedirectUris__0: "${KC_WEB_ORIGIN:-http://localhost:3000}/auth/callback"`.
- Kết quả: `GET /api/v1/auth/vneid/authorize-url?redirect_uri=...dang-nhap/xu-ly...` → `400 VALIDATION_FAILED`, `details[].issue = not_allowed`, field `redirect_uri`.
- Hai đầu không khớp nhau, cả về đường dẫn lẫn tham số truy vấn.
- Verifier đi tiếp bằng đường vòng ở proxy kiểm thử: đổi `redirect_uri` thành `/auth/callback`, rồi chuyển `/auth/callback` về `/dang-nhap/xu-ly`. Mọi bước sau đều chạy trên mã sản phẩm không sửa.
- Tái hiện: `make up-v2`. Build web với `pnpm build:citizen` rồi chạy `next start -p 3000`. Bấm "Đăng nhập bằng VNeID" ở `/dang-nhap` → trang báo lỗi 400.

### L7 — Cổng quản trị không có thao tác "Tiếp nhận" (web T2.9; hợp đồng docs/07)

- Hồ sơ vừa nộp ở trạng thái `submitted`, chỉ chuyển sang `received` qua `POST /api/v1/admin/cases/{id}/receive` (quyền `case.intake`).
- Web không gọi endpoint này ở đâu: `grep -rn "/receive" web/src` không có kết quả.
- Màn A-03/A-04 của CT-GL-901-005 khi `submitted` chỉ hiện thông tin, không có nút nào (ảnh `a03-CT-GL-901-005-da-gui-khong-co-tiep-nhan.png`, `a04-CT-GL-901-005-da-gui.png`).
- docs/07 cũng không giao thao tác này cho màn nào: hàng A-03 (dòng 516) không có `case.intake`.
- Artboard `CaseDetail.dc.html` ghi "tiếp nhận tự động, phân công cán bộ theo địa bàn", tức thiết kế giả định tiếp nhận tự động, trong khi transaction-service cần cán bộ gọi tay. Xem mục 4.
- Verifier đi tiếp bằng `page.evaluate` gọi `/receive` → 200.
- Tái hiện: nộp một hồ sơ qua web, đăng nhập cán bộ GL01, mở `/admin/ho-so/<id>` → không có cách chuyển sang `received`. Nút "Nhận hồ sơ để xác thực" chỉ dùng được sau khi đã tiếp nhận.

### L8 — Cổng quản trị chặn nút Duyệt nhưng không có cách kết luận thủ công khoản Điều 55 (web T2.9/T2.13d)

- Trên thửa giả lập không có dữ liệu tranh chấp hoặc kê biên, precheck trả 2/4 khoản `manual_check`.
- `approveGate` tắt nút duyệt và ghi "Còn 2 khoản Điều 55 chờ kết luận thủ công".
- A-04 không gọi `PATCH /api/v1/admin/cases/{id}/verification/{condition_code}` (docs/07 dòng 618/634 giao thao tác này cho A-04): `grep -rn "verification/" web/src/features/admin` không có lời gọi PATCH.
- Artboard `OfficerVerify.dc.html` ghi khoản 5 "chờ xác nhận thủ công", nên thiết kế có thao tác xác nhận.
- Ảnh: `a04-xac-thuc-dang-xac-thuc.png`.
- Verifier đi tiếp bằng PATCH qua `page.evaluate` → 200. Sau đó UI-11 duyệt được.
- Tái hiện: như L7, sau khi nhận xử lý thì mở tab xác thực → nút "Duyệt" bị tắt, không có điều khiển kết luận.

### L10 — Luật cứng: từ chối được bằng lý do "Quá hạn bổ sung hồ sơ" (hợp đồng `db/transaction`, docs/03; transaction-service; web T2.9)

- CLAUDE.md quy định: `returned` là trả lại vì quá hạn bổ sung, `rejected` là từ chối về nội dung và có quyền khiếu nại 30 ngày.
- Seed `db/transaction/migrations/V001__init.sql:1029` có `('supplement_expired', 'Quá hạn bổ sung hồ sơ', ...)` trong `reject_reason`. docs/03:417 cũng liệt kê mã này.
- Hộp thoại từ chối liệt kê lý do này cùng câu "Đây không phải trả lại..." (ảnh `ui11-tu-choi-mau-ly-do.png`).
- Kết quả thực tế: hồ sơ CT-GL-902-001 (DỮ LIỆU GIẢ LẬP CỦA VERIFIER), GL01 ký qua ca-mock rồi `POST /admin/cases/{id}/reject` với `reject_reason_code: supplement_expired` →
  ```
  reject HTTP 200 {"data":{...,"case_code":"CT-GL-902-001","state":"rejected",...,"reject_reason":{"code":"supplement_expired","name":"Quá hạn bổ sung hồ sơ",...},"appeal":{"is_appealable":true,"appeal_days":30,...
  ```
- Một hồ sơ quá hạn bổ sung đã thành `rejected`, có quyền khiếu nại. Đây đúng là lẫn hai trạng thái mà luật cấm.
- Tái hiện:
  1. Nạp dữ liệu giả lập GL-000401.
  2. Công dân nộp hồ sơ, cán bộ tiếp nhận và nhận xử lý.
  3. Gọi `POST /api/v1/admin/signing-requests` (đối tượng reject) rồi `POST /api/v1/admin/cases/{id}/reject` với `{"reject_reason_code":"supplement_expired","signature":...}` → 200 `rejected`.
- Phần không lỗi: lý do tự do vẫn bị chặn. `reason_text` → `400 VALIDATION_FAILED unknown_field`, đạt luật 7.

---

## 2. Tiêu chí nghiệm thu

| # | Tiêu chí | Kết quả |
|---|---|---|
| 1 | Luồng đầu-cuối qua gateway, ký thật | API: **đạt** khi có bên nhận (verifier), smoke 6c **đỏ** (L1). Web: **không đạt** nguyên bản (L6, L7, L8); chạy hết được khi có ba đường vòng |
| 2 | Không tắt được ghi mốc; TSA dừng/khôi phục | **Đạt** |
| 3 | Tra mã xác minh thật qua gateway và web | **Đạt** |
| 4 | system_admin không đọc hồ sơ; người ký khác không đọc yêu cầu ký | **Đạt** |
| 5 | QD-V1-01 | **Đạt** |
| 6 | Build/test toàn bộ và các make target | Build/test **đạt**; `smoke-v2` **đỏ** (L1) |
| 7 | Mười hai ràng buộc cứng | **Vi phạm** luật phân biệt rejected/returned (L10); các luật còn lại đạt |
| 8 | Màn hình so artboard | Có lệch, liệt kê ở mục 2.8 |

### 2.1 Luồng đầu-cuối

**API (verifier, `e2e3.py`, hồ sơ CT-GL-901-003, thửa GL-000003)**
- Công dân 1 nộp kèm chữ ký ca-mock của công dân 2 → `403 AUTH_SIGNATURE_INVALID`, `details[].issue = signer_mismatch`.
- Công dân 1 `GET /signing-requests/{id của công dân 2}` → `404 NOT_FOUND`.
- Nộp bằng chữ ký của chính mình → 200 `submitted`.
- Cán bộ GL01 gọi `/admin/cases` trước `/admin/me` → 401 `AUTH_REQUIRED`. Sau khi gọi `/admin/me`: receive 200, claim 200.
- Cán bộ chưa khai chứng thư:
  ```
  POST /admin/signing-requests → HTTP 422 {"error": {"code": "SIGNER_CERTIFICATE_NOT_REGISTERED", ... "details": [{"field": "signer", "issue": "no_active_binding", ...
  GET /admin/signer-bindings → HTTP 200 {"data": [], ...
  ```
- GL01 duyệt bằng chữ ký của công dân → `403 AUTH_SIGNATURE_INVALID signer_mismatch`.
- GL01 đọc yêu cầu ký của công dân → 404. Cán bộ khác đọc yêu cầu ký của GL01 → 404.
- GL01 duyệt bằng chữ ký của chính mình (7a0001) → 200 `published`.

**Web, hồ sơ CT-GL-901-005 trên thửa GL-000002**
- Công dân: bước 1–4 chạy được. PATCH 200, precheck 2/4, tải bốn tệp 201.
- Bước 5 với từng kịch bản ca-mock:
  - Lúc chờ: hiện "Đang chờ xác nhận trên ứng dụng ký số … Thời gian còn lại 4:59" (`c09-buoc-5-cho-ky-*.png`).
  - `sign_declined`: "Chưa ký được — Yêu cầu ký đã bị từ chối trên ứng dụng ký số…", có nút "Ký lại và gửi", dữ liệu giữ nguyên.
  - `sign_provider_rejected`: "Nhà cung cấp dịch vụ ký số từ chối yêu cầu ký…".
  - `sign_expired`: "Yêu cầu ký đã hết hạn mà chưa được xác nhận trên ứng dụng ký số. Có thể ký lại bằng một yêu cầu mới. Dữ liệu đã nhập được giữ nguyên." (`c09-buoc-5-ket-qua-sign_expired.png`).
  - `normal`: "Đã gửi hồ sơ CT-GL-901-005", submit 200.
- Cán bộ:
  - Đăng nhập mật khẩu + TOTP chạy được.
  - Tiếp nhận: dùng đường vòng L7.
  - "Nhận hồ sơ để xác thực" → 200.
  - Kết luận thủ công: dùng đường vòng L8.
  - UI-11 `sign_declined` → báo lỗi, hộp thoại giữ nguyên (`ui11-duyet-ket-qua-sign_declined.png`).
  - UI-11 `normal` → duyệt 200 `published`, hiện "Ghi mốc sổ cái: đang chờ ghi mốc…" (`ui11-duyet-ket-qua-normal.png`).
- Cán bộ chưa khai chứng thư bấm UI-11 → 422. Web hiện "Chưa có chứng thư số để ký — … Đề nghị quản trị hệ thống khai chứng thư… Dữ liệu đã nhập được giữ nguyên." (`ui11-duyet-ket-qua-normal-chua-khai-chung-thu.png`).
- Lịch sử hồ sơ:
  - `submit` (citizen, có chữ ký).
  - `receive` (receiving_officer).
  - `assign`.
  - `approve` (verification_officer, chữ ký `d4e66166…`).

### 2.2 Không tắt được ghi mốc

- 12:55:22 UTC: dừng TSA.
- 12:55:24: duyệt CT-GL-901-003 → 200 `published`.
  - `blockchain.audit_log`: dòng `case.approve`, `anchor_mode = immediate`, ghi lúc 12:55:24.99.
  - `transaction_hash_chain` seq 8 ghi, chưa có tsa_token.
  - Anchor ở `pending`, `blockchain.verification_code` có 0 dòng.
  - Công dân thấy `decision_anchor {"status":"pending","verification_code":null}`.
  - Màn admin hiện "Đang chờ ghi mốc" (`a03-ho-so-CT-GL-901-003-tsa-dung-cho-ghi-moc.png`). Không có mã giả.
- Log blockchain-service: "chưa đóng được dấu thời gian mức lô, sẽ thử lại".
- 13:01:36: lô batch `5964e913` tạo ra, ở `pending`.
- 13:08:14: bật lại TSA. Cả hai anchor `confirmed` lúc 13:08:14.96, có `tsa_timestamp`, sinh 4 mã.
- Kiểm tĩnh: không có cờ, biến môi trường hay nhánh mã nào bỏ qua ghi mốc. `grep -rn "ANCHOR_DISABLE|ANCHOR_ENABLED|LEDGER_SKIP|SkipAnchor|DisableAnchor"` chỉ ra `config_test.go`, đó là test khẳng định không có cờ.
- `kiem-tra-ghi-moc-tuc-thoi.py`: năm dòng `[KHOP]`, `KET QUA: SACH`.

### 2.3 Tra mã xác minh

**Qua gateway**
- Mã `B8cOn3TDN_CZwVrGoyAvRg` → `200 is_valid true`, `case_decision`, `confirmed`.
- Đổi một ký tự → `is_valid false`, các trường còn lại null.
- `abc` → 400.

**Qua web**
- C-21 với mã thật `TN6nFihdc9TpHJQqDAmXog`: "Mã xác minh hợp lệ … Thời điểm ghi mốc 13/12/2026 20:17 · Quyết định xử lý hồ sơ · Khớp" (`c21-tra-ma-that.png`).
- Mã sai: "Không tìm thấy mã TN6nFi••••mXoA" (`c21-tra-ma-sai.png`).
- C-04 và C-10 hiện mã thật (`c04-tin-rao-that.png`, `c10-ho-so-cong-dan-da-cong-bo.png`).
- Tin công khai: `article55_passed_count 4`.

### 2.4 Tách quyền system_admin và quyền đọc yêu cầu ký

**API**: tài khoản system_admin, phạm vi city, đăng nhập qua phiên web (`e2e-sysadmin.log`):

```
GET /admin/me → 200 data
GET /admin/cases → 403 PERMISSION_DENIED
GET /admin/cases/01a26f7f-…/history → 403 PERMISSION_DENIED
GET /admin/cases/01a26f7f-…/verification → 403 PERMISSION_DENIED
GET /admin/signing-requests/01a26f78-… → 404 NOT_FOUND
GET /admin/sync-errors → 403 PERMISSION_DENIED
GET /admin/parcels → 403 PERMISSION_DENIED
GET /admin/restrictions → 403 PERMISSION_DENIED
GET /admin/signer-bindings → 200 data[3]
POST /admin/signer-bindings (tự khai cho chính mình) → 403 PERMISSION_DENIED "Không được tự khai chứng thư số cho chính mình."
POST /admin/signer-bindings (tài khoản ký đã gắn cho GL 01) → 409 CONFLICT_DUPLICATE certificate_serial already_bound
POST /admin/signer-bindings (chứng thư đã thu hồi) → 422 SIGNER_CERTIFICATE_NOT_REGISTERED
POST /admin/signer-bindings (tài khoản không có) → 422 SIGNER_CERTIFICATE_NOT_REGISTERED
```

- Web: `/admin/ho-so` hiện "Bạn không có quyền vào màn “Danh sách hồ sơ giao dịch”" (`a02-ho-so-system-admin.png`).
- A-08 khai và thu hồi chứng thư hiển thị đủ số sê-ri, tổ chức cấp, hiệu lực và căn cứ (`a08-chung-thu-gl01.png`).

**RLS**, đăng nhập bằng `svc_document`, hai bảng mới (`rls3.log`):

| Ngữ cảnh | Kết quả |
|---|---|
| Không đặt biến phiên | 0/0 |
| Công dân 1 | 6 yêu cầu ký, 0 của người khác; binding 0 |
| Công dân 2 | 1 yêu cầu ký |
| GL01 | sr 1, scb 1 |
| GL02 | sr 0, scb 1 |
| system_admin | sr 0, scb 3 |
| Giả `actor_kind=officer` với id công dân | 0 |
| GL02 UPDATE yêu cầu của GL01 | UPDATE 0 |
| `row_security=off` | ERROR policy |

**RLS**, `svc_transaction` trên `transaction_case`:

| Ngữ cảnh | Kết quả |
|---|---|
| Không phiên | 0 |
| system_admin | 0 |
| system_admin tự bật `can_view_case_content` | 0 |
| GL00001 | 6 |
| GL00002 | 0 |
| `row_security=off` | ERROR |

### 2.5 QD-V1-01

Dữ liệu giả lập của verifier: lỗi `e1001` thuộc GL00001, lỗi `e1002` thuộc GL00002 trên thửa GL-000201. Cán bộ GL01 có quyền `parcel.sync.resolve`, phạm vi GL00001 (`e2e-sync.log`):

```
GET /admin/sync-errors → 200 [["1001","GL00001"]]
GET e1002 (GL00002) → 404
POST e1002/resolve → 404
POST e1001/resolve → 200 {"data":{...,"admin_unit_code":"GL00001","anchor":{...,"status":"pending",...}
```

CSDL:
- `1001|resolved|confirm_external|00000000-0000-4000-8000-0000000b0001`; `1002|open`.
- audit `sync_error.resolve|GL00001|sync_error_resolution|batch|…0b0001`.
- Màn A-11 chỉ hiện một bản ghi thuộc GL00001 (`a11-tich-hop-hang-doi-gl01.png`).

### 2.6 Build, test, hợp đồng, make target

Mọi lệnh chạy tuần tự sau khi đã dừng stack.

**.NET**: `dotnet build -c Release --no-incremental` và `dotnet test -c Release --no-build`. Mọi build `0 Warning(s) 0 Error(s)`.

| Dự án | Kết quả test |
|---|---|
| libs/dotnet | Contracts.Grpc 3, Time 9, Errors 68, Signing 92, Observability 21, DataScope 37, Outbox 40 — mọi bộ `Failed: 0` |
| identity | Unit 59, Integration 71 |
| land-parcel | Unit 162, Integration 67 |
| transaction | Unit 344, Integration 89 |
| pricing | Unit 52, Integration 56 |
| document | Unit 208, Integration 118 |

LandParcel.IntegrationTests chạy lại 5 lần, cả 5 lần `Passed: 67`.

**Go**: build, vet, `vet -tags integration`, `gofmt -l`, `test -race` và `-race -tags integration`.

```
libs/go build=0 vet=0 vet-integration=0 gofmt_files=0 test=0 ok=12 FAIL=0 | integration=0 ok=12 FAIL=0
services-go/blockchain ... test=0 ok=16 FAIL=0 | integration=0 ok=17 FAIL=0
services-go/notification ... test=0 ok=10 FAIL=0 | integration=0 ok=11 FAIL=0
services-go/integration-gateway ... test=0 ok=15 FAIL=0 | integration=0 ok=16 FAIL=0
infra/mocks/{ca,ilis,sms,treasury,tsa,vneid,zalo} build=0 vet=0 gofmt_files=0 test=0 ok=1 FAIL=0 (mỗi mock)
```

**Web**

| Lệnh | Kết quả |
|---|---|
| `pnpm lint` | exit 0 ("✔ No ESLint warnings or errors") |
| `pnpm typecheck` | exit 0 |
| `pnpm test` | exit 0 ("Test Files 17 passed (17)", "Tests 291 passed (291)") |
| `pnpm build:admin` | exit 0 |
| `pnpm build:citizen` | exit 0 |

**Hợp đồng**: mọi lệnh thoát 0.

| Lệnh | Kết quả |
|---|---|
| `kiem-tra-ten.py` | `TONG SO DINH DANH CON LECH: 0` |
| `kiem-tra-doi-chieu.py` | `Tong: 235 duong dan o openapi.yaml`, `TONG SO CHO CON LECH: 0` |
| `kiem-tra-su-kien.py` | 47 schema, `SẠCH` |
| `kiem-tra-enum.py` | `Enum Postgres trong db/: 86`, `enum proto da doi chieu: 28`, `DAT` |
| `kiem-tra-ghi-moc-tuc-thoi.py` | `SACH` |
| `kiem-tra-openapi.py` | `TONG 235 duong dan, 258 thao tac`, `[SACH]` |
| `buf lint` | exit 0 |
| `buf breaking --against main` | exit 0 |
| `make gen-events-check` | "Cấu hình sự kiện khớp hợp đồng." |
| `gen-proto.sh --check` | "gen/proto khớp contracts/proto." |

Sinh lại hai bản gộp không đổi tệp nào: `git status --short specs/` rỗng.

**CSDL trống** (`postgis/postgis:16-3.4`):
- `nap-thu.sh` → "Đã nạp 52 tệp migration, không lỗi."
- `dem-loi-rang-buoc.py` → "Số dòng ERROR: 160; kỳ vọng 160 … Đạt."

**Make target**

| Lệnh | Kết quả |
|---|---|
| `make up-v2 COMPOSE_PROJECT=v2r3 WAIT_TIMEOUT=1200` | exit 0, `real 7m38.706s` |
| `make gateway-route-test` | `490 đạt, 0 lỗi, 26 chưa có` (cả 26 là reporting, Mốc 4); tuyến ký số định tuyến đúng |
| `make gateway-test` | `KẾT QUẢ: tất cả ĐẠT` |
| `make keycloak-test` lần 1 | `62/63` — `[LỖI] không có tài khoản cán bộ cài sẵn (AC-069)`, vì năm tài khoản tạm của verifier còn trong realm. Lỗi do verifier gây ra, không phải sản phẩm |
| `make keycloak-test` lần 2, sau khi xoá tài khoản tạm | exit 0, `Kết quả: 63/63 đạt` |
| `make smoke-v2` | exit 2, `74 đạt, 1 lỗi, 1 chưa có` (L1) |

**Log không chứa dữ liệu cá nhân**: `grep -c -E "999000000002|999000000001|Nguyễn Văn A|Trần Thị B|eyJhbGci|CCCD:"` cho 0 dòng ở cả tám service:

| Service | Dòng khớp / tổng dòng log |
|---|---|
| identity | 0/7066 |
| land-parcel | 0/333 |
| transaction | 0/1841 |
| pricing | 0/4274 |
| document | 0/2055 |
| blockchain | 0/821 |
| notification | 0/31 |
| integration-gateway | 0/32 |

### 2.7 Ràng buộc cứng

| Luật | Kết quả |
|---|---|
| 1. Không cấp huyện | Đạt. grep `quận|huyện|district` trong `web/src`, `services`, `services-go` chỉ ra chú thích và test |
| 2. Danh mục có phiên bản | Không đổi trong đợt |
| 3. iLIS là gốc | Đạt. Lỗi đồng bộ vào hàng đợi, cán bộ quyết (2.5) |
| 4. VNeID duy nhất | Đạt. Web không có `type="password"`. Đăng nhập công dân hỏng vì L6, nhưng không có đường thay thế |
| 5. Sàn không là một bên | Đạt. Web ghi "Sàn không phải một bên của hợp đồng và không bảo lãnh thanh toán" |
| 6. Ghi mốc không tắt được | Đạt (2.2) |
| 7. Lý do từ chối theo mẫu | Đạt. Hộp thoại có 9 lý do dạng radio; `reason_text` → 400 |
| 8. Không tải giấy tờ nhân thân | Đạt. Không có ô tải căn cước; giao diện chỉ có câu "không cần tải căn cước" |
| 9. Quản trị không xem hồ sơ | Đạt ở API và RLS (2.4) |
| 10. Phạm vi theo đơn vị | Đạt (2.4, 2.5) |
| 11. Chín service | Đạt. Không thêm service |
| Phân biệt `rejected`/`returned` | **Vi phạm — L10** |
| Không nhánh ký giả | Đạt. grep `skipsignature|AllowUnsigned|signature.*(disable|bypass|optional)` trong `services/*/src`, `services-go`, `libs/dotnet` chỉ ra `RequireSignature` (bắt buộc chữ ký) ở land-parcel. Transport web không có bộ ký giả |

### 2.8 So màn hình với artboard

**C-09 bước 1–5 so với `SubmitTransaction.dc.html`**
- Nhãn năm bước khác nhau:
  - Artboard: "Chọn thửa đất / Thông tin giao dịch / Giấy tờ kèm theo / Xem lại & phí / Ký số và gửi".
  - Web: "Thửa đất và hình thức / Giá và điều kiện / Giấy tờ / Kiểm tra và phí / Ký số và gửi".
- Khối "Phí và thuế tạm tính" trên web báo lỗi "Không tìm thấy đối tượng": `fee-estimate` 404, xem G-FEE.
- Web thiếu khối "Thời gian dự kiến" của artboard.
- Hình thức thanh toán: artboard ghi "Chuyển khoản qua sàn (khuyến nghị)", web ghi "Đặt cọc qua tài khoản tạm giữ tại Kho bạc". Bản web đúng luật 5 hơn.
- Điều 55: artboard hiện 4/4 đạt, web hiện 2/4 cùng hai khoản "Chưa xác định, cán bộ kiểm thủ công". Đây là dữ liệu giả lập, không phải lệch. Khoản 5 ghi đúng là kiểm bổ sung.

**A-04 so với `OfficerVerify.dc.html`**
- Artboard có thao tác xác nhận thủ công cho khoản "chờ xác nhận thủ công"; web không có (L8).
- Artboard đặt năm nút "Duyệt hồ sơ", "Yêu cầu bổ sung", "Từ chối", "Chuyển cán bộ", "Ghi chú" cạnh nhau ở A-04. Web có Duyệt, Từ chối, Yêu cầu bổ sung ở A-04; "Chuyển cán bộ" nằm ở hộp thoại phân công (`AssignDialogs.tsx`); không thấy "Ghi chú" riêng.
- Artboard liệt kê "CMND_chu_so_huu.pdf" trong tài liệu, trái luật 8. Web đúng khi không có mục này (xem mục 4).

**A-03 so với `CaseDetail.dc.html`**
- Artboard giả định "tiếp nhận tự động", backend cần thao tác tay (L7).
- Trang chi tiết dùng tiêu đề "Danh sách hồ sơ giao dịch".
- Cột "Chữ ký số" hiện "Không hợp lệ" cho PDF không ký. Artboard dùng "Hợp lệ"/trống.
- Mục "Nhật ký xử lý" thiếu tên hành động.

**C-10 so với `CitizenCaseDetail.dc.html`**
- Ô "Nơi tiếp nhận" hiện "—".
- Có nút "Tải giấy tiếp nhận" trong khi `intake-receipt` trả `404 not_generated` (G2 cũ).

**C-21, C-04, A-08**: khớp trường và trạng thái chính. A-08 có thêm khối "Chứng thư" theo CC-169.

---

## 3. Ghi nhận (G), không chặn

- **G-SEC1 (bảo mật, T2.C11 / document T2.5g)**
  - Hồ sơ CT-GL-902-001: công dân 1 nộp kèm chữ ký của **cán bộ GL01** (chứng thư 7a0001, không mang số định danh) → `200 accepted`, evidence `signer_binding = not_checked_cc189`.
  - Hành vi này đúng nguyên văn QT-SIG6 (docs/04:1447, nhánh "chứng thư không mang số định danh … không kiểm gắn") và CC-189 đang áp đề xuất mặc định, nên không xếp L.
  - Hậu quả: bất kỳ chứng thư nào không mang CCCD đều dùng được làm chữ ký công dân, kể cả chứng thư đã khai cho một cán bộ.
  - Phải đóng trước môi trường thật. Đề xuất ở mục 4.
  - Tái hiện: GL01 `POST /admin/signing-requests` đối tượng submit của hồ sơ công dân → lấy `signature_id` → công dân `POST /cases/{id}/submit` với chữ ký đó → 200.
- **G-SEC2 (CC-106)**: gRPC nội bộ chưa mTLS. `GetCitizenSignerIdentity` trả số định danh cho mọi bên gọi trong mạng cụm. Đã biết; phải đóng trước môi trường thật.
- **G2**: `GET /cases/{id}/intake-receipt` → `404 not_generated`, nhưng C-10 vẫn hiện nút tải.
- **G-FEE**: `GET /cases/{id}/fee-estimate` → 404, vì transaction-service chưa có endpoint. Khối phí ở C-09 báo lỗi.
- **G-MKT**: `market-prices` → 503 (reporting thuộc Mốc 4).
- **G-SEED**: dev seed để trống `national_id_hash` của chủ sử dụng giả lập, nên QT-P1a không tự gắn được. Smoke-v2 và verifier đều phải UPDATE `parcel_owner.citizen_id` bằng SQL. GL-000003 không có vùng giá nên `reference_price` là null.
- **G-ME**: cán bộ gọi API trước `/admin/me` nhận 401. Web tự gọi `/admin/me` nên người dùng không thấy lỗi này.
- **G-APPROVE-NOTE**: duyệt trên web xoá `evidence_note` đã ghi khi kết luận thủ công.
- **G-BATCH**: `case.verification_decide` và `sync_error.resolve` ghi mốc ở chế độ batch. Theo `kiem-tra-ghi-moc-tuc-thoi.py` đây là đúng tập tức thời hiện hành.
- **G-REASSIGN**: GL01 từ chối được hồ sơ đang giao cho cán bộ khác cùng đơn vị. Cần xác nhận với docs/06.
- **G-CFG**: `services/document/src/Document.Api/appsettings.json` đặt sẵn `RemoteSigningUrl = http://ca-mock:8080` trong appsettings gốc. Môi trường thật phải ghi đè.
- **Đã biết, không chặn**:
  - .NET chưa đọc IP thật sau gateway.
  - reporting thuộc Mốc 4.
  - QD-AOT-01.
  - Idempotency của document giữ trong bộ nhớ (T2.6-IDEMPOTENCY-STORE).
  - C-18/C-19/C-20 chưa dựng màn.
  - Giới hạn đăng nhập cán bộ 60 lượt/15 phút. Không gặp 429 trong lượt kiểm: `grep -c " 429 "` trên log gateway-admin cho 0.

---

## 4. Cần sửa hợp đồng

1. **L10**:
   - Bỏ `supplement_expired` khỏi seed `transaction.reject_reason` (`db/transaction/migrations/V001__init.sql:1029`) bằng migration mới đánh dấu ngừng dùng, không sửa migration cũ.
   - Bỏ mã này khỏi ví dụ ở docs/03:417.
   - Thêm quy tắc ở docs/04: transaction-service từ chối mã lý do thuộc nhóm "trả lại".
   - Quá hạn bổ sung đi đường `returned`.
2. **L7**: docs/07 chưa giao thao tác `case.intake` (`POST /admin/cases/{id}/receive`) cho màn nào. Artboard CaseDetail lại ghi "tiếp nhận tự động". Cần chốt một trong hai:
   - tiếp nhận tự động, thì backend tự chuyển `submitted → received`;
   - hoặc có nút Tiếp nhận ở A-03/A-04, thì thêm vào bảng A-03 hoặc A-04.
3. **L6**: docs/04 hoặc docs/05 cần ghi một giá trị `redirect_uri` đăng nhập công dân duy nhất, cùng cách mang đích quay lại. Ví dụ: `state` phía máy chủ thay vì tham số truy vấn, vì identity so khớp tuyệt đối.
4. **G-SEC1**: sửa QT-SIG6 nhánh công dân. Tối thiểu phải từ chối chứng thư đang có dòng `signer_certificate_binding` `active` của một cán bộ. Tốt hơn là chốt CC-189: công dân bắt buộc chứng thư mang số định danh.
5. Artboard `OfficerVerify.dc.html` liệt kê "CMND_chu_so_huu.pdf", trái luật 8. Cần sửa artboard; chủ thiết kế quyết.
6. Dev seed (`infra/compose/gia-lap/du-lieu-gia-lap.sql`) nên có `national_id_hash` giả lập khớp công dân VNeID giả lập để QT-P1a chạy được mà không cần SQL tay. Tệp không thuộc hợp đồng; giao task Compose.

## 5. CẦN CHỐT gặp phải

- `CC-189`, `CC-176`, `CC-192`: dạng số định danh trong chứng thư và nhánh không kiểm gắn (G-SEC1).
- `CC-169`: ký từ xa là đường ký chính. Đang áp đề xuất.
- `CC-194`, `CC-193`, `CC-190`, `CC-103`: đang áp đề xuất mặc định. Không gặp hành vi trái đề xuất.
- `CC-106`: mTLS nội bộ (G-SEC2).
- `T2.6-IDEMPOTENCY-STORE`, `T2.5-DOCTYPE-PERMISSION`: còn mở.
- `GDDD_ANCHOR_BATCH_INTERVAL_SECONDS=600`: chu kỳ lô theo mặc định tài liệu.

## 6. Vận hành và tệp

**Tệp tạo trong kho**
- `reports/V2-lan-3.md`.
- `reports/screens/V2-lan-3/*.png` (38 ảnh).
- Không sửa tệp nào khác: `git status --short` chỉ có hai đường dẫn trên.

**Dữ liệu giả lập của verifier**
Chỉ nằm trong CSDL Compose `v2r3`, đã xoá cùng volume:
- thửa GL-000401, GL-000402, GL-000201;
- lỗi đồng bộ e1001, e1002;
- các tài khoản Keycloak tạm `v2r3-*`, đã xoá trước lượt keycloak-test thứ hai;
- external_id của GL01 đã trả về `gia-lap-chua-gan-keycloak-gl-01`.

Lần chạy đầu của kịch bản web công dân tạo thừa hồ sơ nháp CT-GL-901-004.

**Đường vòng chỉ dùng trong bộ kiểm** (ngoài kho, tại `/tmp/claude-1000/s/278216883055/scratchpad/v2r3/web/`)
- proxy đổi `redirect_uri` (L6);
- `page.evaluate` gọi `/receive` (L7);
- PATCH `verification` (L8).

**Dọn dẹp**
- `make down-v2 COMPOSE_PROJECT=v2r3` → exit 0.
- Xoá container còn lại `v2r3-trust-init-run-*`, volume `v2r3_trust-bundle`, mạng `v2r3_default`, container `v2r3-pg`.
- Đã dừng `next start` và proxy.
- Không chạm container của dự án khác.

**Log chi tiết** ở `/tmp/claude-1000/s/278216883055/scratchpad/v2r3/`:
- `smoke.log`, `route.log`, `gw.log`, `kc.log`, `kc2.log`;
- `rls3.log`, `rls-tx.log`;
- `e2e-*.log`, `web/*.log`;
- `dn/summary.txt`, `go/summary.txt`, `web_*.log`.

Các log này nằm trong thư mục tạm và có thể bị xoá.

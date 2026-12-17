# Nghiệm thu V4 lần 2 — Mốc 4 (tiếp lượt bị ngắt)

- Người nghiệm thu: subagent `verifier`. Không sửa mã, tài liệu, hợp đồng hay cấu hình trong kho; chỉ ghi `reports/V4-lan-2.md` và `reports/screens/V4-lan-2/`.
- Nhánh `moc-4`, HEAD `3d1a431` ("merge: m4/T4.33 vào nhánh mốc moc-4"). Worktree tách từ `main` (`d1f3ecb`) nên đã chạy `git reset --hard moc-4` rồi đổi tên nhánh thành `v4/lan-2`. Không push.
- Ngày chạy: 17/12/2026. Môi trường: `dotnet 10.0.405`, `go1.25.7` (`GOTOOLCHAIN=local`), `node v22.22.0`, `pnpm 10.28.2`; Docker trên WSL2.
- Tiếp từ trạng thái lượt trước bị ngắt: cụm `v4b` (34 container, `v4b-pg` đã nạp 73 migration, kiểm thử ràng buộc 219 ERROR), các log ở `/tmp/claude-1000/s/278216883055/scratchpad/v4b/`. Đã dùng lại cụm và DB này; các bước chưa xong (Go/.NET/web/mobile/luồng/Mốc 4/ảnh) chạy trong lượt này. Log lượt này ở `/tmp/claude-1000/s/278216883055/scratchpad/v4l2/`.
- Dữ liệu do verifier thêm trên `v4b` đều là **DỮ LIỆU GIẢ LẬP** (tài khoản Keycloak tạm `v4b-*`, hồ sơ CT-GL-901-005/006, tin/danh mục/đợt giữ lại giả lập), đã mất khi `down -v`; tài khoản Keycloak tạm đã xoá và `external_id` của ba cán bộ dev seed GL 01, GH 03, GL 04 đã trả lại giữ chỗ trước khi hạ cụm.

## Kết luận: **ĐẠT**

Không còn lỗi chặn L1–L5 của lần 1; không có vi phạm luật cứng nào; không có lỗi cần sửa hợp đồng mới. Có các ghi chú G không chặn (mục "Ghi nhận").

| Lỗi lần 1 | Đã sửa ở | Kiểm lại lần 2 |
|---|---|---|
| L1 — `make up-v2` thiếu DB ClickHouse `reporting` | T4.25 (`c13ebc0`) | Đạt: `reporting-init` thoát 0; ClickHouse có DB `reporting`; `reporting-service /readyz` 200; `make smoke-v2` 110 đạt, 0 lỗi, 0 chưa có |
| L2 — gateway quản trị thiếu tuyến biểu mẫu/cờ giữ lại | T4.25 | Đạt: `GET /api/v1/admin/document-templates` 200; `GET /api/v1/admin/retention-legal-holds` 200; A-15/A-18 không còn khối lỗi; `make check` kiểm tuyến tĩnh 280 thao tác, 0 lỗi |
| L3 — phép thử pricing đọc Kafka trước khi có topic | T4.26 (`9f615eb`) | Đạt: `Pricing.Integration.Tests` 56/56 (52 unit) |
| L4 — giá trị riêng Cần Thơ viết cứng | T4.26–T4.30, T4.32 | Đạt (trừ phần mobile làm sau cùng theo quyết định người dùng — G-02): mã nguồn web/mobile/transaction/notification hết giá trị cứng; ảnh citizen-web với bộ biến `trien-khai-mau` ra 0 chữ "Cần Thơ" |
| L5 — `Article55Async` chọn bản tự kiểm; precheck không kiểm trạng thái | T4.26 | Đạt: precheck hồ sơ đã published trả 422 `CASE_INVALID_TRANSITION`, không ghi dòng kiểm; `Article55Async` dùng `Article55Service.Effective`/`EffectiveSupplementary` |

---

## 1. Build và test

### .NET (`dotnet build -c Release --no-incremental`, `dotnet format --verify-no-changes`, `dotnet test -c Release --no-build`)

Lệnh: `bash /tmp/claude-1000/s/278216883055/scratchpad/v4l2/net.sh` (chạy cho `libs/dotnet` + 6 service).

```
libs build=0 warn=[0 Warning(s)] format=0 test=0
identity build=0 warn=[0 Warning(s)] format=0 test=0
land-parcel build=0 warn=[0 Warning(s)] format=0 test=0
transaction build=0 warn=[0 Warning(s)] format=0 test=0
pricing build=0 warn=[0 Warning(s)] format=0 test=0
document build=0 warn=[0 Warning(s)] format=0 test=0
reporting build=0 warn=[0 Warning(s)] format=0 test=0
```

Số phép thử (dòng `Passed!`):

```
Gddd.Time 9, Gddd.Contracts.Grpc 3, Gddd.Errors 76, Gddd.DataMasking 21, Gddd.Signing 92,
Gddd.Observability 21, Gddd.DataScope 43, Gddd.Outbox 50                              (libs/dotnet)
Identity.Unit 94, Identity.Integration 88
LandParcel.Unit 168, LandParcel.Integration 69
Transaction.Unit 514, Transaction.Integration 174
Pricing.Unit 52, Pricing.Integration 56                                               (L3 đạt)
Document.Unit 273, Document.Integration 137
Reporting.Unit 47, Reporting.Integration 19
```

`Document.Integration.Tests` lần đầu hỏng 1/137 ở `Background_sweep_expires_overdue_request_and_cancels_invitation` (`Assert.True()` tại `T25gTests.cs:403`), chạy lại một lần (theo quy tắc bàn giao) qua 137/137 — ghi G-01.

### Go (`GOTOOLCHAIN=local`; mỗi module: `go build ./...`, `go vet ./...`, `go vet -tags integration ./...`, `gofmt -l .`, `go test -race ./...`, `go test -race -tags integration ./...`)

Lệnh: `bash /tmp/claude-1000/s/278216883055/scratchpad/v4l2/go.sh`

```
libs build=0 vet=0 veti=0 gofmt=[] test=0 ok=13 FAIL=0 | integ=0 ok=13 FAIL=0
blockchain build=0 vet=0 veti=0 gofmt=[] test=0 ok=18 FAIL=0 | integ=0 ok=19 FAIL=0
notification build=0 vet=0 veti=0 gofmt=[] test=0 ok=11 FAIL=0 | integ=0 ok=12 FAIL=0
integration-gateway build=0 vet=0 veti=0 gofmt=[] test=0 ok=26 FAIL=0 | integ=0 ok=27 FAIL=0
mock-ca / mock-ilis / mock-notary / mock-payment-gateway / mock-sms / mock-tax / mock-treasury / mock-tsa / mock-vneid / mock-zalo:
  mỗi cái build=0 vet=0 veti=0 gofmt=[] test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
```

### Web

```
cd web && pnpm install --frozen-lockfile   -> 0
pnpm gen:api                               -> 0, git status sau sinh: 0 tệp đổi
pnpm lint                                  -> 0 (max-warnings 0)
pnpm typecheck                             -> 0
pnpm test                                  -> 0   Test Files  36 passed (36)   Tests  603 passed (603)
pnpm build:admin                           -> 0
pnpm build:citizen                         -> 0
```

### Mobile — làm sau cùng theo quyết định người dùng (G-02)

Chỉ chạy các bước nhẹ trước khi nhận quyết định: `npm ci` = 0; `npm run gen:api` = 0 (0 tệp đổi — G-01 lần 1 đã hết); `npm run typecheck` = 0; `npm run lint` = 0. **Không** chạy `npm test`, `bundle:android/ios`, `export:web`, ảnh màn hình mobile và kiểm L4 phía mobile theo yêu cầu người dùng.

### Hạ tầng

```
bash infra/helm/kiem-tra.sh /tmp/.../v4l2/helm-out   exit=0
  Đã lint và dựng 156 bản phát hành. ... Chart và ApplicationSet sạch.
  Summary: 791 resources found in 162 files - Valid: 791, Invalid: 0, Errors: 0, Skipped: 0
make check COMPOSE_PROJECT=v4b                        exit=0
  gofmt infra/mocks: sạch
  Cấu hình sự kiện khớp hợp đồng.
  Tuyến gateway (tĩnh): 280 thao tác OpenAPI, 78 mẫu bảng 1.9, 0 lỗi.
T_PREFIX=v4l2dbm make db-migrate-test                 exit=0
  lần 1 nạp 73 tệp versioned, 2 tệp geo-tile; 10 tài khoản SCRAM
  Số dòng ERROR: 219; kỳ vọng 219 (nguồn: specs/kiem-thu-rang-buoc.md)
  lần 2 không nạp tệp nào; lần 3 nạp đúng tệp mới; lần 4 checksum đổi bị TỪ CHỐI
  db-migrate: mọi phép thử ĐẠT
bash infra/etl/kiem-thu/kiem-thu.sh                   exit=0
  Done. PASS=41 WARN=0 ERROR=0 SKIP=0 NO-OP=0 TOTAL=41
  ETL đạt
```

## 2. Hợp đồng

```
python3 -I kiem-tra-ten.py                         exit 0  TONG SO DINH DANH CON LECH: 0
python3 -I kiem-tra-doi-chieu.py                   exit 0  TONG SO CHO CON LECH: 0
python3 -I contracts/events/kiem-tra-su-kien.py    exit 0  SẠCH
python3 -I contracts/proto/kiem-tra-enum.py        exit 0  DAT: moi enum proto khop 1-1 voi enum Postgres; khong co district; khong co co bo qua ghi moc.
python3 -I kiem-tra-ghi-moc-tuc-thoi.py            exit 0  KET QUA: SACH
buf lint (bufbuild/buf trên contracts/proto)       exit 0
buf breaking --against (git archive main contracts/proto)  exit 0
kiem-tra-openapi.py (python:3.12-slim)             exit 0  86 enum, 89 schema, 253 duong dan, 280 thao tac, [SACH]; banned gop khop, dinh tuyen khop bang 1.9
libs/go/scripts/gen-proto.sh --check               exit 0  gen/proto khớp contracts/proto.
```

PostgreSQL thật: `T_PREFIX=v4l2dbm make db-migrate-test` trên container mới `postgis/postgis:16-3.4` đạt 73 tệp migration, `Số dòng ERROR: 219; kỳ vọng 219`. Ngoài ra `v4b-pg` (PostgreSQL 16.4, PostGIS 3.4) đã nạp 73 tệp và chạy `specs/kiem-thu-rang-buoc.sql` ra 219 dòng ERROR (`rb.log`), gồm T74 cho cột `seq` (`case_assignment`, `case_state_history`, `complaint_response`, `system_setting_history` là identity `ALWAYS`, NOT NULL).

## 3. Cụm Compose `v4b`, smoke, luồng nghiệp vụ

`make up-v2 COMPOSE_PROJECT=v4b WAIT_TIMEOUT=1800` chạy lại idempotent: exit 0; log có `reporting-init: thoát 0.`, `trust-init: thoát 0.`; phần mẫu thông báo: `Đã phát hành 0 bản nháp, 0 lỗi.` / `Mẫu thông báo: 8 mẫu, 8 mẫu có phiên bản phát hành` / `Kết quả: 7 đạt, 0 lỗi`.

Kiểm L1 trước smoke:

```
$ docker exec v4b-clickhouse-1 clickhouse-client -q "SHOW DATABASES"
INFORMATION_SCHEMA default information_schema landexchange reporting system
$ docker exec v4b-reporting-service-1 /bin/bash -c '... GET /readyz ...'
HTTP/1.1 200 OK        (healthcheck container: healthy)
```

Smoke (chạy một lần trên cụm vừa dựng xong):

```
$ make smoke-v2 COMPOSE_PROJECT=v4b
...[ĐẠT] 6e dọn... 6c... 7...
Kết quả: 110 đạt, 0 lỗi, 0 chưa có        exit=0
```

### Luồng bảy bước — chuyển nhượng (GL-000005) và thừa kế (GL-000007)

Lệnh: `python3 flow.py transfer` rồi `python3 flow.py inheritance` (log `v4l2/flow-transfer.log`, `v4l2/flow-inheritance2.log`). Kết quả nguyên văn chính:

**Chuyển nhượng CT-GL-901-005** (công dân vneid-gl-0001 chuyển cho vneid-gl-0002; khai 1.000.000.000 đồng):

```
[ĐẠT] tạo hồ sơ chuyển nhượng -> 201 CT-GL-901-005; khai giá 1.000.000.000 và bên nhận chuyển nhượng -> 200
[ĐẠT] tải đủ 4 giấy tờ bắt buộc — 4/4
[ĐẠT] công dân ký qua ca-mock -> signed ... signature_id=a5c5db58-...
[ĐẠT] submit -> 200 submitted
[ĐẠT] tiếp nhận hồ sơ (GL01) -> 200 received; nhận xử lý -> 200, hồ sơ verifying (cond=4)
[ĐẠT] ký yêu cầu duyệt qua ca-mock -> 200, signed ...; duyệt có chữ ký -> 200, published (listing_id 01a282f2-4fd6-...)
[ĐẠT] notary-mock quyết định notarized cho CC-GL-000002 -> 200
[ĐẠT] hồ sơ sang contract_signing; khoản phí: personal_income_tax:transferor:20000000:unpaid; registration_fee:transferee:5000000:unpaid
[ĐẠT] [transferor] tạo đơn nộp tiền -> 201 DN-2026-000001 (20.000.000, acct 999800000002)
[ĐẠT] [transferor] Kho bạc ghi có (treasury-mock /mock/deposits) -> 201 ... KBGL0000000001
[ĐẠT] [transferee] tạo đơn nộp tiền -> 201 DN-2026-000002 (5.000.000); Kho bạc ghi có -> 201 KBGL0000000002
[ĐẠT] mọi khoản phí đã paid/waived sau đối soát — ...personal_income_tax:paid; registration_fee:paid
[ĐẠT] start-registration -> 200 registering
[ĐẠT] ilis-mock cấp Giấy chứng nhận mới -> 201 (GL 100001); Giấy chứng nhận mới đồng bộ trên sàn (issued) id 01a282f2-99c1-...
[ĐẠT] ký yêu cầu hoàn tất đăng ký -> 200 signed; complete-registration có chữ ký -> 200 completed (new_certificate_id 01a282f2-99c1-...)
```

**Thừa kế CT-GL-901-006** (người thừa kế vneid-gl-0002; người để lại di sản 999000000001; GL-000007):

```
[ĐẠT] tạo hồ sơ (decedent_national_id) -> 201 CT-GL-901-006; tự sinh đủ bên decedent, heir
[ĐẠT] khai phần nhận heir share_pct=100 -> 200 (hiện tại 100.0)
[ĐẠT] PUT inheritance-detail (basis law, percentage) -> 200; tải đủ 5 giấy tờ bắt buộc — 5/5
[ĐẠT] ký -> signed; submit -> 200 submitted; tiếp nhận -> received; nhận xử lý -> verifying; duyệt có chữ ký -> 200 published
[ĐẠT] published không sinh tin rao bán (listing_id null)
[ĐẠT] notary-mock notarized cho CC-GL-000003 -> 200; sang contract_signing
[ĐẠT] khoản phí: personal_income_tax:heir:20000000:unpaid; registration_fee:heir:5000000:unpaid
[ĐẠT] tạo đơn nộp tiền DN-2026-000003 (25.000.000); Kho bạc KBGL0000000003; paid
[ĐẠT] start-registration -> registering; ilis-mock cấp GL 100002 -> đồng bộ issued id 01a282f6-8bf5-...
[ĐẠT] complete-registration có chữ ký -> 200 completed
```

Ghi mốc (truy vấn `blockchain.audit_log` nối `anchor_record_link` → `blockchain_anchor`):

```
case.approve|immediate|case_approval|CT-GL-901-005|local_hash_chain|confirmed|TSA=true
case.complete_registration|immediate|case_approval|CT-GL-901-005|local_hash_chain|confirmed|TSA=true
case.approve|immediate|case_approval|CT-GL-901-006|local_hash_chain|confirmed|TSA=true
case.complete_registration|immediate|case_approval|CT-GL-901-006|local_hash_chain|confirmed|TSA=true
case.notarize|batch|case_step_change|CT-GL-901-005|local_hash_chain|confirmed|TSA=true
case.notarize|batch|case_step_change|CT-GL-901-006|local_hash_chain|confirmed|TSA=true
retention.legal_hold.set|batch|retention_legal_hold|CT-GL-901-005|local_hash_chain|confirmed|TSA=true
privacy.request.answer|immediate|privacy_request_decision|...|local_hash_chain|confirmed|TSA=true
```

`signature_id` ở `case_state_history`: approve CT-GL-901-005 `a3b9e3c5-...`, CT-GL-901-006 `9fcccd2e-...`; complete `2c9704c1-...` và `1ed94c13-...` (khớp mã yêu cầu ký). `blockchain.verification_code` có 29 mã. Outbox `case.completed` phát đủ cho hai hồ sơ.

## 4. Chức năng Mốc 4 qua API thật (cụm `v4b`)

Log: `v4l2/checks1.log`, `checks1b.log`, `checks1c.log`, `retention.log`.

- **L2:** `GET /api/v1/admin/document-templates` (GL04) → 200 `{'data': [], 'meta': {'total_items': 0, ...}}`; `GET /api/v1/admin/retention-legal-holds` → 200 `data []`. A-15 và A-18 trên web thật không còn "Không tải được khối … Không tìm thấy đường dẫn".
- **L5:** `POST /cases/CT-GL-901-004/precheck` (đã `published`, công dân) → `422 CASE_INVALID_TRANSITION`, `verification_check` giữ 12→12 dòng. Mã nguồn: `CitizenCaseCommands.PrecheckStates = {Draft, AwaitingSupplement}`; `IntegrationResultCommands.Article55Async` gọi `Article55Service.Effective`/`EffectiveSupplementary` (ưu tiên `is_preliminary = false`, không xét `checked_at`).
- **Cấu hình hệ thống / phê duyệt:** *chú ý tài khoản chỉ có `system_admin` không duyệt được (403 `PERMISSION_DENIED`), nên dùng tài khoản `system_admin + unit_leader`:* `PUT /admin/settings/two_level_approval_vnd` 12 tỷ → 200 tạo đề nghị, value chưa đổi, có `pending_change.proposal_id`; gọi `/approve` bằng chính người đề nghị → 403 `PUBLISH_SELF_APPROVAL_FORBIDDEN`; GL04 duyệt → 200 value 12 tỷ, version 2; làm tương tự 12→11 tỷ → 200 version 3. `PUT anchor_immediate` bỏ `case_approval` → 400 `VALIDATION_FAILED` `mandatory_immediate_removed`; `PUT ledger_primary_network = "none"` → 400 `VALIDATION_FAILED` `not_in_domain`.
- **Khiếu nại, tố cáo:** công dân gửi tố cáo → 201 `TC-2026-00001` (due 30 ngày), phản ánh → 201 `PA-2026-00002` (hạn 15 ngày). `GET /admin/complaints`: VO (không `complaint.view_protected`) thấy `is_identity_protected: True, identity_hidden: True, reporter_citizen_id: None`; GL04 thấy `identity_hidden: False` và `reporter_citizen_id` khác null; `system_admin` → 403 `PERMISSION_DENIED`. GL04 assign → 200; VO trả lời cuối (`not_eligible`, `is_final: true`) → 201; công dân đọc được văn bản trả lời (`status: rejected`).
- **Yêu cầu của chủ thể dữ liệu (72 giờ):** `POST /me/privacy-requests` kèm `deadline_hours=240`, `due_at` → 400 `VALIDATION_FAILED`, details `[{"field":"deadline_hours","issue":"unknown_field"},{"field":"due_at","issue":"unknown_field"}]`. Gửi hợp lệ → 201 `YC-CTDL-2026-00001`, `deadline_hours: 72`, `deadline_counts_calendar_hours: true`, `received 14:37:05` → `due 20/12 14:37:05`; CSDL `72|3 days|true`. `system_admin` GET danh sách và chi tiết → 403. GL04 danh sách 200; assign cho VO → 200; VO respond → 200 `answered`, `due_at` không đổi. Audit `privacy.request.answer|immediate|privacy_request_decision|local_hash_chain|confirmed|TSA=true`.
- **Lưu trữ và tiêu huỷ:** `POST /admin/retention-policies` `retention_months=0` → 400 `VALIDATION_FAILED` details `[{"field":"retention_months","issue":"out_of_range"}]`; `1` tháng → 201 `gia_lap_v4_ho_so`. Chèn 2 mục đến hạn giả lập bằng SQL (vì `document_type.retention_policy_code` chưa có API gắn — G-04 lần 1): `system_admin` GET mục đến hạn → 200 `data []` (QT-RT12); GL04 → 2 mục. GL04 `POST /admin/retention-legal-holds` (cho CT-GL-901-005) → 201; danh sách cờ 1; mục của hồ sơ sang `on_hold`. `confirm-destruction` mục đang giữ → 422 `CASE_INVALID_TRANSITION` details `[{"field":"target","issue":"legal_hold"}]`; mục không giữ (CT-GL-901-006) → 200 `destroyed`, `case_document.destroyed_at` ghi. Công dân `DELETE` giấy tờ đã tiêu huỷ → 410 `DOCUMENT_DESTROYED`. Xem G-04 về `destroyed_at`/`download_url` trong `GET /cases/{id}` của công dân.
- **Tin tức và biểu mẫu:** `system_admin` tạo bản nháp tin → 201; tự phát hành → 403 `PERMISSION_DENIED`; GL04 phát hành bản của người khác → 200 `published`; tài khoản có cả hai quyền tự phát hành bản mình → 403 `PUBLISH_SELF_APPROVAL_FORBIDDEN`; `GET /news` công khai có tin. `GET /admin/templates` có 8 mẫu thông báo đã phát hành (v1); `GET /admin/document-templates` 200 (0 mẫu — Sở chưa cung cấp danh mục).
- **Báo cáo và kết xuất:** sau khi dbt chạy lại (ETL gắn qua overlay `infra/etl/docker-compose.etl.yml`, connector `gddd-postgres`, dbt `PASS=41`):
  - `/admin/reports/case-volume` 200: `case_count: 3, total_value_vnd: 2000000000` (kỳ 01–31/12/2026);
  - `/by-case-type` 200: `inheritance: 1 (completed_count 1)`, `transfer: 2 (completed_count 1)`;
  - `/revenue` 200: `total_amount_vnd: 50000000` (`personal_income_tax 40000000`, `registration_fee 10000000`);
  - `/article55-pass-rate` 200: 4 điều kiện `pass_count 3, pass_rate_pct 100`; `/by-admin-unit` 200.
  - `POST /admin/exports` `case_volume` xlsx → 201; GET trạng thái `completed`, `includes_personal_data: false`; `/download` → 200 (587 bytes).
  - `case_list` → 503 `INTEGRATION_NOT_CONNECTED` (CC-180); `/admin/data-quality/summary` → 503 `INTEGRATION_NOT_CONNECTED` (CC-234) — biết trước.
- **Báo cáo định kỳ:** `GET /admin/periodic-report-schedules` → 200 có `gia_lap_bao_cao_thang`; `GET /admin/periodic-reports` → 200 có kỳ `Tháng 11/2026` (sinh tự động từ lịch, trạng thái quá hạn).
- **Thông báo:** 8 mẫu thông báo đã phát hành; `notification.notification` có 7 bản ghi `delivered` kênh `in_app` cho `case.state_changed@v1` tại lúc kiểm sau smoke (vd. "Hồ sơ CT-GL-901-007 chuyển trạng thái"); không còn dead-letter do thiếu mẫu.
- **Phạm vi xã:** GH03 (GL00002) `GET /admin/cases` 200 `total_items: 0`; `GET` hồ sơ ngoài địa bàn → 404; GL01 (GL00001) thấy hồ sơ thuộc địa bàn.
- **seq/thứ tự lịch sử:** migration `db/transaction/migrations/V014__history_write_seq.sql`; `OrderBy(h => h.Seq)` ở các truy vấn lịch sử/giao việc; T74 trong bộ 219 ERROR đạt.

## 5. Màn hình Mốc 4 so artboard

Ảnh: `reports/screens/V4-lan-2/web/*.png` (16 màn × 1440 và 390 = 32 ảnh) và `reports/screens/V4-lan-2/web/txt/*.app.txt` (chữ trích từ trang thật). Token cán bộ lấy bằng luồng Keycloak thật (PKCE, TOTP) rồi đặt vào `sessionStorage["san_officer_tokens"]`; công dân đăng nhập qua giả lập VNeID trên trình duyệt. Màn: A-09, A-12, A-13, A-15, A-16, A-17, A-18, A-19, A-20, A-21, A-22 (GL 04), sa-A-12, sa-A-17, sa-A-18, sa-A-22 (tài khoản system_admin) và C-14 (công dân).

| Màn | So artboard (tệp `design/…dc.html`) |
|---|---|
| A-09 Reports | Số liệu thật từ ClickHouse: TỔNG GIAO DỊCH 3, TỔNG GIÁ TRỊ 2,0 tỷ, bảng theo loại + tỷ lệ đạt Điều 55. Thẻ "THỜI GIAN XỬ LÝ TRUNG BÌNH — Chưa có nguồn số liệu", "TỶ LỆ SỐ HOÁ THỬA ĐẤT — Mẫu số chưa chốt" khác số mẫu artboard; thiếu khu vực I–X/top phường mẫu của artboard (dữ liệu mẫu) |
| A-12 Settings | Có "Hệ số K — CLN/ODT · toàn thành phố", lịch sử hai lần đổi ngưỡng hai cấp qua API. Thiếu "Số vùng giá trị", "Bản lưu"; nhãn "Duyệt trước khi kết xuất" khác artboard "Duyệt trước khi xuất dữ liệu" |
| A-13 AddressMapping | CSDL danh mục 4 đơn vị; bảng ánh xạ trống ("Không có bản ánh xạ nào khớp bộ lọc") vì dev seed không nạp `admin_unit_mapping` (G-03); ca một–nhiều 0; khác artboard ở dữ liệu mẫu |
| A-15 FormTemplates | 8 mẫu thông báo v1 phát hành (người sửa cuối GL 02, người duyệt khác), khối Biểu mẫu hành chính 0 mẫu kèm ghi chú Sở chưa cung cấp danh mục; **không còn khối lỗi L2** |
| A-16 OfficerSessions | Có "Phiên của bạn" (1 phiên) và chọn tài khoản cán bộ khác, cảnh báo 0. Thiếu "Chính sách phiên", "Lịch sử đăng nhập" và các thẻ cảnh báo của artboard (trang ghi chưa có nguồn) |
| A-17 DataSubjectRequests | GL04 thấy `YC-CTDL-2026-00001` (Đã trả lời, 72 giờ, nhắc 12 giờ). `sa` thấy trạng thái không có quyền: "Nội dung yêu cầu là dữ liệu cá nhân của công dân; quản trị hệ thống không được xem (AC-008a)" |
| A-18 RetentionPolicy | GL04 thấy danh mục `gia_lap_v4_ho_so`, 2 mục (1 "Đang giữ lại pháp lý", 1 "Đã tiêu huỷ"), 1 hồ sơ bị khoá CT-GL-901-005. `sa` thấy danh mục nhưng danh sách mục rỗng (QT-RT12); **không còn khối lỗi L2** |
| A-19 DataQuality | Khối "Bản ghi lệch dữ liệu" báo "Không tải được khối … kênh đọc chưa có" (CC-234, đã biết); các thẻ khác có số liệu (E-ADDR-UNRESOLVED 2), ngưỡng gắn cờ có hiệu lực |
| A-20 PeriodicReports | **Nay có kỳ**: 1 kỳ tháng giả lập (Tháng 11/2026), trạng thái Quá hạn, hạn 10/12/2026; khác artboard ở số kỳ dữ liệu mẫu |
| A-21 NewsAdmin | 2 tin: 1 đã phát hành (người viết Cán bộ kiểm khói, người duyệt GL 04 khác người viết), 1 bản nháp; có lịch sử/quy trình; thiếu trạng thái "Chờ duyệt" (CC-225) |
| A-22 Complaints | Không có artboard (ghi chú `Chưa có artboard (CC-236)`); trang có câu "sàn không phán quyết tranh chấp", 2 văn bản, tố cáo hiển thị "Danh tính được bảo vệ — bạn được xem (đã ghi nhật ký truy cập)", trạng thái "Không thụ lý". `sa` bị chặn màn (không có quyền) |
| C-14 Complaints | Đủ 3 loại với hạn 15/30/30 ngày, tab "Đã gửi 2", tệp kèm chưa nhận (CC-230), "Lưu nháp" tắt kèm lý do, chân trang "TP. Cần Thơ" (bản dev) |

Ảnh màn hình mobile không chụp theo quyết định người dùng (G-02).

## 6. Luật cứng CLAUDE.md 1–12

| # | Kiểm | Kết quả |
|---|---|---|
| 1 | `git grep -i -E "quận\|huyện\|district" -- web/src mobile/src services services-go libs infra` (trừ test/generated/mocks): chỉ còn chú thích "không có cấp huyện" và câu hướng dẫn "không còn cấp huyện"; `kiem-tra-enum.py`: không có district | Đạt |
| 2 | `db/land_parcel/migrations/V001__init.sql:147,150` có `trg_admin_unit_versioned`, `trg_admin_unit_no_truncate`; bộ 219 phép thử ràng buộc trên PostGIS thật đạt | Đạt |
| 3 | Không thay đổi ở Mốc 4 (trừ ghi nhận G-05 về log blockchain khi đồng bộ iLIS lặp ghi `legal_data_change`) | Đạt |
| 4 | `citizens-realm.json`: `registrationAllowed False`, `resetPasswordAllowed False`, identity provider duy nhất `vneid`, client `citizen-portal` `publicClient False`, `directAccessGrants False`; `type="password"`/`secureTextEntry` trong web công dân và mobile: 0 | Đạt |
| 5 | Màn A-22 có câu "sàn không phán quyết tranh chấp"; không có chức năng sàn xử tranh chấp | Đạt |
| 6 | `kiem-tra-ghi-moc-tuc-thoi.py` SACH; `PUT anchor_immediate` bỏ `case_approval` → 400; `PUT ledger_primary_network "none"` → 400; duyệt/hoàn tất đăng ký/quyết định yêu cầu chủ thể dữ liệu đều `immediate ... confirmed` có TSA; không có cờ bật/tắt | Đạt |
| 7 | `/admin/cases/{id}/reject` OpenAPI chỉ có `reject_reason_code` + `signature` (`additionalProperties: false`); mô tả bỏ `reason_text`; phép thử ràng buộc T50–T53 đạt | Đạt |
| 8 | Cổng công dân và mobile không có ô tải giấy tờ nhân thân; bộ lọc `IDENTITY_WORDS` (`căn cước|chứng minh nhân dân|hộ khẩu|CCCD|CMND`) lọc danh mục; không có loại giấy tờ nhân thân | Đạt |
| 9 | `system_admin`: `GET /admin/cases` 403, `/admin/cases/{id}` 403, `/admin/cases/{id}/history` 403, `/admin/complaints` 403, `/admin/privacy-requests` 403, `/admin/privacy-requests/{id}` 403, `/admin/retention-due-items` rỗng; màn A-17/A-18/A-22 hiện trạng thái không có quyền/rỗng | Đạt |
| 10 | GH03 (GL00002) thấy 0 hồ sơ, 404 ngoài địa bàn; GL01 (GL00001) thấy hồ sơ trong địa bàn | Đạt |
| 11 | Chín service nghiệp vụ healthy trong smoke; `infra/helm/charts/` có chart riêng cho từng service; helm lint/dựng 156 bản phát hành đạt | Đạt |
| 12 | Báo cáo này không sửa `docs/`, `db/`, `specs/`, `contracts/` | — |

Thêm: Điều 55 đúng 4 khoản (`verification_condition_code` = `has_certificate, no_dispute, no_seizure, within_term`; `no_right_restriction` là `supplementary_check_code` tách riêng); 72 giờ không nới được (API `unknown_field`, CSDL `deadline_hours = 72`, `due_at = received_at + 72h`, trigger chặn sửa — `rb.log` T1–T5); `rejected` khác `returned`.

## 7. L4 chi tiết (M-22)

- `git grep -n -E "Cần Thơ|Can Tho|28 chi nhánh|cantho|sangddcantho"` trong `web/src mobile/src services services-go libs/dotnet` (trừ generated, test, mocks, comments, compose/helm/keycloak): chỉ còn mặc định cấu hình ví dụ `services-go/notification/config.example.env` (`GDDD_LOCALITY_NAME=thành phố Cần Thơ`…), không còn trong mã. Web `web/src`: 0 dòng "Cần Thơ" ngoài mocks.
- Cùng ảnh `citizen-web` chạy bộ biến của `trien-khai-mau` (`LOCALITY_NAME="Tỉnh Mẫu (giả lập)"`, `REGISTRY_OFFICE_NAME=...`, `SUPPORT_HOTLINE`, `SUPPORT_ADDRESS`, `LEGACY_PROVINCES="M1:... ,M2:..."`, `ADMIN_PORTAL_URL`, `OFFICER_OIDC_ISSUER`): `GET /dang-nhap` → 200, `Cần Thơ count: 0`, `Tỉnh Mẫu count: 14`, `<title>Đăng nhập — Sàn giao dịch đất đai Tỉnh Mẫu (giả lập)</title>`, `Can Tho count: 0`.
- Mẫu thông báo: seed dùng `{{platform_name}}`, `{{registry_office_name}}`…; `notification-service` điền từ `GDDD_LOCALITY_NAME` (compose đặt) — bản ghi thực tế gửi có tên địa phương cấu hình.
- `transaction-service`: mã nguồn không còn `10_000_000_000` hay tên Kho bạc viết cứng (`git grep` rỗng trong `services/transaction/src`); trên cụm đơn nộp có `beneficiary_name = "Kho bạc Nhà nước (giả lập)"` từ `Finance__TreasuryName`. Tuy nhiên seed `db/transaction/migrations/V001__init.sql:1073` vẫn có giá trị mặc định `two_level_approval_vnd = 10000000000` — ghi G-03.
- Mobile: phần kiểm L4 phía mobile làm sau cùng theo quyết định người dùng (G-02).

## Ghi nhận (G), không chặn

- **G-01 (document integration, chập chờn):** lần chạy đầu `Document.Integration.Tests` hỏng 1/137 `Background_sweep_expires_overdue_request_and_cancels_invitation` (`T25gTests.cs:403 Assert.True`; phép thử đặt vòng đời 1 giây rồi chờ 1,5 giây — nhạy đồng hồ/độ tải WSL2). Chạy lại một lần: 137/137 đạt.
- **G-02 (mobile, quyết định người dùng 17/12/2026):** mobile tạm gác, làm sau cùng. Đã chạy trước đó: `npm ci` 0, `npm run gen:api` 0 (0 tệp đổi), `npm run typecheck` 0, `npm run lint` 0. Chưa kiểm: Jest (sau `--clearCache`), `bundle:android/ios`, `export:web`, ảnh màn hình mobile và kiểm L4 phía mobile.
- **G-03 (seed V001, chờ contract-owner):** `db/transaction/migrations/V001__init.sql` vẫn có `two_level_approval_vnd = 10000000000` (giá trị khởi tạo, mã nguồn không viết cứng). Trên cụm nghiệm thu, giá trị này bị đổi qua API phê duyệt hai cấp (12 tỷ rồi 11 tỷ).
- **G-04 (document, tồn từ lần 1):** chưa có API gắn `document_type.retention_policy_code`; dev seed chưa nạp danh mục nên tiến trình nền không tự lập mục đến hạn — verifier chèn 2 mục giả lập bằng SQL. `GET /cases/{id}` của công dân sau tiêu huỷ: giấy tờ vẫn có trong `documents` nhưng không có `destroyed_at` và không có `download_url` (CSDL đã có `destroyed_at`, `DELETE` trả 410 `DOCUMENT_DESTROYED`). Giữ như G-05 lần 1.
- **G-05 (blockchain-service):** khi iLIS đồng bộ lại cùng thửa (GL-000005 lúc 14:41, GL-000007 lúc 14:45), `parcel.ilis_snapshot_apply` phát thêm `legal_data_change` cùng `record_id` (parcel id) với nội dung khác → blockchain-service ghi ERROR `bản ghi ghi mốc đã có trong chuỗi với record_hash khác` (store chú thích `audit_log vẫn ghi`). Không ảnh hưởng các quyết định duyệt/hoàn tất (đã `immediate confirmed TSA`).
- **G-06 (dữ liệu dev):** `land_parcel.admin_unit_mapping` 0 dòng nên A-13 hiển thị bảng ánh xạ trống; A-19 giữ 503 (CC-234); `case_list` 503 (CC-180).
- **G-07 (màn hình, so artboard):** các chỗ lệch đã liệt kê ở mục 5 (A-12 thiếu "Số vùng giá trị"/"Bản lưu" và nhãn "Duyệt trước khi kết xuất"; A-16 thiếu "Chính sách phiên"/"Lịch sử đăng nhập"; A-21 chưa có "Chờ duyệt" CC-225; A-22 chưa có artboard CC-236; A-09 hai thẻ chưa có nguồn số liệu). Không có lỗi tải khối L2.
- **G-08 (tiến trình nền dbt):** container dbt chạy lại `dbt build` mỗi ~5 phút; sau khi kết thúc luồng phải đợi một nhịp (đến 07:50:33Z) thì ClickHouse đủ `inheritance completed`; báo cáo trước nhịp đó thiếu 1 hồ sơ hoàn tất.

## Cần sửa hợp đồng

- Không có lỗi hợp đồng mới phát hiện. Giữ các mục còn mở từ lần 1: API gắn `document_type` với danh mục thời hạn lưu trữ (G-04); giá trị mặc định ngưỡng 10 tỷ trong seed V001 chờ contract-owner rà lại (G-03); dữ liệu ánh xạ `admin_unit_mapping` cho dev seed (G-06).

## CẦN CHỐT gặp phải

CC-234 (data-quality 503), CC-180 (kết xuất `case_list` 503), CC-225 (trạng thái "Chờ duyệt" của tin), CC-230 (tệp kèm/lưu nháp khiếu nại phản ánh), CC-236 (artboard A-22), CC-11x/CC-15 (tên Kho bạc, nội dung chuyển khoản), CC-237 (`awaiting_supplement` trong tập tiền kiểm — hiện thực theo tài liệu), các mã helm `T4.8-DOMAIN`, `T4.8-SECRET-STORE`, `T4.8-REGISTRY` (trong `infra/helm/deployments/trien-khai-mau`).

## Vận hành và dọn dẹp

- Đã tạo: `reports/V4-lan-2.md`; `reports/screens/V4-lan-2/web/*.png` (32 ảnh) và `txt/*.app.txt` (16 tệp).
- Đã xoá tài khoản Keycloak tạm (`v4b-*`) và trả `external_id` giữ chỗ cho GL 01, GH 03, GL 04 trước khi hạ cụm.
- Đã hạ cụm: `docker compose -p v4b -f infra/compose/docker-compose.yml -f infra/etl/docker-compose.etl.yml --profile v2 --profile etl down -v` (0); `make down-v2 COMPOSE_PROJECT=v4b` (0); `docker rm -f v4b-pg v4l2-web-trienkhaimau`; xoá mạng `v4b_default`, `v4b_keycloak-edge`. Kiểm lại: không còn container/volume/mạng `v4b*`, `v4l2*`, `t41*`, `v4dbm*`.
- Đã xoá `__pycache__` và các tệp nhị phân do `go build` sinh trong `infra/mocks/*/` (`ca`, `ilis`, …). Không đụng container của dự án khác.

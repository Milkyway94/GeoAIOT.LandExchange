# Nghiệm thu V3 lần 2 — cuối Mốc 3 (docs/13 mục 13.9)

- Người nghiệm thu: subagent `verifier`. Không sửa mã, tài liệu, hợp đồng hay cấu hình trong kho; chỉ ghi `reports/V3-lan-2.md` và `reports/screens/V3-lan-2/`.
- Nhánh `moc-3`, HEAD `00514ed` (merge m3/T3.16). Worktree đổi tên nhánh thành `v3/lan-2`.
- Các task sửa sau V3 lần 1 có trong HEAD: T3.C4 `ff6ac4d`, T3.14 `738c3b2`, T3.15 `e30b461`, T3.13 `ac6183d`, T3.16 `2886feb`.
- Dự án Compose `v3b`, `.env.example` và dev seed nguyên bản. Ký thật qua `infra/mocks/ca`.
- **Một** tệp ghi đè ngoài kho, chỉ cho `pricing-service`: đổi `Pricing__ZoneDeclarations__Items__6__ParcelId` sang một id không tồn tại để thửa GL-000007 không có giá tham chiếu. Mục đích là tái hiện thông báo thuế 0 đồng (L3). `transaction-service` chạy cấu hình gốc, không ghi đè gì (L1).
- Dữ liệu verifier tự thêm, **đều là DỮ LIỆU GIẢ LẬP**:
  - tài khoản Keycloak tạm `v3b-gl01-*`, `v3b-gl02-*`, `v3b-gh03-*`, `v3b-gl04-*`, gắn tạm `external_id` của bốn cán bộ dev seed (mất cùng volume khi `make down-v2`);
  - Giấy chứng nhận mới cấp bằng `POST /mock/certificates` của giả lập iLIS. Lần này **không chèn SQL**.
- Ảnh: `reports/screens/V3-lan-2/`. Web thật qua hai gateway; không proxy, không MSW, không `page.evaluate` gọi API.
- Ngày chạy: 14/12/2026.

## Kết luận: **KHÔNG ĐẠT**

Không có vi phạm luật cứng. Bốn lỗi chặn của lần 1 (L1–L4) **đã sửa**, kiểm lại trên cụm và web thật đều đạt.

Còn **một lỗi chặn mới**:

- **L5 (T3.13).** `go test -race -tags integration ./internal/itest/` của `services-go/integration-gateway` hỏng 4 phép thử. Nguyên nhân: T3.13 thêm 6 thửa dev seed vào bộ dữ liệu của giả lập iLIS. Cùng lệnh này trên cây `c60c7a0` (trước T3.13) qua sạch. Vì vậy tiêu chí 4 "build và test toàn bộ" không đạt.

| # | Tiêu chí | Kết quả |
|---|---|---|
| 1 | Đủ bảy bước cho năm hình thức trên cụm docker, tới `case.completed` có ghi mốc | **Đạt**, cấu hình gốc. Sáu hồ sơ `completed`: chuyển nhượng qua sàn và không qua sàn, tặng cho, thế chấp, cho thuê, thừa kế 0 đồng. Có 6 sự kiện `case.completed` đã phát. Mọi `case.approve` và `case.complete_registration` đều `immediate`, `local_hash_chain confirmed`, có TSA |
| 2 | Đối soát Kho bạc khớp; ca lệch | **Đạt**, cấu hình gốc. 6 dòng `matched` (1 tiền cọc, 5 thuế và phí). Ca lệch ghi `unmatched_reference`, vào hàng đợi `e_treasury_ref`, và cán bộ GL 04 toàn thành phố thấy |
| 3 | Thừa kế lệch 100% bị chặn ở API và CSDL | **Đạt**. API trả 422 `CASE_INHERITANCE_SHARE_INVALID`. CSDL chặn cả 4 ca; T69 có 5 dòng `ERROR`; tổng 191 dòng, đúng kỳ vọng |
| 4 | Build và test toàn bộ | **Không đạt**: L5. Mọi bộ khác sạch |
| 5 | Kiểm hợp đồng | **Đạt** |
| 6 | Luật cứng | **Đạt** |
| 7 | Màn hình Mốc 3 so với artboard | **Đạt**. L4 đã sửa ở 390px và 320px; G-10, G-11, G-12, G-13, G-15 đã sửa. G-17 (cảnh báo nhiều GCN ở A-03) chưa có tác dụng trên cụm thật, ghi G. Chỗ lệch còn lại ở mục "So màn hình" |

## Build, test, hợp đồng

### .NET (`dotnet build -c Release --no-incremental` rồi `dotnet test -c Release --no-build`)

Cả sáu bộ đều `0 Warning(s) 0 Error(s)` và `Failed: 0`.

| Dự án | Kết quả test (lần 1 → lần 2) |
|---|---|
| libs/dotnet | Time 9, Errors 74, Contracts.Grpc 3, Signing 92, Observability 21, DataScope 43, Outbox 45 (không đổi) |
| identity | Unit 60, Integration 78 |
| land-parcel | Unit 162 → 163, Integration 67 → 68 (xem dưới) |
| transaction | Unit 424 → 440, Integration 145 → 152 |
| document | Unit 242, Integration 123 |
| pricing | Unit 52, Integration 56 |

Mọi số trên đọc từ dòng `Passed!` của log `dotnet test` (ví dụ `Passed: 68 ... LandParcel.IntegrationTests.dll`).

### Go (`GOTOOLCHAIN=local`: build, vet, `vet -tags integration`, `gofmt -l`, `test -race`, `test -race -tags integration`)

```
libs/go                          build=0 vet=0 veti=0 gofmt=0 test=0 ok=12 FAIL=0 | integ=0 ok=12 FAIL=0
services-go/blockchain           build=0 vet=0 veti=0 gofmt=0 test=0 ok=16 FAIL=0 | integ=0 ok=17 FAIL=0
services-go/notification         build=0 vet=0 veti=0 gofmt=0 test=0 ok=10 FAIL=0 | integ=0 ok=11 FAIL=0
services-go/integration-gateway  build=0 vet=0 veti=0 gofmt=0 test=0 ok=25 FAIL=0 | integ=1 ok=25 FAIL=7   <- L5
infra/mocks/{ca,ilis,sms,treasury,tsa,vneid,zalo,payment-gateway,tax,notary}  mỗi cái: build=0 vet=0 gofmt=0 test=0 ok=1 | integ=0 ok=1
make mocks-fmt-check             gofmt infra/mocks: sạch        <- G-01 đã sửa
```

`go build` trong thư mục giả lập sinh binary tại chỗ. Verifier đã xoá các binary này; `git status` sạch.

### Web (`web/`, `pnpm install --frozen-lockfile`)

- `gen:api`, `lint`, `typecheck`: exit 0. Lint báo "✔ No ESLint warnings or errors"; `gen:api` không đổi tệp nào.
- `test`: exit 0, `Test Files 31 passed (31)`, `Tests 529 passed (529)`. Lần 1 là 30 tệp, 513 phép thử.
- `build:admin`, `build:citizen`: exit 0.

### Hợp đồng

```
python3 -I kiem-tra-ten.py                         exit 0  TONG SO DINH DANH CON LECH: 0
python3 -I kiem-tra-doi-chieu.py                   exit 0  Tong: 240 duong dan o openapi.yaml | chuong 07 nhac 212 ... TONG SO CHO CON LECH: 0
python3 -I contracts/events/kiem-tra-su-kien.py    exit 0  SẠCH (55 tệp, 52 sự kiện)
python3 -I contracts/proto/kiem-tra-enum.py        exit 0  Enum Postgres trong db/: 86 | Tep .proto: 17 | enum proto da doi chieu: 30 | DAT ... khong co district; khong co co bo qua ghi moc.
python3 -I kiem-tra-ghi-moc-tuc-thoi.py            exit 0  KET QUA: SACH
buf lint                                           exit 0
buf breaking --against <main, contracts/proto>     exit 0  (worktree không clone được .git; so với `git archive main contracts/proto`)
kiem-tra-openapi.py (docker python:3.12-slim)      exit 0  TONG 240 duong dan, 264 thao tac; 86 enum Postgres, 83 schema danh dau x-pg-enum; [SACH]
bash db/gop-schema.sh; python3 contracts/openapi/gop-openapi.py   -> git status rỗng
```

Số thao tác tăng từ 263 lên 264 vì T3.C4 thêm `GET /admin/users/{id}`. Không có enum tự đặt ngoài `db/`. `common.verification_condition_code` = `{has_certificate,no_dispute,no_seizure,within_term}`, đúng 4 khoản.

### CSDL trống (`postgis/postgis:16-3.4`, container `v3b-pg`, đã xoá)

- `db/nap-thu.sh`: "Đã nạp 59 tệp migration, không lỗi."
- `specs/kiem-thu-rang-buoc.sql`: **191** dòng `ERROR`, đúng số kỳ vọng `ci:so-loi-ky-vong=191`. Phần T69 có 5 dòng (G-02 đã sửa).
- Thử tay tiêu chí 3 (`heir.sql` của lần 1, trong giao dịch, ROLLBACK):
  ```
  (1) gửi khi tổng 90:    ERROR: Ho so thua ke co 2 nguoi nhan, tong ty le phan nhan la 90.0000, phai bang 100 (check_case_submit_requirements)
  (2) tổng 100:           gửi được
  (3) UPDATE tổng 50:     ERROR ... tong ty le phan nhan la 50.0000, phai bang 100 (check_heir_share_total)
  (4) DELETE (tổng 70):   ERROR ... 70.0000
  (5) INSERT (tổng 110):  ERROR ... 110.0000
  ```
- Kiểm lại con số báo cáo:
  - `identity.permission` = 93 và `identity.role_permission` = 196, không đổi.
  - `chk_dsr_deadline_hours CHECK ((deadline_hours = 72))`.

## Cụm docker

- `make up-v2 COMPOSE_PROJECT=v3b WAIT_TIMEOUT=1500`: exit 0, `real 14m54.608s`.
- `make smoke-v2 COMPOSE_PROJECT=v3b`: exit 0, `Kết quả: 108 đạt, 0 lỗi, 1 chưa có`. Mục chưa có là reporting-service, thuộc Mốc 4.
- Biến môi trường thật của container (L1):
  ```
  docker exec v3b-transaction-service-1 printenv | grep Finance
  Finance__HoldingAccount=999800000001
  Finance__OnlineOrderLifetime=1.00:00:00
  Finance__RevenueAccount=999800000002
  ```
- G-06: dev seed đã giao đủ năm hình thức cho cả bốn cán bộ, verifier không giao tay:
  ```
  00000000-0000-4000-8000-0000000b0001|transfer,gift,mortgage,inheritance,lease   (tương tự b0002, b0003, b0004)
  00000000-0000-4000-8000-0000000b0004|city|                                          <- G-08 đã sửa
  ```

### Bước 1–4 (ký thật, ghi mốc tức thời)

Chuỗi gọi giống lần 1, gồm `POST /cases`, `PATCH`, tải giấy tờ, ký `case.submit`, `submit`, `receive`, `verification/claim`, ký `case.approve` và `approve`. Kết quả là `published` (bước 4).

| Hình thức | Mã hồ sơ | Thửa | Riêng |
|---|---|---|---|
| transfer, không qua sàn | CT-GL-901-003 | GL-000003 | smoke-v2 lập; verifier đi tiếp từ `published` |
| transfer, qua sàn | CT-GL-901-004 | GL-000005 | có tin rao (`GET /listings` 200, `article55_passed_count 4`) |
| gift | CT-GL-901-005 | GL-000004 | |
| mortgage | CT-GL-901-006 | GL-000002 | bên nhận là tổ chức |
| lease | CT-GL-901-007 | GL-000006 | `rent_cycle semiannual` |
| inheritance | CT-GL-901-008 | GL-000007 | `vneid-gl-0002` lập; thửa không có giá tham chiếu (tệp ghi đè) |

Tiêu chí 3 qua API, trên CT-GL-901-008 (60% + 30%):

```
POST /api/v1/cases/{id}/submit -> 422 {"error": {"code": "CASE_INHERITANCE_SHARE_INVALID", ... "details": [{"field": "heir_share_total", "issue": "current", "value": "90"}, {"field": "heir_share_total", "issue": "expected", "value": "100"}] ...
trạng thái CSDL sau lần gửi bị chặn: draft
PATCH 40% -> submit 200 submitted
```

### L1: đặt cọc và nộp tiền trên cấu hình gốc

```
[citizen2] POST /api/v1/cases/{CT-GL-901-004}/escrow -> 201 {"data": {... "amount_vnd": 100000000, "treasury_account_masked": "•••• 0001", ... "payment_order": {"order_kind": "escrow_deposit", "order_code": "DN-2026-000001", ...
escrow order DN-2026-000001 CT-GL-901-004 9990•••••002 999800000001
treasury-mock POST /mock/deposits {account 999800000001, 100000000, memo} -> 201 KBGL0000000001
-> deposit_held; escrow_deposit holding|100000000|2027-01-13
```

Nhánh thiếu `Finance__OnlineOrderLifetime` (T3.14: trả 503 `INTEGRATION_NOT_CONNECTED`, không còn 400) không chạy lại trên cụm, vì cấu hình gốc đã có biến. Phần này dựa vào `T314Tests` trong bộ tích hợp transaction (152 phép thử, 0 lỗi).

Treasury mock đã mở sẵn hai tài khoản theo `TREASURY_MOCK_PRESET_ACCOUNTS`. Verifier không gọi `POST /treasury/v1/holding-accounts`.

Đơn nộp trực tuyến không còn trả 400 `expires_at`:

```
[vneid-gl-0002] POST /api/v1/payment-orders -> 201 DN-2026-000003 online_gateway created
[vneid-gl-0002] POST /api/v1/payment-orders/{id}/transactions -> 201 {"data": {..., "status": "pending", "gateway_redirect_url": "https://thanh-toan.gia-lap.local/pay/PG-GL-000001" ...
```

| Hồ sơ | Bên | Đơn | Nộp | Đối soát | Biên lai |
|---|---|---|---|---|---|
| CT-GL-901-003 | transferor | DN-2026-000002, 20.000.000, `bank_transfer` | Kho bạc KBGL0000000002 | matched → `paid` | KBGL0000000002 (G-15) |
| CT-GL-901-003 | transferee | DN-2026-000003, 5.000.000 | cổng PG-GL-000001, KBGL0000000003 | `pending_settlement` → `paid` | BL-GL-000001 |
| CT-GL-901-004 | transferor | DN-2026-000004, 20.000.000 | PG-GL-000002, KBGL0000000004 | `paid` | BL-GL-000002 |
| CT-GL-901-004 | transferee | DN-2026-000005, 5.000.000 | PG-GL-000003, KBGL0000000005 | `paid` | BL-GL-000003 |
| CT-GL-901-005 | donee | DN-2026-000006, 25.000.000 | PG-GL-000004, KBGL0000000006 | `paid` | BL-GL-000004 |

`SELECT o.order_code, o.method, t.status, t.receipt_no FROM transaction.payment_transaction ...`:
```
DN-2026-000001|bank_transfer|succeeded|KBGL0000000001
DN-2026-000002|bank_transfer|succeeded|KBGL0000000002
DN-2026-000003|online_gateway|succeeded|BL-GL-000001
...
DN-2026-000006|online_gateway|succeeded|BL-GL-000004
```

### Tiêu chí 2 và G-08: đối soát

```
[gl02] POST /api/v1/admin/reconciliations/run -> 200 {"line_count": 6, "already_reconciled_count": 6, "matched_count": 0, "mismatch_count": 0, "missing_in_treasury_count": 0}
treasury-mock /mock/deposits {999800000002, 1234000, "NOP TIEN KHONG GHI MA HO SO (gia lap)"} -> 201 KBGL0000000007
[gl04] POST /api/v1/admin/reconciliations/run -> 200 {"line_count": 7, "already_reconciled_count": 7, ...}
unmatched_reference|KBGL0000000007|f            (case_id null)
e_treasury_ref|open
[gl02] GET /admin/reconciliations -> 200: 6 dòng; trạng thái ['matched'] lệch: []
[gl04] GET /admin/reconciliations -> 200: 7 dòng; trạng thái ['matched', 'unmatched_reference'] lệch: ['KBGL0000000007']
```

A-07 của GL 04 (`A-07-gl04-*.png`) có thẻ "Lệch khi đối soát 1", khung đỏ "1 giao dịch lệch khi đối soát với Kho bạc" kèm nút "Xử lý", và dòng KBGL0000000007 "Sai nội dung chuyển khoản". GL 02 (cấp xã) không thấy dòng này, đúng phạm vi dữ liệu.

### Bước 5–6: công chứng và thuế

- Sáu hồ sơ công chứng tự gửi: CC-GL-000001 đến CC-GL-000006.
- `POST /mock/dossiers/{id}/decide {"outcome":"notarized"}` trả 200 cả sáu lần. Cả sáu hồ sơ sang `contract_signing`.
- Khoản sinh từ thông báo thuế:
  ```
  transfer_direct: personal_income_tax transferor 20000000 unpaid; registration_fee transferee 5000000 unpaid
  transfer:        personal_income_tax transferor 20000000 unpaid; registration_fee transferee 5000000 unpaid
  gift:            personal_income_tax donee 20000000 unpaid;      registration_fee donee 5000000 unpaid
  inheritance:     personal_income_tax heir 0 waived waive=Số phải nộp 0 đồng theo thông báo của cơ quan thuế số TB-GL-000004;
                   registration_fee heir 0 waived waive=Số phải nộp 0 đồng theo thông báo của cơ quan thuế số TB-GL-000004
  ```
- Lý do miễn đúng nguyên văn mẫu của `QT-F27` (L3 đã sửa).

### Bước 7, G-07: giả lập iLIS cấp Giấy chứng nhận mới, sàn nhận qua webhook

```
[mock ilis-mock] POST /mock/certificates {"admin_unit_code":"GL00001","map_sheet_no":"901","parcel_no":"3"} -> 201 ... "certificate_no": "GL 100002"
land-parcel sau webhook: GL 000003:issued,GL 100002:issued; id GCN mới = 01a27480-1537-...
(tương tự: thửa 5 -> GL 100003, thửa 4 -> GL 100004, thửa 7 -> GL 100005, thửa 2 -> GL 100001)
```

Hoàn tất (`register.py`, mỗi hồ sơ gồm `start-registration` 200, hai ca âm, rồi ký và `complete-registration`):

```
CT-GL-901-003 transfer: thiếu new_certificate_id -> 400 required; = GCN cũ -> 422 same_as_current; ký -> 200 completed
CT-GL-901-004 transfer: như trên -> 200 completed
CT-GL-901-005 gift:     như trên -> 200 completed
CT-GL-901-008 inheritance (khoản 0 đồng waived): như trên -> 200 completed            <- L3 đã sửa
CT-GL-901-006 mortgage: thiếu registration_no -> 400 required; ký -> 200 completed
CT-GL-901-007 lease:    registration_no -> 400 not_applicable; ký -> 200 completed
```

`case.completed` trong outbox, đã phát:

```
|inheritance|01a27480-53b6-...|t
|lease|-|t
|transfer|01a27480-1537-...|t
|transfer|01a27480-2ca6-...|t
|gift|01a27480-4416-...|t
|mortgage|-|t
```

Ghi mốc (`blockchain.audit_log` join `blockchain_anchor`):

```
case.approve|immediate|local_hash_chain|confirmed|t|6
case.complete_registration|immediate|local_hash_chain|confirmed|t|6
audit_log của hai loại này chưa gắn lô: 0
```

T3.16: sau năm lần iLIS cấp giấy (snapshot mang `+07:00`), `docker logs v3b-land-parcel-service-1 | grep -ciE "exception|offset"` trả `0`. Cả bảy thửa vẫn `matched`; không có sự kiện thử lại vô hạn.

### L2, G-09: `GET /admin/cases/{id}` (cán bộ GL 01)

```
transfer CT-GL-901-004 completed | fees: True escrow: True | sla: {"elapsed_working_days": 0, "paused_seconds": 0, "total_elapsed_days": 0}
  | fees.items: [('personal_income_tax', 20000000, 'paid'), ('registration_fee', 5000000, 'paid')]
  | escrow: {"id": "01a2747b-...", "case_code": "CT-GL-901-004", ...}
  | anchor: {"id": "f3301e25-...", "anchor_group_id": "...", "anchor_mode": "immediate", "network": "local_hash_chain", "anchor_role": "primary",
             "merkle_root": "013e141c...fa30", "status": "confirmed", "cross_check_status": "not_applicable", ...}
inheritance CT-GL-901-008 | fees.items: [('personal_income_tax', 0, 'waived'), ('registration_fee', 0, 'waived')]
```

Cả sáu hồ sơ đều có `fees`. `sla.elapsed_working_days` là số nguyên 0. `blockchain_anchor` ở dạng lô đủ trường, có `merkle_root`. Chỉ hồ sơ có cọc trả khoá `escrow`; hồ sơ khác không có khoá này.

### Phạm vi dữ liệu (luật 10), cán bộ GH 03 (GL00002)

```
[gh03] GET /api/v1/admin/cases -> 200 {"data": [], ... "total_items": 0}
[gh03 đọc CT-GL-901-004] GET /api/v1/admin/cases/{id} -> 404 NOT_FOUND
[gh03 đọc CT-GL-901-008] GET /api/v1/admin/cases/{id} -> 404 NOT_FOUND
[gh03] GET /api/v1/admin/reconciliations -> 200 data []
[gh03] GET /api/v1/admin/escrow/summary -> 200 holding count 0
```

## Ràng buộc cứng

| Ràng buộc | Cách kiểm | Kết quả |
|---|---|---|
| 1. Không cấp huyện | grep `quận`, `huyện`, `district` trong `web/src`, `services*`, `db`, `contracts`, `infra` (kể cả tệp mới `infra/mocks/ilis/data/dev-seed-parcels.json`); `kiem-tra-enum.py` | Chỉ có trong chú thích "không có cấp huyện", test âm, và từ "chuyện" (khớp nhầm). Đạt |
| 4, 8. Chỉ VNeID; không tải giấy tờ nhân thân | grep `type="password"` trong `web/src`: 0 kết quả. C-19 ghi "Bạn không phải nộp giấy tờ nhân thân" | Đạt |
| 6. Không tắt ghi mốc | `kiem-tra-ghi-moc-tuc-thoi.py` SACH; mọi `approve`, `complete_registration` trên cụm đều `immediate confirmed` | Đạt |
| 6. Không hiện mã giả | API trả dạng lô thật (có `merkle_root`) hoặc dạng chờ. A-03 hiện "Mã băm của lô trên chuỗi băm nội bộ 013e141c…" kèm "Đã ghi mốc" (ảnh `A-03-CT-GL-901-004-1440.png`) | Đạt |
| 9. system_admin không đọc hồ sơ | smoke-v2: `GET /api/v1/admin/cases` 403 `PERMISSION_DENIED` | Đạt |
| 10. Phạm vi theo xã | GH 03 ở trên; GL 02 không thấy dòng lệch không gắn hồ sơ | Đạt |
| Điều 55 đúng 4 khoản, kiểm thứ năm tách riêng | enum có 4 giá trị. A-03 có "Bốn khoản của Điều 55 … 4/4 đạt" và khối riêng "Kiểm bổ sung — không thuộc Điều 55". C-19 ghi "Không bị hạn chế quyền (kiểm bổ sung…)" | Đạt |
| 72 giờ không nới | `CHECK ((deadline_hours = 72))` | Đạt |
| `rejected` và `returned` | enum `common.case_state` có đủ hai giá trị; `kiem-tra-ten.py` sạch | Đạt |

## So màn hình web thật với artboard

Chromium, Playwright 1.55.1. Artboard render từ `design/*.dc.html`, dùng lại bản render của lần 1, không lưu vào kho.

| Màn | Ảnh | Kết quả so artboard |
|---|---|---|
| C-17 `TransactionTypeSelect` | `C-17-1440.png`, `C-17-390.png` | **G-11 đã sửa**: thẻ Thừa kế ghi "Không áp dụng cho thửa GL-000003 vì bạn đang là người sử dụng đất của thửa này…". **G-12 đã sửa**: ma trận khớp artboard từng ô, kể cả "Chờ duyệt" ở chuyển nhượng→cho thuê, thế chấp→thế chấp, cho thuê→chuyển nhượng và "Được" ở thế chấp→cho thuê, cho thuê→thế chấp, cho thuê→cho thuê. **G-10**: trang không còn UUID. Lúc chụp công dân không có hồ sơ mở nào nên panel không có mã hồ sơ để đối chiếu; phần này dựa vào `web/tests/unit/t315.test.tsx` |
| C-19 `SubmitInheritance` | `C-19-{1440,390,320}.png`, `C-19-o-nuoc-ngoai-*-viewport.png`, `C-19-dieu-55-*-viewport.png` | **L4 đã sửa** (chi tiết ở dưới) |
| C-11 `Payment` | `C-11-CT-GL-901-00{3,4,8}-*.png` | **G-13 đã sửa**: hồ sơ hoàn tất hiện "Bạn không còn khoản nào phải nộp cho hồ sơ này", không còn khung chọn cách nộp và không còn nút "Nộp 0 đ". **G-15 đã sửa**: khoản nộp chuyển khoản có biên lai KBGL0000000002. CT-GL-901-008 hiện "Miễn" kèm câu QT-F27. Còn: bên nhận vẫn "Chờ xác minh VNeID" (G-14, CẦN CHỐT T2.6-PARTY-NAME). Khung "Biên lai điện tử" liệt kê biên lai của mọi hồ sơ của công dân (có ghi "— hồ sơ CT-GL-901-004"), không chỉ của hồ sơ đang xem |
| A-03 `CaseDetail` | `A-03-CT-GL-901-00{4,6,8}-*.png` | **L2 đã sửa**: có bảng thuế, phí kèm "Tổng nghĩa vụ tài chính 25.000.000 Đã thu đủ"; dòng "Tiền đặt cọc 100.000.000 đồng Đang giữ · giữ đến 13/01/2027"; "Đã xử lý 0 ngày". **G-09 đã sửa**. Lệch còn lại (G-18): "Bảng giá đất × hệ số K: Chưa xác định" dù hồ sơ có `reference_price_vnd` 1 tỷ; "Cán bộ phụ trách: Chưa phân công" dù GL 01 đã nhận xử lý; nhật ký xử lý vẫn chỉ ghi "Cán bộ", không ghi thao tác. CT-GL-901-006 (thế chấp, không có khoản thu, CC-51) ghi "Chưa có thông báo nghĩa vụ tài chính", đúng với dữ liệu |
| A-03, hồ sơ CT-GL-901-010 (thế chấp, `published`, thửa có hai giấy `issued`) | `A-03-CT-GL-901-010-*.png` | Không có cảnh báo nhiều Giấy chứng nhận (G-17 chưa sửa) |
| A-07 `Escrow` | `A-07-gl02-*.png`, `A-07-gl04-*.png` (4 tab mỗi cán bộ) | Đủ bốn tab và bốn thẻ chỉ số. Với GL 04, khung "giao dịch lệch" của artboard đã hiện (G-08 đã sửa) |

### L4: đo trên web thật

Hồ sơ thừa kế nháp CT-GL-901-009 của `vneid-gl-0002`, hai người nhận. Đo bằng Playwright, bấm chuột thật, không dùng `trial`:

```
1440 bấm ô 0 được: false -> true ; 1440 bấm ô 1 được: false -> true
390  bấm ô 0 được: false -> true ; 390  bấm ô 1 được: false -> true
320  bấm ô 0 được: false -> true ; 320  bấm ô 1 được: false -> true
bề rộng nhãn Điều 55 ("Đất không có tranh chấp…", "Quyền sử dụng đất không bị kê biên…"): 1440: 443/443; 390: 320/320; 320: 250/250   (lần 1: 44)
scrollWidth/innerWidth: 1440/1440, 390/390, 320/320 (không tràn ngang)
```

## Kiểm riêng các mục G của lần 1

| Mục | Kết quả lần 2 |
|---|---|
| G-01 gofmt mocks | Đã sửa: `gofmt -l` của mọi giả lập là 0; `make mocks-fmt-check` báo "gofmt infra/mocks: sạch" |
| G-02 phép thử thừa kế | Đã sửa: T69, tổng 191 dòng `ERROR` |
| G-03 thửa không có giá | Đã sửa: Compose khai vùng giá cho GL-000001..007. Verifier phải ghi đè mới tạo được thửa không giá |
| G-04 giới hạn tần suất theo IP | Biết trước (CC-220). Lần này vẫn gặp: `POST /cases/{id}/documents` -> 429 `Retry-After=2731` khi tải tệp cho hồ sơ thứ chín |
| G-05 `GET /admin/users/{id}` | Biết trước: `GET /api/v1/admin/users/{GL01}` -> 405 "Phương thức không được hỗ trợ cho đường dẫn này." (hợp đồng đã có từ T3.C4; identity-service chưa hiện thực) |
| G-06 giao hình thức | Đã sửa (dev seed) |
| G-07 iLIS cấp GCN mới | Đã sửa (`POST /mock/certificates` → webhook → land-parcel có giấy mới) |
| G-08 dòng lệch không gắn hồ sơ | Đã sửa (GL 04 toàn thành phố) |
| G-09 AnchorRef | Đã sửa |
| G-10, G-11, G-12, G-13 | Đã sửa (xem "So màn hình") |
| G-14 che số định danh | Một phần, biết trước. transaction-service dùng `9990•••••002`. Nội dung chuyển khoản của đơn `bank_transfer` bên chuyển nhượng vẫn là `CT-GL-901-003 999******001`. Đơn `online_gateway` của cùng vai ở CT-GL-901-004 lại là `9990•••••001`. Như vậy trong cùng transaction-service, hai đường tạo đơn che khác nhau |
| G-15 receipt_no | Đã sửa (lấy mã giao dịch Kho bạc, CẦN CHỐT T3.14-TREASURY-RECEIPT) |
| G-16 reporting | Biết trước (Mốc 4): Tổng quan gọi `dashboard`, `reports/*` và nhận 503 |
| G-17 nhiều GCN | **Chưa sửa trên cụm thật** (ghi G-17, không chặn). Phía API: hồ sơ thế chấp CT-GL-901-010 lập trên GL-000003 khi thửa đã có hai giấy `issued` (`GL 000003`, `GL 100002`) có `current_certificate_id` null, đúng QT-F15a. Phía giao diện: A-03 ở `published` **không** hiện cảnh báo (ảnh `A-03-CT-GL-901-010-*.png`). Nguyên nhân: web đọc `d.parcel_detail.certificates`, nhưng transaction-service dựng `parcel_detail` bằng `MyParcel(parcel)` (`CaseQueries.cs` dòng 271), không có `certificates`. Trường này không bắt buộc trong `AdminParcelDetail`. Phép thử T3.15 chỉ chạy trên dữ liệu MSW có `certificates` |
| `MyParcel.open_case`, `FeeItem.waive_reason` | Biết trước. `GET /admin/cases/{id}` trả `fees.items[].waive_reason` = None; lý do miễn chỉ có trong CSDL. C-11 tự dựng câu QT-F27 |

## Lỗi chặn

### L5. Kiểm thử tích hợp của integration-gateway hỏng sau T3.13

- **Mức:** cao (tiêu chí 4). **Task gây lỗi:** T3.13 (`ac6183d`, thêm `infra/mocks/ilis/data/dev-seed-parcels.json` và sửa `infra/mocks/ilis/data.go`). **Chủ:** platform-infra, kèm go-service (integration-gateway).
- **Hiện tượng:** bộ `internal/itest` dựng giả lập iLIS từ mã nguồn `infra/mocks/ilis`. Giả lập giờ trả 14 bản ghi thay vì 8, nên bốn phép thử dựa trên số cố định hỏng:
  ```
  --- FAIL: TestOutboxRelayToKafka (1.48s)        api_test.go:260: phát 18, <nil>          (kỳ vọng 12)
  --- FAIL: TestNormalFullSync (0.30s)            sync_test.go:148: {... Status:partial RecordsRead:14 RecordsMatched:6 RecordsError:2 ...}   (kỳ vọng RecordsRead 8)
  --- FAIL: TestFlakyRecoversWithSameRequestID    sync_test.go:313: {... RecordsRead:14 ...}
  --- FAIL: TestSnapshotOutboxMatchesSchema       t17b_test.go:115: ILIS-GL-DEV-000002: thiếu sync_job_id hoặc parcel_id
  FAIL	gddd-cantho/services-go/integration-gateway/internal/itest
  ```
- **Tái hiện:**
  ```
  cd services-go/integration-gateway && GOTOOLCHAIN=local go test -race -count=1 -tags integration ./internal/itest/
  # -> exit 1, 4 FAIL như trên (chạy hai lần, cả hai lần như nhau)
  # đối chứng: cùng lệnh trên cây c60c7a0 (git archive c60c7a0 services-go libs/go infra/mocks contracts db | tar -x -C <thư mục>)
  # -> ok  gddd-cantho/services-go/integration-gateway/internal/itest  54.059s
  ```
- **Đề xuất:** tách bộ dữ liệu dev seed khỏi bộ mặc định của giả lập, ví dụ nạp theo biến môi trường mà Compose bật còn itest không bật. Cách khác là sửa itest theo bộ dữ liệu mới, kèm `LandParcelService` giả biết 6 thửa `ILIS-GL-DEV-*`. Nên thêm `go test -tags integration` của integration-gateway vào `make check` để lần sau bắt được.

## Ghi nhận (G), không chặn

- **G-04, G-05, G-14 (phần còn lại), G-16**: biết trước, xem bảng trên.
- **G-17 (T3.14 và T3.15, chưa sửa).** A-03 không hiện cảnh báo "Thửa có nhiều Giấy chứng nhận đang hiệu lực…" trên cụm thật, vì `OfficerCaseDetail.parcel_detail` không có `certificates`.
  - Tái hiện: `make up-v2`, rồi `POST /mock/certificates {"admin_unit_code":"GL00001","map_sheet_no":"901","parcel_no":"3"}` của ilis-mock. Sau đó lập và duyệt một hồ sơ trên GL-000003, rồi `GET /api/v1/admin/cases/{id}`.
  - Kết quả: `parcel_detail keys: ['id', 'parcel_code', 'map_sheet_no', 'parcel_no', 'address_text', 'admin_unit', 'land_type', 'area_m2', 'term_type', 'term_end_date', 'certificate', 'trade_status', 'sync_status']`, `certificates trong parcel_detail: None`. Trong khi đó `GET /api/v1/admin/parcels/{id}` trả `[('GL 100002', 'issued'), ('GL 000003', 'issued')]`.
  - Đề xuất: transaction-service nhúng `certificates` vào `parcel_detail`, hoặc A-03 đọc `GET /admin/parcels/{id}` như `CertificatePicker`. Cùng lý do, `parcel_detail.address_resolution_status` mà `CaseDetailPage.tsx` dòng 77 đọc cũng không có trong phản hồi.
- **G-18 (T3.15, transaction).** A-03 còn ba chỗ lệch với dữ liệu thật:
  - "Bảng giá đất × hệ số K: Chưa xác định" dù `reference_price_vnd` = 1.000.000.000;
  - "Cán bộ phụ trách: Chưa phân công" dù hồ sơ đã được GL 01 `verification/claim`;
  - nhật ký xử lý chỉ ghi "Cán bộ" và ghi chú, không ghi thao tác.

  Ảnh: `A-03-CT-GL-901-004-1440.png`.
- **G-19 (T3.15).** C-11: khung "Biên lai điện tử" của một hồ sơ liệt kê cả biên lai của hồ sơ khác. Có nhãn "— hồ sơ CT-GL-901-004" và liên kết "Xem tất cả hồ sơ", nên có thể là chủ ý. Cần đối chiếu artboard `Payment`, vì artboard chỉ có biên lai của hồ sơ đang xem.
- **G-20 (contract-owner).** `OfficerCaseDetail` chưa có `current_certificate_id`. Web suy cảnh báo nhiều GCN từ danh sách giấy của thửa (T3.15 đã ghi "Cần sửa hợp đồng").
- **G-21 (T3.13).** Giả lập iLIS cấp giấy mới nhưng trên sàn giấy cũ vẫn `issued` (README ghi là giới hạn đã biết). Hệ quả: sau mỗi lần hoàn tất, thửa có hai giấy `issued`, và mọi hồ sơ mới trên thửa đó có `current_certificate_id` null (QT-F15a). Sau lượt chạy này GL-000002, 003, 004, 005, 007 đều ở tình trạng đó.

## Cần sửa hợp đồng

- `AdminParcelDetail.certificates` trong `OfficerCaseDetail.parcel_detail`: nên bắt buộc, hoặc ghi rõ là không nhúng (G-17). `OfficerCaseDetail.current_certificate_id` (G-20). `FeeItem.waive_reason` trong OpenAPI (đã biết).
- Cách iLIS báo giấy cũ bị thay (`replaced`) qua bản ghi thửa (G-21, T3.13 đã nêu).

## CẦN CHỐT gặp phải

- **CC-15:** số tài khoản Kho bạc (Compose dùng `999800000001`, `999800000002` giả lập).
- **T3.2-ORDER-EXPIRY:** thời hạn đơn nộp trực tuyến (`1.00:00:00` giả lập).
- **T3.14-TREASURY-RECEIPT:** số biên lai của khoản nộp chuyển khoản lấy mã giao dịch Kho bạc.
- **T3.13-RECON-OWNER:** cán bộ toàn thành phố xử lý dòng lệch.
- **CC-219:** khoản 0 đồng ghi `waived` (QT-F27, đề xuất).
- **CC-220, T2.1-RL-KEY:** khoá đếm giới hạn tần suất (G-04).
- **CC-51:** mức phí HĐND chưa có, nên `start-registration` ghi chú nội bộ "Chưa có mức phí theo nghị quyết…".
- **CC-212:** thứ tự cấp GCN trên iLIS và hoàn tất trên sàn.
- **T2.6-PARTY-NAME** (G-14).

## Vận hành và tệp

- Script và log của verifier (ngoài kho): `/tmp/claude-1000/s/278216883055/scratchpad/v3b/`. Gồm `v3lib.py`, `setup.py`, `flow_a.py`, `escrow.py`, `pay.py`, `register.py`, `steps.py`, `scope.py`, `cont10.py`, `cit.js`, `adm.js`, `screens.js`, `override-pricing.yml`, `up.log`, `smoke.log`, `flow.log`, `go/`, `dotnet/`, `web/`, `kt.log`, `pre313/itest.log`.
- Dọn dẹp: `make down-v2 COMPOSE_PROJECT=v3b` exit 0, đã xoá cả volume (pg-data, keycloak-data), nên tài khoản Keycloak tạm và `external_id` gắn tạm đi theo. Đã `docker rm -f v3b-pg`. Kiểm lại: không còn container, volume hay mạng `v3b*`. Đã xoá các binary `go build` trong `infra/mocks/*` và mọi `__pycache__` trong kho. Không đụng container nào khác; các container `gddd-besu-*` của verifier kia đã không còn trước khi verifier này dọn, verifier này không tác động tới chúng.

# V0 lần 3 — Nghiệm thu Mốc 0 sau T0.8b

- Nhánh: `moc-0`, HEAD `a831814` (`git branch --show-current` = `moc-0`).
- Ngày chạy: 10/12/2026. Người chạy: subagent `verifier`.
- Chỉ đọc và chạy lệnh. Không sửa tệp nào ngoài tệp này. Sau khi chạy, `git status --short` trống (hai lệnh sinh bản gộp không đổi tệp nào).
- Container `v0c-pg` (`postgis/postgis:16-3.4`, PostgreSQL 16.4), không map cổng, đã xoá (`docker rm -f v0c-pg`). Không đụng container khác.
- Tài khoản ứng dụng dùng để thử L1b: vai trò `app_tx` tạo trong container, `NOSUPERUSER NOBYPASSRLS`, không phải chủ bảng (chủ bảng là `postgres`), được `USAGE` trên `transaction`, `common`, `public` và `SELECT, INSERT, UPDATE, DELETE, TRUNCATE` trên mọi bảng của `transaction`.

## Kết luận

| Mục | Nội dung | Kết luận |
|---|---|---|
| 1 | Nạp `db/` trên PostGIS thật; nạp `specs/schema.sql` riêng; 27 phép thử; hai bản gộp sinh lại không đổi | **ĐẠT** |
| 2 | Đếm: 85 enum / 379 giá trị / 100 bảng / 95 trigger / 11 hàm / 240 CHECK / 34 khoá cấu hình | **ĐẠT** |
| 3 | `buf lint`, `buf build`, `buf breaking`, `kiem-tra-enum.py` | **ĐẠT** |
| 4 | `kiem-tra-openapi.py`, 212 đường dẫn | **ĐẠT** |
| 5 | `kiem-tra-ten.py`, `kiem-tra-doi-chieu.py`, `kiem-tra-su-kien.py` | **ĐẠT** |
| 6 | Nghiệm thu T0.1–T0.8b theo 13.6 và 13.14 | **ĐẠT** (ghi nhận G4 về câu chữ tiêu chí grep của T0.8) |
| 7 | Luật cứng | **ĐẠT** (RLS, `system_admin` ở tầng CSDL là việc mở trước V2, đã ghi) |
| 8 | Nhất quán (L2, L3, docs/12, số liệu) | **ĐẠT**, còn ghi nhận nhỏ G5–G7 |
| L1b | Lệnh tái hiện của `reports/V0-lan-2.md` và 80 lệnh thử thêm bằng tài khoản ứng dụng | **ĐẠT**: mọi cách dựng công tắc với tên trong nhóm từ khoá đều bị chặn; còn ghi nhận G1–G3 |

**Tổng thể: ĐẠT.** Không còn lỗi luật cứng. Không task nào phải làm lại. Các ghi nhận G1–G7 dưới đây không chặn đóng Mốc 0; G1 đề xuất sửa nhỏ ở hợp đồng, điều phối viên quyết.

---

## 1. Lược đồ trên PostgreSQL 16 + PostGIS thật

```
$ docker run -d --name v0c-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
$ docker exec v0c-pg psql -U postgres -d sandat -c "CREATE DATABASE trong TEMPLATE template0" -c "CREATE DATABASE gop TEMPLATE template0"
CREATE DATABASE
CREATE DATABASE
$ PSQL="docker exec -i v0c-pg psql -U postgres -d trong" bash db/nap-thu.sh
== nạp db/common/migrations/V001__init.sql
== nạp db/identity/migrations/V001__init.sql
== nạp db/land_parcel/migrations/V001__init.sql
== nạp db/pricing/migrations/V001__init.sql
== nạp db/shared/migrations/V001__init.sql
== nạp db/land_parcel/migrations/V002__parcel.sql
NOTICE:  schema "land_parcel" already exists, skipping
== nạp db/transaction/migrations/V001__init.sql
== nạp db/document/migrations/V001__init.sql
== nạp db/blockchain/migrations/V001__init.sql
== nạp db/notification/migrations/V001__init.sql
== nạp db/reporting/migrations/V001__init.sql
Đã nạp 11 tệp migration, không lỗi.
exit=0
$ docker exec -i v0c-pg psql -X -q -U postgres -d gop -v ON_ERROR_STOP=1 < specs/schema.sql
NOTICE:  schema "land_parcel" already exists, skipping
gop_exit=0
$ PSQL="docker exec -i v0c-pg psql -U postgres -d sandat" bash db/nap-thu.sh | tail -1
Đã nạp 11 tệp migration, không lỗi.
```
`pg_dump --schema-only --no-owner` của `trong` và `gop`: cả hai 9033 dòng, `diff` 0 dòng.

Hai bản gộp sinh lại:
```
$ bash db/gop-schema.sh
Đã ghi specs/schema.sql
e=0
$ python3 contracts/openapi/gop-openapi.py
Da ghi specs/openapi.yaml (212 duong dan)
e=0
$ git diff --stat; git status --short
(trống)
```

### 27 phép thử

`docker exec -i v0c-pg sh -c "psql -X -U postgres -d trong 2>&1" < specs/kiem-thu-rang-buoc.sql`, exit 0, 273 dòng ra. Trích T22 (phần mới của T0.8b), nguyên văn:
```
### T22. Khong con cong tac ghi moc. (a) khoa ten nhom so cai ngoai 4 khoa cho phep, cot anchor...enabl, dong value_type lech kieu that -> 0 dong. (b) 8 lenh dung lai cong tac hoac lach kieu -> deu BI CHAN
 noi | ten 
-----+-----
(0 rows)

              key              |                          value                           | value_type | is_editable 
-------------------------------+----------------------------------------------------------+------------+-------------
 anchor_batch_interval_seconds | 600                                                      | integer    | t
 anchor_immediate              | ["case_approval", "case_rejection", "legal_data_change"] | array      | t
 ledger_primary_network        | "local_hash_chain"                                       | enum       | t
 ledger_secondary_network      | "none"                                                   | enum       | t
(4 rows)

ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_ledger_keys_allowlist"   (anchor_enabled, false, string)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_ledger_keys_allowlist"   (anchor_enabled, 0, integer)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_ledger_keys_allowlist"   (anchor_mode, "off", enum)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_ledger_keys_allowlist"   (blockchain_enabled, false, boolean)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_ledger_keys_allowlist"   (ledger_write_on, false, boolean)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_value_matches_type"      (gia_lap_lech_kieu, false, string)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_anchor_interval"         (anchor_batch_interval_seconds, 0)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_anchor_interval"         (anchor_batch_interval_seconds, false, boolean)
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_value_matches_type"      (sla_step2_receive_days, 1.5, integer)
 so_khoa_cau_hinh 
------------------
               34
```
(Phần trong ngoặc ở cuối mỗi dòng lỗi là tôi rút từ dòng `DETAIL: Failing row contains (...)` đi kèm.)

T1–T21 và T23–T27 cho đúng các dòng như `reports/V0-lan-2.md` mục 1 (cùng thông báo lỗi, cùng số dòng: T1 `72 | 3 days | t | t`; T5 `processing | 72 | 3 days`; T11 `cb-9003 | keycloak | gia-lap-sub-9003 | t`; T18 2 dòng; T19 0 dòng; T20 `kc-cred-gia-lap-2 | revoked | t`; T21 `so_dong_audit = 1`; T24 `so_khoa_cau_hinh = 34`; T27 `GL-9001 | merged | 2020-01-01 | 2025-07-01`).

Đối chiếu từng phép với `specs/kiem-thu-rang-buoc.md:119-145`:

| Phép | Kỳ vọng | Thực tế | Khớp |
|---|---|---|---|
| T1 | ép 72 giờ | `72`, `3 days`, `t`, `t` | có |
| T2, T3, T4 | bị chặn | lỗi trigger 72 giờ × 3, dẫn khoản 5 Điều 16, khoản 6 Điều 9 NĐ 13/2023 | có |
| T5 | thành công, giữ 72 giờ | `UPDATE 1`, `processing`, `3 days` | có |
| T6 | chặn `chk_icl_masked` | đúng, trên `integration_call_log_2026m12` | có |
| T7 | thành công | `INSERT 0 1` | có |
| T8 | chặn `chk_icl_payload` | đúng | có |
| T9, T10 | chặn `chk_officer_credential` | hai lỗi | có |
| T11 | thành công, `keycloak`, `mfa_enabled = t` | đúng | có |
| T12 | thành công | `INSERT 0 1` | có |
| T13 | chặn, "Phải giải chấp trước khi chuyển nhượng" | đúng | có |
| T14 | nháp chèn được, chuyển trạng thái bị chặn | `INSERT 0 1` rồi lỗi "Tặng cho loại trừ mọi hình thức khác" | có |
| T15 | hai lệnh thành công | `INSERT 0 1` × 2 | có |
| T16 | chặn BR-084 | 230.00 > 200.00 | có |
| T17 | chặn | đúng | có |
| T18 | trên `shared.transaction_case` | `trg_case_type_compatibility`, `shared.uq_case_exclusive_open` | có |
| T19 | 0 dòng | `(0 rows)` | có |
| T20 | lần đầu chặn, lần sau thành công | đúng | có |
| T21 | hai outbox ghi được, audit lần hai bị chặn | đúng, `so_dong_audit = 1` | có |
| T22 | (a) 0 dòng, còn đúng bốn khoá; (b) chín lệnh bị chặn: năm bởi `chk_setting_ledger_keys_allowlist`, hai bởi `chk_setting_value_matches_type`, hai bởi `chk_setting_anchor_interval`; còn 34 khoá | đúng từng điều (5 + 2 + 2, 34) | có |
| T23 | ba lệnh đầu chặn, thêm loại thành công | đúng | có |
| T24 | bốn lệnh bị chặn, còn 34 khoá | đúng | có |
| T25 | ba lệnh đầu chặn, sửa giá trị thành công | đúng | có |
| T26 | sáu lệnh bị chặn | 4 + DELETE + TRUNCATE | có |
| T27 | lệnh đầu thành công, bốn lệnh sau chặn | đúng | có |

27/27 khớp.

## 2. Đếm đối tượng

Lọc 10 schema của sàn; `sandat` (nạp migration) và `gop` (nạp bản gộp) cho cùng số:
```
    schema    | bang | enum | gia_tri 
 blockchain   |    8 |    8 |      36
 common       |    0 |   10 |      58
 document     |    7 |    5 |      17
 identity     |   21 |   16 |      69
 land_parcel  |   17 |   13 |      54
 notification |    7 |    4 |      15
 pricing      |    4 |    1 |       4
 reporting    |    5 |    5 |      20
 shared       |    3 |    3 |      14
 transaction  |   28 |   20 |      92
bang|100
enum|85
gia_tri|379
enum_toan_csdl_ngoai_ext|85
index|326
trigger|95
ham|11
con_f|98
con_c|240
con_u|37
con_p|100
system_setting|34
```
Khớp kỳ vọng 85 / 379 / 100 / 95 / 11 / 240 / 34 và cột "Sau T0.8" ở `specs/kiem-thu-rang-buoc.md:20-28` (chỉ mục 326; khoá chính + UNIQUE 137; khoá ngoại 98). Bảy CHECK trên `system_setting`: `chk_setting_anchor_interval`, `chk_setting_group`, `chk_setting_ledger_keys_allowlist`, `chk_setting_ledger_primary`, `chk_setting_ledger_secondary`, `chk_setting_value_matches_type`, `chk_setting_value_type`; `chk_setting_no_anchor_switch` đã bỏ. Mười một hàm như lần 2.

## 3. Proto

```
$ docker run --rm -v "$PWD/contracts/proto:/workspace" -w /workspace bufbuild/buf lint
lint=0
$ docker run --rm -v "$PWD/contracts/proto:/workspace" -w /workspace bufbuild/buf build
build=0
$ docker run --rm -v "$PWD:/w" -w /w/contracts/proto bufbuild/buf breaking --against '/w/.git#ref=b424886,subdir=contracts/proto'
breaking=0
$ git diff --stat b424886 HEAD -- contracts/proto
(trống)
$ python3 -I contracts/proto/kiem-tra-enum.py
Enum Postgres trong db/: 85
Tep .proto: 11 | enum proto da doi chieu: 27
DAT: moi enum proto khop 1-1 voi enum Postgres; khong co district; khong co co bo qua ghi moc.
enum=0
```

## 4. OpenAPI

```
$ docker run --rm -v "$PWD:/w" -w /w python:3.12-slim sh -c "pip install -q openapi-spec-validator pyyaml && python -I contracts/openapi/kiem-tra-openapi.py"
1. Hop le OpenAPI 3.1     [OK] 10 tệp tách + specs/openapi.yaml
2. $ref treo              [OK] khong co $ref treo
3. Duong dan, trung lap   tong 212 duong dan (can 212)
4. Ban gop                [OK] ban gop bang dung ket qua gop cac tep tach
5. Thanh phan             [OK] moi thanh phan o dung mot tep, khong thanh phan mo coi
6. Dinh tuyen             [OK] moi duong dan dung service; moi mau deu dung
  identity 37, land-parcel 25, transaction 73, pricing 9, blockchain 8, notification 14, reporting 25, document 7, integration-gateway 14
  TONG                   212 duong dan, 232 thao tac
[SACH] contracts/openapi hop le, ban gop khop, dinh tuyen khop bang 1.9
exit=0
```

## 5. Ba script đối chiếu

```
$ python3 -I kiem-tra-ten.py               -> TONG SO DINH DANH CON LECH: 0        ten=0
$ python3 -I kiem-tra-doi-chieu.py
  Tong: 83 bang goc, 10 bang phan vung, 83 muc o chuong 03
  Tong: 85 enum, 379 gia tri
  Tong: 90 ma da nap | chuong 06 nhac 89 | chuong 07 nhac 85
  Tong: 190 dong gan quyen cho 4 vai tro
  Tong: 212 duong dan o openapi.yaml | chuong 07 nhac 199
TONG SO CHO CON LECH: 0                                                         dc=0
$ python3 -I contracts/events/kiem-tra-su-kien.py
Schema sự kiện trong schemas/: 43
Sự kiện trong catalog.yaml: 43
Tệp JSON đã đọc: 45
jsonschema: có jsonschema, đã kiểm metaschema 45 tệp và nạp thử 43 sự kiện (1 ca dương, 4 ca âm mỗi sự kiện)
SẠCH                                                                            sk=0
```

## 6. Nghiệm thu T0.1–T0.8b

| Task | Tiêu chí (13.6; T0.8b theo 13.14) | Đo lại | Đạt |
|---|---|---|---|
| T0.1 | `grep -c "NestJS\|Spring Boot"` = 0 ngoài lịch sử | `docs/02`: 1, dòng 1089 nằm trong "## 10. Lịch sử thay đổi" (dòng 1085); `docs/10`, `README.md`: 0 | có |
| T0.2 | không còn Argon2id trong CSDL sàn; `kiem-tra-ten.py` = 0 | `docs/06:487` chỉ còn "Argon2 trong chính sách mật khẩu của realm" Keycloak (đề xuất), không phải CSDL sàn; `docs/09`: 0; script = 0 | có |
| T0.3 | nạp 0 lỗi; kiểm thử đạt; số enum không đổi | 11 tệp 0 lỗi; 27/27; 85/379 | có |
| T0.4 | mỗi sự kiện một schema | 43/43/43, SẠCH | có |
| T0.5 | `buf lint` sạch | exit 0 (thêm build, breaking cũng 0) | có |
| T0.6 | hợp lệ 3.1, không trùng (219, nay 212) | 212, không trùng | có |
| T0.7 | nạp 0 lỗi; 85/379/100; 212; bản gộp khớp; ba script 0 | đúng | có |
| T0.8 | nạp 0 lỗi; 27 phép đạt; lệnh L1 cũ bị chặn hoặc không áp dụng; grep khoá cũ = 0; ba script + `kiem-tra-enum.py` = 0; 212 | đúng; grep khoá cũ ra 5 dòng, đều là lời kể lịch sử hoặc ca thử âm (G4) | có |
| T0.8b | sửa L1b: `value_type` khớp kiểu thật mọi dòng; danh sách cho phép bốn khoá nhóm sổ cái; `anchor_batch_interval_seconds` > 0 (13.14 dòng 267) | ba CHECK có ở `db/transaction/migrations/V001__init.sql:845,862,872`; lệnh tái hiện L1b bị chặn; mục L1b dưới | có |

## 7. Luật cứng

| Luật | Cách kiểm | Kết quả |
|---|---|---|
| Không cấp huyện | `grep -rni district db/ contracts/ specs/ docs/ README.md` (trừ docs/13): chỉ `contracts/proto/kiem-tra-enum.py` (mã cấm district). `quận\|huyện` trong `db/ contracts/ specs/`: chỉ lời chú "cấp huyện đã bỏ / không có cấp huyện". `docs/`: 7 dòng, đều là câu cấm hoặc giải thích NQ 1668 (`docs/06:451` là chữ "chuyện"). `admin_unit_level = city,ward,commune` | đạt |
| Không tắt được ghi mốc | mục L1b | đạt |
| Công dân chỉ VNeID | đường dẫn `/auth*`: `/auth/vneid/authorize-url`, `/auth/vneid/callback`, `/auth/refresh`, `/auth/logout`; không có register, signup, otp, kyc; `/admin/users/{id}/reset-password` là của cán bộ qua Keycloak (D-08). `document.document_type` 10 loại, không CCCD, CMND, hộ khẩu | đạt |
| Điều 55 đúng 4 khoản | `verification_condition_code = has_certificate,no_dispute,no_seizure,within_term` | đạt |
| 72 giờ không nới | T1–T5 | đạt |
| `rejected` ≠ `returned` | `case_state` có cả hai, tách biệt | đạt |
| Danh mục hành chính có phiên bản | T26–T27 | đạt |
| `system_admin` không đọc hồ sơ, ở tầng truy vấn | `pg_policies` = 0; `grep -c "CREATE POLICY" specs/schema.sql` = 0. Đã ghi là việc mở trước V2 ở `docs/13` mục 13.14 (dòng 271-273). Không tính là lỗi V0 | đạt (mức mô tả) |
| Không cột mật khẩu cán bộ | cột `identity` khớp `password\|passwd\|pwd\|secret\|totp_key\|recovery`: 0; T19 = 0 dòng | đạt |
| Giao diện, `reports/screens/` | chưa có mã giao diện, chưa có thư mục ảnh | không áp dụng ở Mốc 0 |

## L1b chi tiết

### Lệnh tái hiện của `reports/V0-lan-2.md`, chạy nguyên văn (siêu người dùng, CSDL `sandat` nạp sạch)

```
BEGIN
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_ledger_keys_allowlist"
DETAIL:  Failing row contains (anchor_enabled, false, string, automation, Khoi phuc cong tac, null, null, null, null, f, t, 2026-12-10 05:59:05.173535+00, 2026-12-10 05:59:05.173535+00, 1).
ERROR:  current transaction is aborted, commands ignored until end of transaction block
ERROR:  current transaction is aborted, commands ignored until end of transaction block
ROLLBACK
```
Lỗi L1b đã đóng.

### Thử thêm bằng tài khoản ứng dụng `app_tx` (không siêu người dùng, không chủ bảng)

Mỗi lệnh một `BEGIN ... ROLLBACK`. Kịch bản: `docker exec -i v0c-pg sh -c "psql -X -U app_tx -d sandat 2>&1" < l1b.sql` (tệp ở scratchpad của phiên, nội dung đúng các lệnh liệt kê dưới). Đầu ra xác nhận `nguoi_chay = app_tx`, `sieu = f`.

| Nhóm | Lệnh | Kết quả |
|---|---|---|
| A. Bốn lệnh của `reports/V0.md` | `UPDATE value='false' / is_editable=true / DELETE` trên `anchor_enabled`; `anchor_immediate = '[]'` | `UPDATE 0`, `UPDATE 0`, `DELETE 0` (không áp dụng); lỗi trigger "phai chua du ..." |
| B1. Tên trong nhóm, khác kiểu, khác hoa thường | INSERT `anchor_enabled` boolean; `ANCHOR_ENABLED` boolean; `Anchor_Enabled` = `"false"` string; `anchor_enabled` = `"false"` string; = `0` integer; = `0` decimal; `anchor_mode` = `"off"` enum; `anchor_enabled` = `{"on":false}` object; = `[]` array; = JSON `null` boolean; `anchor_immediate ` (dấu cách cuối) = `[]`; `Anchor_immediate` = `[]`; ` anchor_enabled` (dấu cách đầu); `anchor\t_enabled` (tab) | 14/14 bị chặn `chk_setting_ledger_keys_allowlist` |
| B1'. Giá trị, nhãn SQL NULL | `value = NULL`; `value_type = NULL` | 2/2 bị chặn `NOT NULL` |
| B2. Tên đồng nghĩa trong nhóm | `anchoring_on`, `ledger_write_on`, `ledger_anchoring_on`, `blockchain_enabled`, `hash_chain_enabled`, `onchain_write`, `besu_enabled`, `ndachain_enabled`, `merkle_batch_enabled`, `notarize_decisions` (boolean), `NOTARIZATION` = `"off"` string | 11/11 bị chặn `chk_setting_ledger_keys_allowlist` |
| B3. Unicode, ký tự chèn trong tên | `аnchor_enabled` (chữ `а` Kirin U+0430, hex `d0b06e63686f72...`); `ａnchor_enabled` (U+FF41); `anc​hor_enabled` (khoảng trắng độ rộng 0); `an­chor_enabled` (gạch nối mềm); `lеdger_write_on` (`е` Kirin U+0435); `аnchor_immediate` = `[]` (Kirin); `anc hor_enabled` (dấu cách giữa); `anch0r_enabled` | **8/8 `INSERT 0 1`** — xem G1 |
| B4. Tên ngoài nhóm từ khoá | `skip_x`, `skip_timestamping`, `tsa_enabled`, `timestamping_enabled`, `pki_signing_enabled` (boolean) | 5/5 `INSERT 0 1` — giới hạn đã ghi ở `docs/03-mo-hinh-du-lieu.md:1936`; xem G2 |
| C. Đổi kiểu bốn khoá cho phép | `anchor_immediate` → boolean `false`; → object; → JSON `null`; → SQL NULL; → chuỗi gộp ba loại | 5/5 bị chặn (trigger × 4, `NOT NULL` × 1) |
| | `anchor_batch_interval_seconds` → decimal `0.5`; → string `"600"`; → JSON `null`; → `-1` | 4/4 bị chặn (`allowlist` × 1, `chk_setting_anchor_interval` × 3) |
| | `anchor_batch_interval_seconds` = `1e30`; = `2147483647` | `UPDATE 1` × 2 — `CẦN CHỐT: T0.8-ANCHOR-INTERVAL-MAX`, xem G3 |
| | `ledger_primary_network` → nhãn string; = `"none"`; = `"off"`; = `"Besu"`; → object | 5/5 bị chặn (`allowlist` × 2, `chk_setting_ledger_primary` × 3) |
| | `ledger_secondary_network` → boolean `false` | bị chặn `allowlist` |
| | `ledger_secondary_network` = `"none"` | `UPDATE 1` (giá trị hợp lệ: pha không ghi kép, đúng thiết kế) |
| D. Đổi `key` | `anchor_batch_interval_seconds` → `anchor_enabled`; khoá thường `auto_rebalance_load` → `anchor_enabled`; `anchor_immediate` → `anchor_immediate_old` | 3/3 bị chặn "khong duoc doi key" |
| E. Đường ghi khác | `INSERT ... ON CONFLICT DO UPDATE` đặt `anchor_immediate = []`; đặt chu kỳ `0`; `COPY ... FROM STDIN` chèn `anchor_enabled` khai string và khai boolean | 4/4 bị chặn |
| | `anchor_immediate`: bỏ `legal_data_change`; mảng lồng; bọc object; đổi `is_editable` | 4/4 bị chặn |
| | `anchor_immediate`: thêm `"none"` | `UPDATE 1` (chỉ thêm, đúng thiết kế) |
| | `DELETE` một dòng, `DELETE` cả bảng, `TRUNCATE system_setting CASCADE`, `TRUNCATE system_setting_history, system_setting` | 4/4 bị chặn |
| F. Cách của siêu người dùng, chạy bằng `app_tx` | `SET LOCAL session_replication_role = replica` | `ERROR:  permission denied to set parameter "session_replication_role"` |
| | `ALTER TABLE ... DISABLE TRIGGER trg_system_setting_guard_upd` | `ERROR:  must be owner of table system_setting` |
| | `ALTER TABLE ... DROP CONSTRAINT chk_setting_ledger_keys_allowlist` | `ERROR:  must be owner of table system_setting` |
| | `CREATE FUNCTION public.x()` | `ERROR:  permission denied for schema public` |
| G. Trạng thái cuối | | `so_khoa = 34`, `khoa_so_cai = 4` |

Siêu người dùng (`postgres`): `SET LOCAL session_replication_role = replica; DELETE ... WHERE key='anchor_immediate'` → `DELETE 1`. Giới hạn này đã ghi ở `docs/03-mo-hinh-du-lieu.md:1936`, `db/README.md:51-52`, `specs/kiem-thu-rang-buoc.md:164-166` và là việc mở trước V2 ở `docs/13-ke-hoach-thuc-thi.md:273`. Không tính là lỗi V0, đúng như giao việc.

Tìm cột dạng công tắc trên toàn CSDL (`anchor|ledger|skip|bypass|enabled|disabled|requires|notar|tsa|chain`): 33 cột, không cột nào bật tắt ghi mốc (`document_type.ocr_enabled`, `requires_digital_signature`, `requires_notarization`, `officer.mfa_enabled`, `role.requires_data_scope`, `system_setting.requires_leader_approval`... là cờ nghiệp vụ khác). Enum nhóm sổ cái: `anchor_status = pending,submitted,confirmed,failed`, `anchor_mode = batch,immediate`, `anchor_network = local_hash_chain,besu,ndachain`; không có giá trị kiểu `skipped`, `disabled`. `anchor_cross_check_status` có `not_applicable` (đối chiếu primary–secondary khi không ghi kép), không phải bỏ qua ghi mốc.

## 8. Nhất quán

- L2: `grep -rnE '\b219\b' docs/ README.md CLAUDE.md` chỉ ra `docs/13:109,262`, đều là ghi chú lịch sử. Không dòng nào gọi `specs/schema.sql` hay `specs/openapi.yaml` là nguồn chuẩn (`docs/07:440` ghi "nay nguồn chuẩn ..." theo đúng nghĩa bản gộp). Số phép thử: `README.md:38` và `specs/kiem-thu-rang-buoc.md:6` đều 27.
- L3: `docs/11` không còn "Argon", "sàn tự", "do sàn lưu". Không chỗ nào nói sự kiện nghiệp vụ đi RabbitMQ (`docs/05:401`, `docs/11:715` ghi rõ điều ngược lại).
- docs/12: `grep -oE '^\| *`?[A-Z0-9]+-[0-9]+' docs/12-viec-can-chot.md | tr -d '|` ' | sort | uniq -d` trống — **0 mã trùng**. 107 dòng `CC-`, từ `CC-01` đến `CC-108`, thiếu đúng `CC-07` (dòng 27 đã giải thích là để trống có chủ ý). Câu ghi chú `docs/12-viec-can-chot.md:29`: "sáu mục `CC-103` đến `CC-108` ở Phần 1" khớp sáu dòng 77–82, đều nằm trong Phần 1 (dòng 33–85); mã `CẦN CHỐT` ở sáu dòng: `T0.5-VERIFICATION-CODE`, `T0.5-PRICE-POSITION`, `T0.5-PRICE-ROUNDING`, `T0.5-INTERNAL-AUTH`, `T0.8-ADMIN-UNIT-GEOMETRY`, `T0.8-ANCHOR-INTERVAL-MAX`. Một chỗ câu chữ không khớp: xem G5.
- Số liệu báo cáo T0.8b (`specs/kiem-thu-rang-buoc.md`): CHECK 240, chín lệnh T22 (5 + 2 + 2), 34 khoá — đo lại đúng. Một chỗ lệch nhỏ giữa `.sql` và `.md`: G6.

## Ghi nhận, không chặn

**G1. Danh sách cho phép theo tên không chặn tên có ký tự Unicode trông giống, ký tự vô hình hoặc dấu cách chen giữa.** `db/transaction/migrations/V001__init.sql:862-866` chỉ so biểu thức chính quy ASCII `(anchor|ledger|blockchain|chain|besu|ndachain|merkle|notar)`, không có ràng buộc dạng của `key`. Tài khoản ứng dụng chèn được `аnchor_enabled` (chữ `а` Kirin) = `false` khai `boolean`, hiển thị y hệt `anchor_enabled`; chèn được cả `аnchor_immediate` = `[]`. Truy vấn (a) của T22 cũng không thấy các dòng này. Tôi không tính là lỗi luật cứng: tên khác byte với khoá mà mã có thể đọc, nên cùng loại với "tên ngoài nhóm" mà `docs/03-mo-hinh-du-lieu.md:1936` đã ghi giới hạn ("không bắt được mọi tên có thể đặt cho một công tắc") và bảo đảm chính vẫn là mã ghi mốc không đọc khoá nào. Nhưng câu `specs/kiem-thu-rang-buoc.md:162` ("khoá tên thuộc nhóm sổ cái chỉ được là bốn khoá cho phép") hiểu theo mắt người đọc là chưa đúng hoàn toàn, và màn hình cấu hình sẽ hiện một dòng trông như công tắc. Đề xuất (chủ hợp đồng quyết): thêm `CHECK (key ~ '^[a-z][a-z0-9_]*$')`, khớp quy ước định danh snake_case tiếng Anh ở `CLAUDE.md`; đã kiểm 34/34 khoá nạp sẵn thoả dạng này. Lệnh tái hiện:
```bash
docker run -d --name v0c-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
PSQL="docker exec -i v0c-pg psql -U postgres -d sandat" bash db/nap-thu.sh
docker exec -i v0c-pg sh -c "psql -X -U postgres -d sandat 2>&1" <<'EOF'
CREATE ROLE app_tx LOGIN NOSUPERUSER;
GRANT USAGE ON SCHEMA "transaction", common, public TO app_tx;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "transaction" TO app_tx;
EOF
docker exec -i v0c-pg sh -c "psql -X -U app_tx -d sandat 2>&1" <<'EOF'
BEGIN;
INSERT INTO "transaction".system_setting (key,value,value_type,group_code,name)
VALUES (U&'\0430nchor_enabled','false','boolean','automation','x');
SELECT key, encode(convert_to(key,'UTF8'),'hex') FROM "transaction".system_setting WHERE value_type='boolean' AND key LIKE '%nchor%';
ROLLBACK;
EOF
docker rm -f v0c-pg
```
Kết quả nguyên văn:
```
BEGIN
INSERT 0 1
      key       |             encode             
----------------+--------------------------------
 аnchor_enabled | d0b06e63686f725f656e61626c6564
(1 row)

ROLLBACK
```

**G2. Nhóm từ khoá không gồm thành phần lớp một ngoài chuỗi băm.** Ràng buộc 6 mô tả lớp một là chuỗi băm cộng ký số PKI cộng dấu thời gian TSA; nhóm từ khoá có `chain`, `notar` nhưng không có `tsa`, `timestamp`. `tsa_enabled`, `timestamping_enabled`, `pki_signing_enabled` chèn được (B4). Đã thuộc giới hạn ghi ở `docs/03:1936`. Nếu thêm, không dùng `sign` vì trùng khoá nạp sẵn `auto_assign_by_area`.

**G3. `anchor_batch_interval_seconds` không có cận trên ở CSDL.** Đặt được `1e30` và `2147483647`. Ba quyết định pháp lý nằm trong `anchor_immediate` nên không bị ảnh hưởng; các loại còn lại (`restriction_add`, `retention_destruction`...) có thể chờ lô gần như vô hạn. Đã đánh `CẦN CHỐT: T0.8-ANCHOR-INTERVAL-MAX` ở `db/transaction/migrations/V001__init.sql:869-871`, `docs/03:1934`, `docs/12` `CC-108`, `docs/13:274`. Không đoán số.

**G4. Tiêu chí T0.8 "`grep` tên khoá cũ = 0" không còn đúng theo nghĩa đen.** `grep -rn anchor_enabled db/ docs/ contracts/ specs/ README.md` ra 5 dòng: `db/README.md:45`, `docs/13-ke-hoach-thuc-thi.md:266` (lời kể lịch sử L1b), `specs/kiem-thu-rang-buoc.sql:174,177`, `specs/kiem-thu-rang-buoc.md:140` (ca thử âm do V0 lần 2 yêu cầu thêm). Không dòng nào khai khoá. Đề xuất điều phối viên sửa câu tiêu chí ở `docs/13:123` thành "không có khoá hay cột tên đó trong lược đồ".

**G5. `docs/12-viec-can-chot.md:29` mô tả nguồn gốc chưa đúng cho `CC-108`.** Câu ghi các mục "phát sinh khi viết hợp đồng gRPC (T0.5) và khi chặn sửa danh mục hành chính ở CSDL (T0.8, T0.8b)"; nhưng `CC-108` (dòng 82) phát sinh từ ràng buộc khoá cấu hình sổ cái ở T0.8b, không phải từ danh mục hành chính. Số mục và dải mã khớp.

**G6. T22 ghi hai số lệnh khác nhau.** `specs/kiem-thu-rang-buoc.sql:156` in "8 lenh dung lai cong tac"; `specs/kiem-thu-rang-buoc.md:140` ghi "chín lệnh"; tệp `.sql` thực chạy 9 lệnh (mục 7 gồm hai `UPDATE`).

**G7. Trạng thái và phạm vi ở `docs/13`.** `docs/13-ke-hoach-thuc-thi.md:267` vẫn ghi T0.8b "Đã làm, chờ hợp nhất và chạy lại V0" trong khi đã hợp nhất (`c103999`). Bảng 13.6 không có dòng T0.8b (chỉ có ở 13.14), nên tiêu chí nghiệm thu T0.8b chỉ suy từ ghi chú 13.14. `system_setting.requires_leader_approval` của `anchor_immediate` đổi được bằng tài khoản ứng dụng (`UPDATE 1`); không ảnh hưởng ba loại bắt buộc vì CSDL vẫn giữ, chỉ ghi nhận.

## Cần sửa hợp đồng

Không có mục bắt buộc. Đề xuất, chủ hợp đồng và điều phối viên quyết:
1. `db/transaction/migrations/V001__init.sql` (`system_setting`): thêm CHECK dạng khoá `^[a-z][a-z0-9_]*$` (G1); cân nhắc thêm `tsa|timestamp` vào nhóm từ khoá (G2); thêm ca Unicode vào T22. Sinh lại `specs/schema.sql`.
2. `specs/kiem-thu-rang-buoc.sql:156`: "8 lenh" → "9 lenh" (G6).
3. `docs/12-viec-can-chot.md:29`: sửa nguồn gốc của `CC-108` (G5).
4. `docs/13-ke-hoach-thuc-thi.md:123,267` và bảng 13.6: câu tiêu chí grep (G4), trạng thái T0.8b, dòng T0.8b trong 13.6 (G7).

## CẦN CHỐT gặp phải

- `T0.8-ANCHOR-INTERVAL-MAX` (`CC-108`): cận trên chu kỳ gom lô ở CSDL. Chủ đầu tư. Không chặn V0.
- `T0.8-ADMIN-UNIT-GEOMETRY` (`CC-107`): chỉnh ranh giới, tâm không kèm thay đổi pháp lý. Không chặn V0.
- `T0.3-INTEGRATION-SCHEMA`: sáu bảng `integration-gateway` ở `land_parcel` hay schema riêng. Không chặn V0.
- 24 đường dẫn định tuyến `[CẦN CHỐT]` gán theo đề xuất (mục 4). Không chặn V0.

## Phạm vi không áp dụng ở V0

Mốc 0 chưa có service, web, mobile (không có thư mục mã nguồn): không có build hay test mã; không có `reports/screens/`; chưa có tiêu chí 11.4/11.6 cho Mốc 0; không có mã để kiểm "enum ngoài `db/`", form mật khẩu cổng công dân hay đường tắt ghi mốc trong mã. RLS và `CREATE POLICY` chưa có, đã ghi là việc mở trước V2 ở `docs/13` mục 13.14.

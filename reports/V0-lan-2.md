# V0 lần 2 — Nghiệm thu Mốc 0 sau T0.8

- Nhánh: `moc-0`, HEAD `5aeeec2` (`git branch --show-current` = `moc-0`).
- Ngày chạy: 10/12/2026. Người chạy: subagent `verifier`.
- Chỉ đọc và chạy lệnh. Không sửa tệp nào ngoài tệp này. Sau khi chạy, `git status --short` trống (hai lệnh sinh bản gộp không đổi tệp nào).
- Container `v0b-pg` (`postgis/postgis:16-3.4`, PostgreSQL 16.4, PostGIS 3.4.3), không map cổng, đã xoá (`docker rm -f v0b-pg`). Không đụng container khác.

## Kết luận

| Mục | Nội dung | Kết luận |
|---|---|---|
| 1 | Nạp lược đồ trên PostGIS thật, 27 phép thử ràng buộc, nạp `specs/schema.sql` riêng, hai bản gộp sinh lại không đổi | **ĐẠT** |
| 2 | Đếm enum, giá trị, bảng, trigger, hàm | **ĐẠT** (85 / 379 / 100, trigger 95, hàm 11) |
| 3 | `buf lint`, `buf build`, `buf breaking`, `kiem-tra-enum.py` | **ĐẠT** |
| 4 | `kiem-tra-openapi.py`, 212 đường dẫn | **ĐẠT** |
| 5 | `kiem-tra-ten.py`, `kiem-tra-doi-chieu.py`, `kiem-tra-su-kien.py` | **ĐẠT** |
| 6 | Nghiệm thu T0.1–T0.8 theo mục 13.6 | **ĐẠT theo đúng cột "Nghiệm thu" của 13.6**; nhưng L1 chưa kín, xem mục L1 |
| 7 | Luật cứng | **KHÔNG ĐẠT**: ràng buộc 6, CSDL vẫn cho tạo lại khoá `anchor_enabled` = `false` (lỗi L1b) |
| 8 | Nhất quán (L2, L3, docs/12) | **ĐẠT** (còn ghi nhận nhỏ) |
| L1 | Bốn lệnh tái hiện cũ; thử cách khác để dựng lại công tắc | **KHÔNG ĐẠT**: bốn lệnh cũ bị chặn hoặc không áp dụng; một cách khác vẫn qua |
| L2 | Nguồn chuẩn, 219, số phép thử cũ | **ĐẠT** |
| L3 | `docs/11` theo D-08, RabbitMQ | **ĐẠT** |
| L4 | `admin_unit` không sửa, không xoá; kiểm thử không phụ thuộc ngày chạy | **ĐẠT** |
| docs/12 | Mã CC trùng trong cột mã | **ĐẠT** (0 mã trùng) |

**Tổng thể: KHÔNG ĐẠT.** Còn một lỗi thuộc ràng buộc 6 ở tầng CSDL (L1b). Mọi phần còn lại đạt.

### Lỗi phải sửa

**L1b (ràng buộc 6). Ràng buộc `chk_setting_no_anchor_switch` chỉ kiểm nhãn `value_type`, không kiểm kiểu thật của giá trị.** Task làm lại: **T0.8** (`contract-owner`, phạm vi `db/`, `specs/`, `docs/03`).

- `db/transaction/migrations/V001__init.sql:844-845`:
  ```sql
  CONSTRAINT chk_setting_no_anchor_switch CHECK (
    NOT (key ~* '(anchor|ledger)' AND value_type = 'boolean'))
  ```
  Chèn khoá `anchor_enabled`, giá trị JSON `false` (kiểu thật là boolean) nhưng khai `value_type = 'string'`, thì lệnh qua. Khai `integer` với `0`, hoặc `enum` với `"off"` (khoá `anchor_mode`), cũng qua. Sau lệnh chèn, chính câu truy vấn T22 của `specs/kiem-thu-rang-buoc.sql` trả về 1 dòng, tức CSDL cho phép đúng trạng thái mà phép thử của dự án coi là vi phạm.
- Các câu khẳng định sai vì lỗi này: `specs/kiem-thu-rang-buoc.md:162` ("không thêm lại được khoá kiểu đó"), `docs/03-mo-hinh-du-lieu.md:1932` ("để không thêm lại được một công tắc ghi mốc"). `db/README.md:44` đúng về câu chữ ("khoá `boolean`") nhưng không chặn được việc dựng lại công tắc.
- Lệnh tái hiện:
  ```bash
  docker run -d --name v0b-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
  PSQL="docker exec -i v0b-pg psql -U postgres -d sandat" bash db/nap-thu.sh
  docker exec -i v0b-pg sh -c "psql -X -U postgres -d sandat 2>&1" <<'EOF'
  BEGIN;
  INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name, is_editable)
  VALUES ('anchor_enabled', 'false', 'string', 'automation', 'Khoi phuc cong tac', true);
  SELECT key, value, jsonb_typeof(value) AS kieu_json, value_type, is_editable FROM "transaction".system_setting WHERE key='anchor_enabled';
  SELECT 'system_setting' AS noi, key AS ten FROM "transaction".system_setting
   WHERE key ILIKE '%anchor%enabl%' OR (key ILIKE '%anchor%' AND value_type = 'boolean')
  UNION ALL
  SELECT table_schema || '.' || table_name, column_name FROM information_schema.columns
   WHERE column_name ILIKE '%anchor%enabl%';
  ROLLBACK;
  EOF
  docker rm -f v0b-pg
  ```
  Kết quả nguyên văn:
  ```
  BEGIN
  INSERT 0 1
        key       | value | kieu_json | value_type | is_editable 
  ----------------+-------+-----------+------------+-------------
   anchor_enabled | false | boolean   | string     | t
  (1 row)

        noi       |      ten       
  ----------------+----------------
   system_setting | anchor_enabled
  (1 row)

  ROLLBACK
  ```
- Hướng sửa (chủ hợp đồng chọn): kiểm thêm `jsonb_typeof(value) = 'boolean'`, hoặc một CHECK chung buộc `value_type` khớp `jsonb_typeof(value)`; và/hoặc cấm tên khoá dạng `anchor...enabl...` bất kể kiểu, đúng như điều kiện T22 đang tìm. Thêm ca này vào T22.

---

## 1. Lược đồ trên PostgreSQL 16 + PostGIS thật

```
$ docker run -d --name v0b-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
$ docker exec v0b-pg psql -U postgres -d sandat -c "CREATE DATABASE trong TEMPLATE template0" -c "CREATE DATABASE gop TEMPLATE template0"
CREATE DATABASE
CREATE DATABASE
$ PSQL="docker exec -i v0b-pg psql -U postgres -d trong" bash db/nap-thu.sh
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
$ docker exec -i v0b-pg psql -X -q -U postgres -d gop -v ON_ERROR_STOP=1 < specs/schema.sql
NOTICE:  schema "land_parcel" already exists, skipping
gop_exit=0
$ PSQL="docker exec -i v0b-pg psql -U postgres -d sandat" bash db/nap-thu.sh | tail -1
Đã nạp 11 tệp migration, không lỗi.
```
`pg_dump --schema-only --no-owner` của `trong` (nạp bằng migration) và `gop` (nạp bản gộp): cả hai 9013 dòng, `diff` 0 dòng.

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

Kiểm thử ràng buộc: `docker exec -i v0b-pg sh -c "psql -X -U postgres -d trong 2>&1" < specs/kiem-thu-rang-buoc.sql`, exit 0. Trích dòng tiêu đề, lỗi, kết quả của T22–T27 (T1–T21 cho đúng các dòng như `reports/V0.md` mục 1):
```
### T22. ... -> phai ra 0 dong; cac khoa anchor* con lai; them cong tac boolean ghi moc/so cai -> BI CHAN
(0 rows)
 anchor_batch_interval_seconds | 600                                                      | t
 anchor_immediate              | ["case_approval", "case_rejection", "legal_data_change"] | t
ERROR:  new row for relation "system_setting" violates check constraint "chk_setting_no_anchor_switch"
### T23. anchor_immediate: dat [] -> BI CHAN; bo legal_data_change -> BI CHAN; dat kieu object -> BI CHAN; them loai restriction_add -> THANH CONG (rollback)
ERROR:  system_setting anchor_immediate phai chua du case_approval, case_rejection, legal_data_change: chi duoc them loai, khong duoc bot (CLAUDE.md rang buoc 6)
ERROR:  (cùng lỗi, lần 2)
ERROR:  (cùng lỗi, lần 3)
UPDATE 1
 anchor_immediate | ["case_approval", "case_rejection", "legal_data_change", "restriction_add"]
### T24. anchor_immediate: DELETE -> BI CHAN; doi is_editable -> BI CHAN; doi key -> BI CHAN; TRUNCATE ... CASCADE -> BI CHAN
ERROR:  system_setting: khong duoc xoa khoa cau hinh (DELETE)
ERROR:  system_setting anchor_immediate: khong duoc doi is_editable
ERROR:  system_setting anchor_immediate: khong duoc doi key
ERROR:  system_setting: khong duoc xoa khoa cau hinh (TRUNCATE)
 anchor_immediate | ["case_approval", "case_rejection", "legal_data_change"] | t
 so_khoa_cau_hinh = 34
### T25. ...
ERROR:  system_setting case_code_province_prefix: is_editable = false khong chuyen lai thanh true
ERROR:  system_setting: khong duoc xoa khoa cau hinh (DELETE)
ERROR:  system_setting: khong duoc xoa khoa cau hinh (DELETE)
UPDATE 1
### T26. admin_unit: sua ten, cap, don vi cha, ranh gioi -> BI CHAN; DELETE -> BI CHAN; TRUNCATE ... CASCADE -> BI CHAN
INSERT 0 1
ERROR:  admin_unit GL-9001 co phien ban: khong sua truc tiep ma, ten, cap, don vi cha, ranh gioi; tao ban ghi moi   (× 4)
ERROR:  admin_unit co phien ban: khong duoc xoa (DELETE), dong hieu luc bang valid_to va status
ERROR:  admin_unit co phien ban: khong duoc xoa (TRUNCATE), dong hieu luc bang valid_to va status
### T27. ...
UPDATE 1
ERROR:  admin_unit GL-9001 da dong hieu luc ngay 2025-07-01: khong mo lai, khong doi ngay   (× 2)
ERROR:  admin_unit GL-9001: trang thai chi di tu active sang merged hoac dissolved (dang merged, yeu cau active)
ERROR:  admin_unit GL-9001: trang thai chi di tu active sang merged hoac dissolved (dang merged, yeu cau dissolved)
 GL-9001 | merged | 2020-01-01 | 2025-07-01
```

Đối chiếu từng phép với `specs/kiem-thu-rang-buoc.md`:

| Phép | Kỳ vọng | Thực tế | Khớp |
|---|---|---|---|
| T1 | ép 72 giờ | `72`, `3 days`, `t`, `t` | có |
| T2, T3, T4 | bị chặn | lỗi trigger 72 giờ × 3 | có |
| T5 | thành công, giữ 72 giờ | `UPDATE 1`, `processing`, `3 days` | có |
| T6 | chặn `chk_icl_masked` | đúng, trên `integration_call_log_2026m12` | có |
| T7 | thành công | `INSERT 0 1` | có |
| T8 | chặn `chk_icl_payload` | đúng | có |
| T9, T10 | chặn `chk_officer_credential` | hai lỗi | có |
| T11 | thành công, `keycloak`, `mfa_enabled = t` | `cb-9003 | keycloak | gia-lap-sub-9003 | t` | có |
| T12 | thành công | `INSERT 0 1` | có |
| T13 | chặn, "Phải giải chấp trước khi chuyển nhượng" | đúng | có |
| T14 | nháp chèn được, chuyển `received` bị chặn | `INSERT 0 1` rồi lỗi | có |
| T15 | hai lệnh thành công | `INSERT 0 1` × 2 | có |
| T16 | chặn BR-084 | 230.00 > 200.00 | có |
| T17 | chặn | đúng | có |
| T18 | trigger và chỉ mục trên `shared.transaction_case` | 2 dòng | có |
| T19 | 0 dòng | `(0 rows)` | có |
| T20 | lần đầu chặn, lần sau thành công | đúng, `kc-cred-gia-lap-2 | revoked | t` | có |
| T21 | hai outbox ghi được, audit lần hai bị chặn, còn 1 dòng | đúng, `so_dong_audit = 1` | có |
| T22 | 0 dòng; còn `anchor_batch_interval_seconds`, `anchor_immediate`; thêm công tắc bị chặn | đúng | có |
| T23 | ba lệnh đầu chặn, thêm loại thành công | đúng | có |
| T24 | bốn lệnh bị chặn, còn 34 khoá | đúng | có |
| T25 | ba lệnh đầu chặn, sửa giá trị thành công | đúng | có |
| T26 | sáu lệnh bị chặn | 4 + DELETE + TRUNCATE | có |
| T27 | lệnh đầu thành công, bốn lệnh sau chặn | đúng, `merged`, `2025-07-01` | có |

27/27 khớp. Lưu ý: T22 chỉ thử khoá `ledger_write_on` khai `boolean`; không thử khoá khai kiểu khác mang giá trị boolean (L1b).

## 2. Đếm đối tượng

Lọc 10 schema của sàn. `trong` và `gop` cho cùng số:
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
 enum|85
 gia_tri|379
 enum_toan_csdl_ngoai_ext|85
 index|326
 trigger|95
 ham|11
 con_f|98
 con_c|238
 con_u|37
 con_p|100
 system_setting|34
```
Tổng bảng cộng tay: 8+0+7+21+17+7+4+5+3+28 = 100. Khớp kỳ vọng 85/379/100, trigger 95, hàm 11, và bảng "Sau T0.8" ở `specs/kiem-thu-rang-buoc.md` (CHECK 238, khoá chính + UNIQUE 137, khoá ngoại 98, chỉ mục 326, 34 khoá cấu hình). Mười một hàm: `blockchain.enforce_hash_chain_link`, `common.forbid_update_delete`, `common.set_updated_at`, `identity.forbid_data_subject_deadline_change`, `identity.set_data_subject_request_deadline`, `land_parcel.guard_admin_unit_version`, `shared.check_case_submit_requirements`, `shared.check_case_type_compatibility`, `transaction.check_heir_share_total`, `transaction.check_lease_within_parcel_term`, `transaction.guard_system_setting`.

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
`b424886` là commit báo cáo V0 lần 1; proto không đổi từ đó.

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
Thay đổi OpenAPI ở T0.8 (`git diff b424886 HEAD -- contracts/openapi/`): chỉ hai đoạn mô tả trong `transaction-service.openapi.yaml` (bỏ ví dụ `anchor_enabled`), không đổi đường dẫn hay lược đồ.

## 5. Ba script đối chiếu

```
$ python3 -I kiem-tra-ten.py          -> TONG SO DINH DANH CON LECH: 0   ten=0
$ python3 -I kiem-tra-doi-chieu.py
  Tong: 83 bang goc, 10 bang phan vung, 83 muc o chuong 03
  Tong: 85 enum, 379 gia tri
  Tong: 90 ma da nap | chuong 06 nhac 89 | chuong 07 nhac 85
  Tong: 190 dong gan quyen cho 4 vai tro
  Tong: 212 duong dan o openapi.yaml | chuong 07 nhac 199
TONG SO CHO CON LECH: 0      dc=0
$ python3 -I contracts/events/kiem-tra-su-kien.py
Sự kiện ở docs/04-api.md mục 4.2: 43
Schema sự kiện trong schemas/: 43
Sự kiện trong catalog.yaml: 43
Tệp JSON đã đọc: 45
jsonschema: ... đã kiểm metaschema 45 tệp và nạp thử 43 sự kiện (1 ca dương, 4 ca âm mỗi sự kiện)
SẠCH      sk=0
```

## 6. Nghiệm thu T0.1–T0.8 (mục 13.6)

| Task | Tiêu chí 13.6 | Đo lại | Đạt |
|---|---|---|---|
| T0.1 | `grep -c "NestJS\|Spring Boot"` = 0 ngoài lịch sử thay đổi | `docs/02`: 1, dòng 1089, trong "## 10. Lịch sử thay đổi" (dòng 1085). `docs/10`, `README.md`: 0 | có |
| T0.2 | `docs/06`, `docs/09` không còn Argon2id trong CSDL sàn; `kiem-tra-ten.py` = 0 | không đổi so với lần 1; script = 0 | có |
| T0.3 | nạp 0 lỗi; kiểm thử đạt; số enum không đổi | 11 tệp 0 lỗi; 27/27; số enum đã kiểm ở lần 1 | có |
| T0.4 | mỗi sự kiện một schema | 43/43/43, SẠCH | có |
| T0.5 | `buf lint` sạch | exit 0 | có |
| T0.6 | hợp lệ 3.1, không trùng (219, nay 212) | 212, không trùng | có |
| T0.7 | nạp 0 lỗi; 85/379/100; 212; bản gộp khớp; ba script 0 | đúng | có |
| T0.8 | nạp 0 lỗi; 27 phép đạt; lệnh L1 cũ bị chặn hoặc không áp dụng; grep khoá cũ = 0; ba script + `kiem-tra-enum.py` = 0; 212 | đúng từng điều | có theo 13.6; **phải làm lại vì L1b** |

## 7. Luật cứng

| Luật | Cách kiểm | Kết quả |
|---|---|---|
| Không cấp huyện | `grep -rni district db/ contracts/ specs/ docs/ README.md` (trừ docs/13): chỉ `contracts/proto/kiem-tra-enum.py` (code cấm district). `quận\|huyện` trong `db/ contracts/ specs/`: chỉ lời chú "không có cấp huyện". `docs/`: 7 dòng, đều là câu cấm hoặc giải thích NQ 1668 (`docs/06:451` là từ "chuyện"). `admin_unit_level = {city,ward,commune}` | đạt |
| Không tắt được ghi mốc | `grep -rn anchor_enabled db/ docs/ contracts/ specs/ README.md CLAUDE.md`: trống. Không có cờ, cột, biến môi trường, trường proto/OpenAPI/sự kiện nào bỏ qua ghi mốc (mục L1). **Nhưng** CSDL cho tạo lại `anchor_enabled` = `false` khi khai `value_type` khác `boolean` | **không đạt (L1b)** |
| Công dân chỉ VNeID | đường dẫn xác thực: `/auth/vneid/authorize-url`, `/auth/vneid/callback`, `/auth/refresh`, `/auth/logout`; `/admin/users/{id}/reset-password` là của cán bộ qua Keycloak. Không register, signup, OTP, KYC. `document_type` 10 loại, không CCCD, CMND, hộ khẩu | đạt |
| Điều 55 đúng 4 khoản | `verification_condition_code = {has_certificate,no_dispute,no_seizure,within_term}` | đạt |
| 72 giờ không nới | T1–T5 | đạt |
| `rejected` ≠ `returned` | `case_state` có cả hai, tách biệt | đạt |
| Danh mục hành chính có phiên bản | T26–T27 và mục L4 | đạt |
| `system_admin` không xem hồ sơ, ở tầng truy vấn | `docs/06:334`, `:441`, `:443`, `:450-451` có mô tả. `grep -c "CREATE POLICY" specs/schema.sql` = 0. Đã ghi là việc mở trước V2 ở `docs/13` mục 13.14 ("Row level security và tách quyền `system_admin` ở tầng CSDL ... phải xong trước khi đóng V2"). Không tính là lỗi V0 | đạt (mức mô tả) |
| Không cột mật khẩu cán bộ | `grep -rn -iE 'password\|passwd\|pwd\|secret\|totp_key\|recovery' db/identity/` = 0; T19 = 0 dòng | đạt |

## L1 chi tiết

**Bốn lệnh tái hiện của `reports/V0.md`** (trên `sandat` nạp sạch):
```
BEGIN; UPDATE ... SET value='false' WHERE key='anchor_enabled'; ROLLBACK;     -> UPDATE 0 (không áp dụng: khoá không còn)
BEGIN; UPDATE ... SET is_editable=true WHERE key='anchor_enabled'; ROLLBACK;  -> UPDATE 0 (không áp dụng)
BEGIN; DELETE ... WHERE key='anchor_enabled'; ROLLBACK;                        -> DELETE 0 (không áp dụng)
BEGIN; UPDATE ... SET value='[]' WHERE key='anchor_immediate'; ROLLBACK;      -> ERROR:  system_setting anchor_immediate phai chua du case_approval, case_rejection, legal_data_change: chi duoc them loai, khong duoc bot (CLAUDE.md rang buoc 6)
```
Khoá còn lại có tên chứa anchor/ledger: `anchor_batch_interval_seconds` (integer), `anchor_immediate` (array), `ledger_primary_network`, `ledger_secondary_network` (enum).

**Thử thêm (mỗi lệnh trong `BEGIN ... ROLLBACK`):**

| Thử | Kết quả |
|---|---|
| INSERT `anchor_enabled` / `ledger_anchoring_on` / `ANCHOR_ENABLED`, `value_type='boolean'` | bị chặn `chk_setting_no_anchor_switch` (× 3) |
| INSERT `anchor_enabled`, value `'"false"'`, `value_type='string'` | **INSERT 0 1** |
| INSERT `anchor_enabled`, value `0`, `value_type='integer'` | **INSERT 0 1** |
| INSERT `anchor_mode`, value `'"off"'`, `value_type='enum'` | **INSERT 0 1** |
| INSERT `anchor_enabled`, value JSON `false`, `value_type='string'` | **INSERT 0 1** (lỗi L1b) |
| INSERT boolean tên không chứa anchor/ledger: `blockchain_enabled`, `skip_timestamping`, `anch0r_enabled` | INSERT 0 1 × 3 (giới hạn của cách chặn theo tên; ghi nhận) |
| `anchor_immediate`: bỏ `legal_data_change`; đổi sang chuỗi; bọc trong object; mảng lồng | bị chặn (× 4) |
| `anchor_immediate`: đổi `value_type` sang `boolean` | bị chặn `chk_setting_no_anchor_switch` |
| `anchor_immediate`: đổi `key`, đổi `is_editable` | bị chặn (× 2) |
| `anchor_immediate`: thêm loại `"none"` | UPDATE 1 (chỉ thêm, đúng thiết kế) |
| `DELETE` một dòng, `DELETE` cả bảng, `TRUNCATE ... CASCADE`, `TRUNCATE system_setting_history, system_setting` | bị chặn (× 4) |
| `ledger_primary_network = "none"` | bị chặn `chk_setting_ledger_primary` |
| `ledger_secondary_network = "none"` | UPDATE 1 (giá trị hợp lệ: không ghi kép) |
| `anchor_batch_interval_seconds` = 2147483647 hoặc -1 | UPDATE 1 × 2 (ghi nhận, xem dưới) |
| `SET LOCAL session_replication_role = replica; DELETE anchor_immediate` (siêu người dùng) | DELETE 1 (ghi nhận, xem dưới) |

**Tìm cờ khác trong `db/`, `contracts/`, `docs/`:** cột có tên chứa `anchor|ledger|skip|bypass|enabled|disabled|requires|notar|tsa` trên toàn CSDL: không cột nào bật tắt ghi mốc (có `document_type.ocr_enabled`, `officer.mfa_enabled`, `integration_verbose_window.enabled_by_officer_id`... không liên quan). Enum `anchor_status = {pending,submitted,confirmed,failed}`, `anchor_mode = {batch,immediate}`: không có giá trị kiểu `skipped`, `not_required`. Grep `skip|bypass|disable_anchor`, `anchor_(enabled|disabled|skip|optional)`, `requires_anchor`, `ANCHOR_*`/`LEDGER_*` biến môi trường trong `contracts/`, `specs/openapi.yaml`, `db/`, `docs/`: chỉ ra enum proto `ANCHOR_MODE_*`, `ANCHOR_STATUS_*`... và các câu cấm ("Không có cờ cấu hình, biến môi trường..." ở `docs/00:165`, `docs/09:309`, `docs/11:245,659`, `anchor_service.proto:8`). Biến môi trường mẫu ở `docs/02:970` (`GDDD_BESU_RPC_URL`) chỉ là địa chỉ, không phải công tắc.

## L2

```
$ grep -rn 'specs/schema.sql\|specs/openapi.yaml' docs/ README.md CLAUDE.md | grep -iE 'chuẩn|nguồn'
```
Mọi dòng ra đều gọi `db/` hoặc `contracts/openapi/` là nguồn chuẩn và `specs/` là bản gộp (`docs/00:251`, `docs/02:191,211`, `docs/03:5`, `docs/04:5`, `docs/06:170,407`, `docs/07:440,966`, `CLAUDE.md:55,84,85,161`). Tám chỗ L2 lần 1 đều đã sửa (`docs/08:31` nay dẫn `db/common/migrations/V001__init.sql`; `docs/02:951` ghi bản gộp; `README.md` ghi 212 và 27 phép thử).
`grep -rnE '\b219\b' docs/ README.md CLAUDE.md`: chỉ `docs/13:109,262`, đều là ghi chú lịch sử "T0.6 nghiệm thu với 219; nay 212".
Số phép thử: `README.md:38` "27 phép thử"; `docs/13:115` "21 phép thử" là tiêu chí lịch sử của T0.7 (đúng tại thời điểm đó). Không còn "10 phép thử".

## L3

`grep -n -iE 'argon|sàn tự|do sàn lưu|mật khẩu' docs/11-ke-hoach.md`: không còn "Argon", "sàn tự", "do sàn lưu". `docs/11:87,90,93,115,640` nay ghi mật khẩu nằm trong Keycloak, sàn không lưu (D-08).
RabbitMQ: mọi chỗ ở `docs/`, `README.md`, `contracts/events/catalog.yaml` ghi sự kiện nghiệp vụ đi Kafka, RabbitMQ cho tác vụ nền và gửi thông báo. `docs/11:715` nay ghi rõ "sự kiện nghiệp vụ không đi RabbitMQ". Không chỗ nào nói sự kiện nghiệp vụ đi RabbitMQ.

## L4

- Sửa trực tiếp `admin_unit` (đơn vị giả lập `GL-9101` có ranh giới và tâm, cùng đơn vị nạp sẵn `92`), mỗi lệnh trong savepoint: đổi `code` của `92` và của `GL-9101`, đổi `name` của `GL-9101` và của `92`, đổi `level`, `parent_code = NULL`, đổi `boundary`, đặt `boundary = NULL`, đổi `centroid`, đổi `valid_from`: **10/10 bị chặn** (`admin_unit ... co phien ban: khong sua truc tiep ...`). `DELETE` một dòng, `DELETE` cả bảng, `TRUNCATE ... CASCADE`: **3/3 bị chặn**. Đóng hiệu lực hợp lệ (`status='dissolved'`, `valid_to`): UPDATE 1. Đổi `version`: UPDATE 1 (cột kỹ thuật, không phải dữ liệu pháp lý).
- Không phụ thuộc ngày chạy: bảng phân vùng là `blockchain.audit_log`, `land_parcel.integration_call_log`, `notification.notification`, `transaction.listing_view`. Kiểm thử chỉ ghi vào hai bảng đầu và mọi câu đó dùng `'2026-12-10 09:00:00+07'` (`specs/kiem-thu-rang-buoc.sql:37-46,137-146`). Các câu dùng `now()` (`:12,128,131,141`) ghi vào `identity.data_subject_request`, `identity.officer_second_factor`, `land_parcel.integration_outbox_event`, đều không phân vùng. Không hàm trigger nào trong 11 hàm ghi vào bảng phân vùng (truy vấn `prosrc` tìm tên bốn bảng và `insert`: 0 hàm).

## docs/12

```
$ grep -oE '^\| *`?[A-Z0-9]+-[0-9]+' docs/12-viec-can-chot.md | tr -d '|` ' | sort | uniq -d
(trống)
```
106 dòng mã `CC-` trong cột mã, từ `CC-01` đến `CC-107`, không trùng. Thiếu `CC-07` (không có trong lịch sử git của tệp; ghi nhận, không phải trùng).

## Ghi nhận, không chặn

- `anchor_batch_interval_seconds` có `min_value = 60`, `max_value = 3600` nhưng CSDL không kiểm: đặt được `2147483647` hoặc `-1`. Ba quyết định pháp lý nằm trong `anchor_immediate` nên không bị ảnh hưởng; các loại còn lại có thể chờ lô rất lâu. Đề xuất CHECK theo `min_value`/`max_value`.
- Chặn theo tên (`anchor|ledger`) không bắt được khoá boolean tên khác (`blockchain_enabled`, `skip_timestamping`). Tự thân khoá như vậy không làm gì nếu mã không đọc; điều này cần kiểm ở mã nguồn từ Mốc 1 (`docs/11:659` đã yêu cầu chứng minh bằng phép thử).
- Siêu người dùng CSDL vượt được mọi trigger bằng `session_replication_role = replica` (kể cả trigger 72 giờ). Khắc phục bằng tài khoản CSDL riêng cho từng service, không phải siêu người dùng; việc này đã ghi mở ở `docs/13` mục 13.14 và `db/README.md` "Chưa làm trong T0.3".
- `docs/13` mục 13.14: dòng T0.8 ghi "Đã làm, chờ hợp nhất" trong khi đã hợp nhất (`7af76bc`). Hai gạch đầu dòng cuối của 13.14 (`docs/13:271-272`) đã cũ: mục 13.1 không còn câu NestJS (grep chỉ ra dòng 99 và 271), `.claude/agents/*.md` không còn "khi chưa tách". Ngược lại `.claude/agents/*.md:17-23` (7 tệp) vẫn còn "Chương 02 còn ghi NestJS và Java Spring Boot cho tới khi task T0.1 xong"; thư mục này không thuộc hợp đồng.
- `README.md:105-113` mục "Script tự kiểm có sẵn" chỉ nêu hai script, `CLAUDE.md:40-53` nêu sáu lệnh.
- `docs/11:27,36` ghi "bus sự kiện RabbitMQ cùng Apache Kafka": không sai ranh giới nhưng có thể đọc thành RabbitMQ mang sự kiện; nên ghi "Kafka cho sự kiện, RabbitMQ cho tác vụ".

## Cần sửa hợp đồng

1. `db/transaction/migrations/V001__init.sql:844-845` (`chk_setting_no_anchor_switch`) cùng `specs/kiem-thu-rang-buoc.sql` T22, `specs/kiem-thu-rang-buoc.md:140,162`, `docs/03-mo-hinh-du-lieu.md:1932`, `db/README.md:44`: chặn theo kiểu thật của giá trị hoặc theo dạng tên `anchor...enabl...` (L1b). Sinh lại `specs/schema.sql`.
2. Đề xuất: CHECK giá trị số của `system_setting` theo `min_value`/`max_value`.
3. `docs/13` mục 13.14: cập nhật trạng thái T0.8 và hai gạch đầu dòng đã cũ (điều phối viên).

## CẦN CHỐT gặp phải

- `T0.8-ADMIN-UNIT-GEOMETRY` (`db/README.md`): chỉnh ranh giới, tâm, mã viết tắt không kèm thay đổi pháp lý. Hiện CSDL chặn mọi sửa ranh giới, tâm. Không chặn V0.
- `T0.3-INTEGRATION-SCHEMA`: sáu bảng `integration-gateway` ở `land_parcel` hay schema riêng. Không chặn V0.
- 24 đường dẫn định tuyến `[CẦN CHỐT]` theo đề xuất (mục 4). Không chặn V0.

## Phạm vi không áp dụng ở V0

Mốc 0 chưa có service, web, mobile: không có build hay test mã nguồn; `reports/screens/` chưa có; chưa có tiêu chí 11.4/11.6 cho Mốc 0. RLS và `CREATE POLICY` chưa có, đã ghi là việc mở trước V2 ở `docs/13` mục 13.14, không tính là lỗi V0.

# Kiểm thử lược đồ và ràng buộc nghiệp vụ

Từ task T0.3, nguồn chuẩn của lược đồ là các migration trong `db/`, mỗi service một schema
PostgreSQL (`db/README.md`). `specs/schema.sql` là bản gộp sinh từ `db/` bằng `db/gop-schema.sh`.
Từ task T0.7, `db/` cũng là nguồn chuẩn của mọi enum; `specs/schema.sql` không sửa tay.
Tài liệu này ghi cách chạy lại, số đối tượng đo được, và kết quả hai mươi bảy phép thử ràng buộc nghiệp vụ (T22–T27 thêm ở task T0.8).

## Kết quả đã đạt

Nạp `db/nap-thu.sh` vào một cơ sở dữ liệu trống (tạo từ `template0`) trên ảnh
`postgis/postgis:16-3.4`, 0 lỗi. Nạp `specs/schema.sql` vào một cơ sở dữ liệu trống khác cho đúng
cùng định nghĩa (so từng ràng buộc, chỉ mục, trigger, cột, hàm, enum: 0 dòng khác).

Số đối tượng ngoài extension, cộng mọi schema. Cột "Sau T0.3" là mốc trước T0.7 (đo lại trên cơ sở
dữ liệu nạp từ commit hợp nhất T0.6); cột "Sau T0.7" đo trên cơ sở dữ liệu trống nạp bằng
`db/nap-thu.sh`, và cho đúng cùng số khi nạp `specs/schema.sql` (so từng định nghĩa: 2624 dòng, 0 dòng khác).

| Đối tượng | Trước T0.3 | Sau T0.3 | Sau T0.7 | Chênh lệch ở T0.7 | Sau T0.8 | Chênh lệch ở T0.8 |
|---|---|---|---|---|---|---|
| Kiểu enum | 86 | 86 | 85 | −1: bỏ `officer_session_state` (D-08) | 85 | 0 |
| Giá trị enum | 382 | 382 | 379 | −4 giá trị của `officer_session_state`, +1 `keycloak` trong `officer_identity_source` | 379 | 0 |
| Bảng (relkind `r`, `p`, gồm phân vùng) | 94 | 94 | 100 | −2 (`officer_password_history`, `officer_recovery_code`), +8 bảng outbox mới: `outbox_event` ở `identity`, `land_parcel`, `pricing`, `document`, `blockchain`, `notification`, `reporting`, cùng `integration_outbox_event` ở `land_parcel`. `transaction.outbox_event` có từ trước, sửa tại chỗ | 100 | 0 |
| Chỉ mục | 303 | 303 | 326 | +24 (8 bảng outbox mới × 3: khoá chính, chưa phát, theo aggregate), +4 `uq_audit_source_event` (bảng cha `audit_log` và 3 phân vùng), −5 chỉ mục của hai bảng đã bỏ | 326 | 0 |
| Trigger | 89 | 89 | 89 | | 95 | +4 trên `system_setting` (`trg_system_setting_guard_ins`, `_upd`, `_del`, `trg_system_setting_no_truncate`), +2 trên `admin_unit` (`trg_admin_unit_versioned`, `trg_admin_unit_no_truncate`) |
| Hàm | 9 | 9 | 9 | | 11 | +2: `transaction.guard_system_setting`, `land_parcel.guard_admin_unit_version` |
| Ràng buộc CHECK | 208 | 208 | 237 | +36 (9 bảng outbox × 4 ràng buộc vỏ sự kiện; outbox của `transaction` trước không có), −7: hai ràng buộc tham số mật khẩu của `officer`, hai của mỗi bảng đã bỏ, `chk_os_active` của `officer_session` | 240 | +3: `chk_setting_value_matches_type`, `chk_setting_ledger_keys_allowlist`, `chk_setting_anchor_interval` (T0.8b thay `chk_setting_no_anchor_switch` của lần đầu T0.8) |
| Khoá chính và UNIQUE | 131 | 131 | 137 | +8 khoá chính bảng outbox mới, −2 của hai bảng đã bỏ | 137 | 0 |
| Khoá ngoại | 199 | 102 | 98 | −4 khoá ngoại của hai bảng đã bỏ | 98 | 0 |

Cột "Trước T0.3" khoá ngoại là 199 vì 97 khoá ngoại xuyên service đổi thành cột tham chiếu ở T0.3:
89 khai trong lược đồ, 8 là bản sao tự sinh trên phân vùng của `listing_view` và `notification`.

Dữ liệu nạp sẵn giữ nguyên: 90 mã quyền, 190 dòng gán quyền cho 4 vai trò, 25 cặp trong ma trận
tương thích hình thức giao dịch, 12 trường trong danh mục dữ liệu cá nhân, 9 mẫu lý do từ chối,
10 loại giấy tờ, 8 đầu nối, 34 khoá cấu hình hệ thống (35 trước T0.8; bỏ khoá bật tắt ghi mốc theo ràng buộc 6), 7 loại đất, 1 đơn vị hành chính cấp thành
phố, 1 ngưỡng chất lượng dữ liệu.

Phân bổ theo schema sau T0.7:

| Schema | Bảng | Enum | Giá trị enum |
|---|---|---|---|
| `common` | 0 | 10 | 58 |
| `identity` | 21 | 16 | 69 |
| `land_parcel` | 17 | 13 | 54 |
| `pricing` | 4 | 1 | 4 |
| `shared` | 3 | 3 | 14 |
| `transaction` | 28 | 20 | 92 |
| `document` | 7 | 5 | 17 |
| `blockchain` | 8 | 8 | 36 |
| `notification` | 7 | 4 | 15 |
| `reporting` | 5 | 5 | 20 |
| Cộng | 100 | 85 | 379 |

## Hai lỗi đã phát hiện khi chạy thật

**Trigger nhiều sự kiện không có bảng chuyển tiếp.** Trigger `trg_heir_share_total` ban đầu khai
`AFTER INSERT OR UPDATE ... REFERENCING NEW TABLE`. PostgreSQL **không cho khai bảng chuyển tiếp
trên trigger có nhiều hơn một sự kiện**, nên lệnh này bị từ chối. Trình phân tích cú pháp không bắt
được lỗi này vì về mặt ngữ pháp nó hợp lệ. Đã sửa thành ba trigger riêng, và nhân đó bổ sung nhánh
`DELETE` vốn bị thiếu: xoá bớt một người nhận thừa kế cũng làm tổng phần nhận khác 100%.

**Hàm trigger đọc bảng của schema khác (T0.3).** Khi tách schema, hàm PL/pgSQL tìm bảng theo
`search_path` của phiên đang gọi. Phiên của `transaction-service` chỉ có schema `transaction`, nên
`check_heir_share_total` sẽ không thấy `shared.land_parcel`. Năm hàm đọc bảng nay tự đặt
`SET search_path` trong định nghĩa hàm. Đã kiểm bằng phiên chỉ có một schema trong `search_path`:
cả ba trigger nghiệp vụ của nhóm hồ sơ và trigger chuỗi băm vẫn chạy đúng.

**Bài học khi lập trình:** phân tích cú pháp không thay được việc nạp thật. Mọi thay đổi lược đồ
phải nạp lên một cơ sở dữ liệu trống trước khi gộp mã.

## Cách chạy lại

Môi trường có PostgreSQL 16 và PostGIS. Máy không có `psql` thì chạy qua Docker, không mở cổng:

```bash
docker run -d --name t03-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
docker exec t03-pg psql -U postgres -d sandat -c "CREATE DATABASE trong TEMPLATE template0"
PSQL="docker exec -i t03-pg psql -U postgres -d trong" db/nap-thu.sh
docker exec -i t03-pg sh -c 'psql -X -U postgres -d trong 2>&1' < specs/kiem-thu-rang-buoc.sql
```

Có `psql` trên máy thì `createdb sandat && PGDATABASE=sandat db/nap-thu.sh`, rồi
`psql -d sandat -f specs/kiem-thu-rang-buoc.sql`. Nạp `specs/schema.sql` một lần
(`psql -d sandat -v ON_ERROR_STOP=1 -f specs/schema.sql`) cho cùng kết quả.

Môi trường **không có PostGIS** (chỉ kiểm được phần không phải không gian):

```bash
createdb sandat
psql -d sandat -f specs/postgis-shim-kiem-thu.sql
sed -e 's/^CREATE EXTENSION IF NOT EXISTS postgis WITH SCHEMA public;/-- postgis: dung lop gia/' \
    -e 's/geometry(\(Point\|MultiPolygon\|Polygon\|LineString\)[[:space:]]*,[[:space:]]*[0-9]*)/geometry/g' \
    -e 's/USING GIST (/USING btree (/g' \
    specs/schema.sql > /tmp/schema_test.sql
psql -d sandat -v ON_ERROR_STOP=1 -f /tmp/schema_test.sql
psql -d sandat -f specs/kiem-thu-rang-buoc.sql
```

Lưu ý: lớp giả định nghĩa `geometry` là `text`, nên **không kiểm được gì về không gian**.
Phần hình học, diện tích, chồng lấn phải kiểm trên môi trường có PostGIS thật.

## Hai mươi bảy phép thử và kết quả

T1–T8 là bộ phép thử trước T0.3, chỉ đổi tên bảng sang có tiền tố schema. T9–T11 là ba phép thử tài
khoản cán bộ, viết lại ở T0.7 theo D-08 (cán bộ đăng nhập qua Keycloak, sàn không lưu mật khẩu);
bản trước kiểm tài khoản `platform_db` có mật khẩu Argon2id. T19–T21 thêm ở T0.7. T12–T18 là
phép thử ma trận tương thích ở tầng cơ sở dữ liệu theo `ADR-001` hệ quả 2. Dữ liệu dùng trong
T12–T18 là dữ liệu giả lập (thửa `GIA-LAP-01`, `GIA-LAP-02`). T22–T27 thêm ở T0.8 (ràng buộc 6 và 2);
đơn vị `GL-9001` ở T26–T27 là bản ghi giả lập.

Không phụ thuộc ngày chạy (T0.8): mọi câu ghi vào bảng phân vùng dùng thời điểm cố định 10/12/2026
09:00 giờ Việt Nam, nằm trong phân vùng `2026m12` có sẵn trong migration. T6–T8 trước đây để
`occurred_at` mặc định `now()` nên sẽ lỗi vì thiếu phân vùng sau 28/02/2027; nay ghi rõ thời điểm.
T21 đã dùng thời điểm cố định từ T0.7. Các câu còn dùng `now()` chỉ ghi vào bảng không phân vùng
(`data_subject_request`, `officer_second_factor`, `integration_outbox_event`).

| Phép thử | Kỳ vọng | Kết quả |
|---|---|---|
| T1. Nộp yêu cầu xoá dữ liệu, truyền `deadline_hours = 120` và `due_at` xa 500 giờ | Trigger ép về 72 giờ | Đạt: `deadline_hours = 72`, `due_at − received_at = 3 ngày` |
| T2. `UPDATE` nới `due_at` thêm 48 giờ | Bị chặn | Đạt: trigger báo lỗi, dẫn khoản 5 Điều 16 và khoản 6 Điều 9 NĐ 13/2023 |
| T3. `UPDATE deadline_hours = 168` | Bị chặn | Đạt: cùng trigger |
| T4. `UPDATE deadline_counts_calendar_hours = false` | Bị chặn | Đạt: cùng trigger |
| T5. `UPDATE status = 'processing'` | Thành công | Đạt: đổi được trạng thái, thời hạn giữ nguyên 72 giờ |
| T6. Ghi nhật ký gọi kết nối với `masking_applied = false` | Bị chặn | Đạt: `chk_icl_masked` |
| T7. Ghi nhật ký gọi kết nối đã che | Thành công | Đạt |
| T8. Ghi nhật ký có `payload_ref` mà `payload_capture = 'none'` | Bị chặn | Đạt: `chk_icl_payload` |
| T9. Tạo tài khoản cán bộ nguồn `keycloak` không có `external_id` | Bị chặn | Đạt: `chk_officer_credential` |
| T10. Tạo tài khoản cán bộ `identity_source = 'platform_db'` (có `external_id`) | Bị chặn (D-08) | Đạt: `chk_officer_credential` |
| T11. Tạo tài khoản cán bộ nguồn mặc định có `external_id` | Thành công, `identity_source = 'keycloak'`, `mfa_enabled = true` | Đạt |
| T12. Thửa 1: mở hồ sơ chuyển nhượng | Thành công | Đạt |
| T13. Thửa 1: mở thêm hồ sơ thế chấp khi chuyển nhượng đang mở | Bị chặn | Đạt: `check_case_type_compatibility` báo "Phải giải chấp trước khi chuyển nhượng" |
| T14. Thửa 1: hồ sơ tặng cho ở `draft`, rồi chuyển sang `received` | Nháp không chặn thửa; chuyển trạng thái bị chặn | Đạt: chèn nháp thành công, `UPDATE` bị chặn |
| T15. Thửa 2: thế chấp một phần 80 m² và cho thuê một phần 100 m² | Thành công (cặp tương thích, không chồng lấn) | Đạt |
| T16. Thửa 2: thêm cho thuê một phần 50 m², tổng 230 m² vượt 200 m² | Bị chặn (BR-084) | Đạt |
| T17. Thửa 2: cho thuê toàn thửa khi thế chấp một phần đang mở | Bị chặn | Đạt: cặp này buộc cả hai là hồ sơ một phần |
| T18. Trigger và chỉ mục gắn ở đâu | Trên `shared.transaction_case` | Đạt: `trg_case_type_compatibility` và `shared.uq_case_exclusive_open` |
| T19. Tìm cột có tên dạng mật khẩu, bí mật, mã dự phòng, khoá công khai trên các bảng `identity.officer*` | 0 dòng | Đạt: 0 dòng |
| T20. Quản trị vô hiệu yếu tố thứ hai của người khác không có lãnh đạo xác nhận; rồi có xác nhận | Lần đầu bị chặn, lần sau thành công | Đạt: `chk_osf_reset_confirmed` chặn lần đầu; lần sau ghi được, `credential_ref` trỏ credential giả lập trong Keycloak |
| T21. Ghi `transaction.outbox_event` và `land_parcel.integration_outbox_event` (`aggregate_id = 'ilis'`, kiểu text); ghi `blockchain.audit_log` hai lần cùng `source_event_id` | Hai outbox ghi được; lần ghi audit thứ hai bị chặn | Đạt: chỉ mục duy nhất `uq_audit_source_event` (trên phân vùng `audit_log_2026m12`) chặn, còn 1 dòng |
| T22. (a) Tìm khoá tên nhóm sổ cái ngoài bốn khoá cho phép, dòng `value_type` lệch kiểu thật, cột dạng `anchor...enabl...`; (b) chín lệnh dựng lại công tắc hoặc lách kiểu: `anchor_enabled` = `false` khai `string` (L1b nguyên văn), `anchor_enabled` = `0` khai `integer`, `anchor_mode` = `"off"` khai `enum`, `blockchain_enabled` và `ledger_write_on` kiểu `boolean`, khoá thường lệch kiểu, `anchor_batch_interval_seconds` = `0`, đổi khoá đó sang `boolean`, `integer` = `1.5` | (a) 0 dòng, còn đúng bốn khoá `anchor*`/`ledger*`; (b) cả chín bị chặn | Đạt: năm lệnh chèn bị `chk_setting_ledger_keys_allowlist`, hai bị `chk_setting_value_matches_type`, hai bị `chk_setting_anchor_interval`; còn 34 khoá |
| T23. `anchor_immediate`: đặt `[]`; bỏ `legal_data_change`; đặt kiểu đối tượng; thêm `restriction_add` (rollback) | Ba lệnh đầu bị chặn; thêm loại thành công | Đạt: trigger `trg_system_setting_guard_upd` chặn ba lệnh; thêm loại `UPDATE 1` |
| T24. `anchor_immediate`: `DELETE`; đổi `is_editable`; đổi `key`; `TRUNCATE system_setting CASCADE` | Cả bốn bị chặn, dòng còn nguyên | Đạt: bốn lỗi từ `guard_system_setting`; còn 34 khoá |
| T25. `case_code_province_prefix` (`is_editable = false`): chuyển `is_editable` sang `true`, `DELETE`; `DELETE` một khoá thường; sửa giá trị khoá thường (rollback) | Ba lệnh đầu bị chặn; sửa giá trị thành công | Đạt |
| T26. `admin_unit` `GL-9001`: sửa tên, cấp, đơn vị cha, ranh giới; `DELETE`; `TRUNCATE admin_unit CASCADE` | Cả sáu bị chặn | Đạt: trigger `trg_admin_unit_versioned` và `trg_admin_unit_no_truncate` |
| T27. `admin_unit` `GL-9001`: đóng hiệu lực (`status = merged`, `valid_to`); mở lại `valid_to`; dời `valid_to`; quay về `active`; `merged` sang `dissolved` | Lệnh đầu thành công; bốn lệnh sau bị chặn | Đạt: còn `merged`, `valid_to = 2025-07-01` |

Ba điều đáng lưu ý từ kết quả:

- **Thời hạn 72 giờ không nới được bằng bất cứ đường nào qua cơ sở dữ liệu**, kể cả
  `UPDATE` trực tiếp. Đây là thời hạn luật định, không phải tham số nghiệp vụ.
- **Không ghi được một dòng nhật ký gọi kết nối tự nhận là chưa che dữ liệu cá nhân.**
  Việc che phải làm trước khi ghi, không phải khi hiển thị.
- **Ma trận tương thích chặn ở cơ sở dữ liệu, không ở mã nguồn.** T12–T17 là câu SQL thuần ghi
  thẳng vào `shared.transaction_case`, không qua tầng ứng dụng nào, vẫn bị chặn. Đây là phép thử mà
  `ADR-001` hệ quả 2 đòi để đổi lấy việc `transaction-service` và `land-parcel-service` dùng chung
  vùng `shared`.
- **Cơ sở dữ liệu của sàn không còn chỗ chứa mật khẩu cán bộ** (T19), và đặt lại yếu tố thứ hai
  của người khác không qua được nếu thiếu xác nhận của lãnh đạo khác người thực hiện (T20).
- **Sự kiện kiểm toán đến lại không sinh hai dòng nhật ký** (T21): bên tiêu thụ ở
  `blockchain-service` dựa vào chỉ mục duy nhất, không chỉ dựa vào mã nguồn.
- **Không có công tắc ghi mốc ở tầng cơ sở dữ liệu với câu lệnh ghi thông thường** (T22–T24): không
  còn khoá bật tắt; khoá tên thuộc nhóm sổ cái chỉ được là bốn khoá cho phép, bất kể khai kiểu gì;
  `value_type` phải khớp kiểu thật; `anchor_immediate` không bớt được ba quyết định pháp lý và không
  xoá được. Câu SQL thuần, không qua API. Giới hạn: siêu người dùng hoặc chủ bảng bỏ qua được trigger
  (`session_replication_role = replica`) hoặc gỡ ràng buộc bằng `ALTER TABLE`; giải bằng tài khoản
  CSDL riêng từng service, không phải chủ bảng — việc còn mở trước V2 (`docs/13` mục 13.14). Danh
  sách cho phép theo tên không bắt được công tắc đặt tên ngoài nhóm; bảo đảm chính vẫn là mã ghi mốc
  không đọc khoá cấu hình nào.
- **Danh mục hành chính không sửa thẳng được** (T26–T27): chỉ đóng hiệu lực được, mọi thay đổi khác
  phải là bản ghi mới.

## Còn phải kiểm trên môi trường có PostGIS

Lược đồ đã nạp trên PostGIS thật (ràng buộc `chk_parcel_geom_valid` và chỉ mục GIST tạo được), nhưng
chưa có phép thử nào ghi hình học:

- Ràng buộc `chk_parcel_geom_valid` dùng `ST_IsValid` với hình học không hợp lệ
- Quy tắc chồng lấn diện tích giữa hai hồ sơ mở trên cùng thửa theo hình học (BR-084); T16 chỉ kiểm
  tổng diện tích khai báo
- Phép tính diện tích theo hệ quy chiếu `[CẦN CHỐT]` ở chương 02

## Còn phải kiểm bằng kịch bản đồng thời

Trigger `trg_case_type_compatibility` khoá `shared.land_parcel` bằng `FOR UPDATE` để tuần tự hoá.
Cần một kịch bản hai phiên nộp hồ sơ cùng lúc trên một thửa để xác nhận không lọt cặp
hình thức không tương thích. Chưa kiểm.

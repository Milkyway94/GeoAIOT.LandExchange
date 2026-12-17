# db/ — lược đồ PostgreSQL theo service

Nguồn chuẩn của lược đồ cơ sở dữ liệu. Tách từ `specs/schema.sql` ở task T0.3 (Mốc 0, đợt 0a).
Căn cứ: `docs/13-ke-hoach-thuc-thi.md` mục 13.2 kết quả D-02, D-03 và bảng 13.3; `docs/02-kien-truc.md`
`ADR-001` hệ quả 1 và 2, mục 3.2 cột "Bảng sở hữu".

`specs/schema.sql` nay là **bản gộp sinh tự động** từ các tệp ở đây (`db/gop-schema.sh`), giữ lại để
đọc một chỗ và để `kiem-tra-ten.py`, `kiem-tra-doi-chieu.py` đối chiếu. Không sửa tay tệp đó.
**Enum và lược đồ chuẩn là `db/`**; `docs/03-mo-hinh-du-lieu.md` mô tả và phải khớp `db/`.

## Sửa `V001` trước khi phát hành (task T0.7)

Chưa có bản phát hành nào chạy các migration này, nên T0.7 **sửa thẳng `V001`** thay vì thêm `V002`.
Từ lần phát hành đầu tiên trở đi, mọi thay đổi phải là tệp `V<n>` mới; không sửa tệp đã phát hành.
Những gì T0.7 sửa:

- `identity` theo D-08 (cán bộ đăng nhập Keycloak, `docs/13` mục 13.2): enum
  `officer_identity_source` thêm `keycloak` ở đầu và làm mặc định; `chk_officer_credential` buộc
  `external_id` (claim `sub`) và cấm `platform_db`; bỏ chín cột mật khẩu, khoá TOTP và đếm đăng nhập
  sai của `officer` cùng `chk_officer_password_algo`, `chk_officer_password_params`; bỏ hai bảng lịch
  sử mật khẩu và mã dự phòng; `officer_second_factor` bỏ hai cột chứa khoá, `chk_osf_material` đổi sang
  buộc `credential_ref` (mã credential trong Keycloak), `chk_osf_reset_confirmed` giữ và buộc người xác
  nhận khác người đặt lại; bỏ enum trạng thái phiên chưa hoàn tất và cột `officer_session.session_state`
  (các bước đó diễn ra trong Keycloak trước khi có token), `second_factor_at` thành `NOT NULL`.
- Mọi schema có service phát sự kiện: thêm `outbox_event` (vỏ sự kiện đủ `event_version`,
  `occurred_at`, `actor_kind`, `actor_id`, `actor_label`, `request_id`; `aggregate_id` kiểu `text`
  theo EV-06). `integration-gateway` dùng `land_parcel.integration_outbox_event`. Sự kiện phát lên
  Kafka, không phải RabbitMQ.
- `blockchain.audit_log` thêm `source_service`, `source_event_id` và `uq_audit_source_event`: các
  service khác ghi bản ghi kiểm toán qua outbox (sự kiện `audit.entry_recorded`),
  `blockchain-service` tiêu thụ và ghi, khử trùng theo `event_id`.

Số đối tượng trước và sau: `specs/kiem-thu-rang-buoc.md`.

## Sửa `V001` lần hai (task T0.8, sau nghiệm thu V0 lần 1)

Vẫn chưa phát hành, nên T0.8 cũng sửa thẳng `V001`:

- `transaction`: bỏ khoá `system_setting` bật tắt việc ghi mốc (CLAUDE.md ràng buộc 6: ghi mốc là
  hành vi cố định của mã, không phải cấu hình). Thêm hàm `guard_system_setting` và trigger
  `trg_system_setting_guard_ins`, `_upd`, `_del`, `trg_system_setting_no_truncate`: không xoá dòng,
  không đổi `key`, dòng `is_editable = false` không chuyển lại `true`, `anchor_immediate` luôn chứa đủ
  `case_approval`, `case_rejection`, `legal_data_change` và không đổi được `is_editable`.
  Làm lại ở T0.8b (V0 lần 2, lỗi L1b: ràng buộc cũ `chk_setting_no_anchor_switch` chỉ xét nhãn
  `value_type`, nên `anchor_enabled` khai `string` với giá trị `false` vẫn chèn được). Bỏ ràng buộc đó,
  thay bằng ba `CHECK`: `chk_setting_value_matches_type` (`value_type` khớp `jsonb_typeof(value)`,
  `integer` phải nguyên, mọi dòng); `chk_setting_ledger_keys_allowlist` (khoá có tên khớp
  `anchor|ledger|blockchain|chain|besu|ndachain|merkle|notar` chỉ được là bốn khoá nạp sẵn, đúng
  `value_type`; khoá mới thuộc nhóm này phải sửa migration); `chk_setting_anchor_interval`
  (`anchor_batch_interval_seconds` > 0; `CẦN CHỐT: T0.8-ANCHOR-INTERVAL-MAX` cho cận trên).
  Giới hạn: siêu người dùng hoặc chủ bảng bỏ qua được trigger (`session_replication_role = replica`)
  hoặc gỡ ràng buộc; đã giải ở T1.C1 bằng tài khoản CSDL riêng từng service, không phải chủ bảng
  (mục "Tài khoản cơ sở dữ liệu", phép thử T32).
- `land_parcel`: hàm `guard_admin_unit_version` và trigger `trg_admin_unit_versioned`,
  `trg_admin_unit_no_truncate` (ràng buộc 2): `admin_unit` không xoá, không sửa trực tiếp; chỉ đóng
  hiệu lực được (`valid_to` một lần, `status` từ `active` sang `merged` hoặc `dissolved`).
  `CẦN CHỐT: T0.8-ADMIN-UNIT-GEOMETRY` (chỉnh ranh giới, tâm, mã viết tắt không kèm thay đổi pháp lý).

Phép thử: `specs/kiem-thu-rang-buoc.sql` T22–T27.

## Cách tách

Một cụm PostgreSQL, mỗi service một schema (`ADR-001` hệ quả 1). Tám schema theo bản Technical Design
mục 3.1, cộng hai schema kỹ thuật:

| Schema | Service sở hữu | Tệp |
|---|---|---|
| `common` | không service nào; nền dùng chung, không có bảng | `common/migrations/V001__init.sql`, `V002__roles.sql`, `V003__cdc.sql` |
| `identity` | `identity-service` | `identity/migrations/V001__init.sql`, `V002__access.sql` |
| `land_parcel` | `land-parcel-service` (và bảy bảng của `integration-gateway`, xem dưới) | `land_parcel/migrations/V001__init.sql`, `V002__parcel.sql`, `V003__access.sql`, `V004__public_geo.sql`, `V005__integration_sync.sql` |
| `pricing` | `pricing-service` | `pricing/migrations/V001__init.sql`, `V002__access.sql` |
| `shared` | vùng dùng chung `transaction-service` + `land-parcel-service` | `shared/migrations/V001__init.sql`, `V002__access.sql` |
| `transaction` | `transaction-service` | `transaction/migrations/V001__init.sql`, `V002__access.sql` |
| `document` | `document-service` | `document/migrations/V001__init.sql`, `V002__access.sql` |
| `blockchain` | `blockchain-service` | `blockchain/migrations/V001__init.sql`, `V002__access.sql` |
| `notification` | `notification-service` | `notification/migrations/V001__init.sql`, `V002__access.sql` |
| `reporting` | `reporting-service` | `reporting/migrations/V001__init.sql`, `V002__access.sql` |

Bảng nào thuộc schema nào: đúng cột "Bảng sở hữu (ghi)" ở `docs/02` mục 3.2 (đề xuất của tài liệu,
đã áp). Những bảng cột đó chưa nêu được xếp theo bảng cha hoặc theo nghiệp vụ: bảng của phiên, yếu tố
thứ hai, dải IP, hình thức được giao, địa bàn chi nhánh vào `identity`;
`case_code_sequence` và ba bảng chi tiết hồ sơ vào `transaction`; `document_template_version`,
`retention_due_item` vào `document`; `integration_verbose_window` cùng chỗ với các bảng tích hợp.

### `common`: nền nạp trước

- Extension `postgis`, `pgcrypto`, `pg_trgm`, `btree_gin`, cài vào schema `public`.
- **Enum dùng chung**: enum mà bảng hoặc hàm của từ hai schema trở lên dùng (10 enum: `case_type`,
  `case_state`, `case_party_role`, `land_use_term_type`, `party_kind`, `verification_condition_code`,
  `document_signature_status`, `sync_error_code`, `notification_channel`, `publishable_content_status`).
  Enum chỉ một schema dùng nằm ở schema đó. Sau T0.3 tổng là 86 enum, 382 giá trị (sau T0.7: 85 enum, 379 giá trị), tên và thứ tự giá trị
  giữ nguyên (D-02).
- Hai hàm trigger không đọc bảng: `set_updated_at`, `forbid_update_delete`.

Mọi tài khoản service cần `USAGE` trên `common` và `public`.

### `shared`: vùng dùng chung theo `ADR-001` hệ quả 2

Ngoại lệ duy nhất của nguyên tắc "mỗi service chỉ chạm schema của mình", khai báo tường minh ở đây như
`docs/02` mục 7 yêu cầu (`docs/02` gọi thư mục này là `migrations/shared/`; theo bảng 13.3 nay là
`db/shared/migrations/`). Chứa đúng những gì ma trận tương thích 25 cặp cần để chặn ở tầng cơ sở dữ
liệu:

- `land_parcel` (chủ: `land-parcel-service`), `transaction_case` và `transaction_type_compatibility`
  (chủ: `transaction-service`), 25 cặp dữ liệu của ma trận;
- khoá ngoại `transaction_case.parcel_id → land_parcel(id)`;
- chỉ mục `uq_case_exclusive_open`, hàm và trigger `check_case_type_compatibility`;
- hàm và trigger `check_case_submit_requirements`: trigger nằm trên `transaction_case` nên khai ở đây,
  hàm đọc `transaction.case_party` và ba bảng chi tiết lúc chạy.

Phép thử chứng minh ràng buộc nằm ở cơ sở dữ liệu: `specs/kiem-thu-rang-buoc.sql` T12–T18.

Mọi thay đổi chạm `shared` phải phát hành đồng thời hai service. Khi cấp quyền: chỉ tài khoản của
`transaction-service` và `land-parcel-service` được quyền trên `shared`.

### Bảng của `integration-gateway`

Bản Technical Design không cho `integration-gateway` schema riêng trong tám schema. Bảy bảng của nó
(`integration_endpoint`, `sync_job`, `sync_error_queue`, `integration_verbose_window`,
`integration_call_log` kèm phân vùng, `integration_webhook_receipt` thêm ở T1.C5; đếm cả phân vùng cha
là sáu bảng ở T0.3) đặt ở schema `land_parcel`, vì phần lớn lỗi đồng bộ là lỗi iLIS
trên thửa đất và màn hình chất lượng dữ liệu của `land-parcel-service` đọc hàng đợi lỗi. Tài khoản của
`integration-gateway` chỉ được quyền trên sáu bảng đó, hộp thư ra riêng `integration_outbox_event`
(thêm ở T0.7) và `tax_declaration_tracking` (thêm ở T3.C1, `land_parcel` V013), cấp theo bảng. Khoá ngoại giữa sáu bảng này với
bảng của `land-parcel-service` vẫn coi là xuyên service và đã đổi thành cột tham chiếu.

`CẦN CHỐT: T0.3-INTEGRATION-SCHEMA` — giữ sáu bảng ở `land_parcel`, hay thêm schema `integration` thứ
chín. Người trả lời: chủ đầu tư.

## Khoá ngoại xuyên service

Khoá ngoại được giữ khi hai bảng cùng service sở hữu, hoặc khi ràng buộc tương thích cần
(`transaction_case.parcel_id`). Khoá ngoại sang bảng của service khác đổi thành **cột tham chiếu**:
giữ nguyên kiểu, `NOT NULL`, chỉ mục; bỏ `REFERENCES`; ghi chú ngay trên dòng:

```sql
  created_by_citizen_id         uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
```

Tính toàn vẹn của cột tham chiếu do service ghi bảo đảm khi ghi (dữ liệu lấy từ sự kiện hoặc lời gọi
gRPC của service sở hữu), không do cơ sở dữ liệu.

Khoá ngoại tới bảng cùng service nhưng khác schema vật lý ghi tiền tố tường minh, ví dụ
`REFERENCES shared.transaction_case(id)` trong `transaction`, `REFERENCES shared.land_parcel(id)` và
`REFERENCES land_parcel.admin_unit(code)` giữa `land_parcel` và `shared`.

## Quy ước viết migration

- Đặt tên `V<số ba chữ số>__<mô tả>.sql`, mỗi schema đánh số riêng.
- Đầu tệp: `CREATE SCHEMA IF NOT EXISTS <schema>;` rồi `SET search_path TO <schema>, common, public;`.
  Câu lệnh tạo đối tượng **không** ghi tiền tố schema; schema đích do `search_path` quyết định. Nhờ vậy
  bản gộp `specs/schema.sql` vẫn khớp được biểu thức chính quy của hai script kiểm tra.
- Tham chiếu sang schema khác ghi tiền tố tường minh. `transaction` là từ khoá SQL (không dành
  riêng); trong `SET search_path` ghi trong nháy kép: `"transaction"`.
- Hàm PL/pgSQL đọc bảng phải tự đặt `SET search_path = ...` trong định nghĩa hàm, vì phiên của mỗi
  service chỉ có schema của nó trong `search_path`. Năm hàm đã làm vậy:
  `check_case_type_compatibility`, `check_case_submit_requirements`, `check_lease_within_parcel_term`,
  `check_heir_share_total`, `enforce_hash_chain_link`. `guard_admin_unit_version` cũng đặt
  `search_path` vì gọi hàm PostGIS ở `public`.
- PostgreSQL không cho `REFERENCING` (bảng chuyển tiếp) trên trigger có nhiều sự kiện: tách trigger
  theo `INSERT`, `UPDATE`, `DELETE` như `trg_heir_share_total_ins/_upd/_del`.
- Mỗi thay đổi lược đồ: nạp thử trên PostgreSQL 16 + PostGIS thật vào cơ sở dữ liệu trống, chạy lại
  `specs/kiem-thu-rang-buoc.sql`, chạy `db/gop-schema.sh`, rồi `python3 -I kiem-tra-doi-chieu.py` và
  `python3 -I kiem-tra-ten.py`.

## Thứ tự nạp

Thứ tự đặt ở `db/thu-tu-nap.txt`, hai script đều đọc tệp này:

```
common V001 → common V002 (vai trò) → identity V001 → land_parcel V001 → pricing V001 → shared V001
            → land_parcel V002 → transaction V001 → document V001 → blockchain V001
            → notification V001 → reporting V001
            → identity V002 → land_parcel V003 → pricing V002 → shared V002 → transaction V002
            → document V002 → blockchain V002 → notification V002 → reporting V002   (quyền, T1.C1)
            → land_parcel V004 (view công khai hình học) → land_parcel V005 (bảng tích hợp)
            → common V003 (Debezium)                                                  (T1.C5)
            → shared V003 → land_parcel V006 (view công khai dùng được chỉ mục)        (T1.C8)
            → shared V004 (source_updated_at, cột view công khai)                     (T2.C1)
            → common V003 (Debezium) → common V004 (thu TEMP của PUBLIC)               (T2.C1)
```

Từ T1.C8, `common V003` nạp sau `land_parcel V006` (xem `db/thu-tu-nap.txt`, tệp đó thắng sơ đồ này).

Chín tệp `V<n>__access.sql` nạp sau khi mọi bảng đã có, vì chính sách hàng của schema này đọc bảng
của schema kia (`transaction` ↔ `shared`, `land_parcel` ↔ `shared`).

`land_parcel` có hai tệp vì phụ thuộc vòng với `shared`: `shared.land_parcel` trỏ tới
`land_parcel.admin_unit` và `land_parcel.land_type` (V001), còn bốn bảng bản sao iLIS trỏ tới
`shared.land_parcel` (V002). Công cụ di trú chạy theo từng schema phải tôn trọng thứ tự liên schema
này.

## Nạp thử

Cơ sở dữ liệu phải trống (tạo từ `template0`). Máy không có `psql` thì chạy qua Docker, không mở cổng:

```bash
docker run -d --name t03-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
docker exec t03-pg psql -U postgres -d sandat -c "CREATE DATABASE trong TEMPLATE template0"
PSQL="docker exec -i t03-pg psql -U postgres -d trong" db/nap-thu.sh
docker exec -i t03-pg psql -U postgres -d trong < specs/kiem-thu-rang-buoc.sql
db/gop-schema.sh
```

Kết quả đã đạt: `specs/kiem-thu-rang-buoc.md`.

## Dữ liệu không nằm trong migration

Nạp bằng tệp dữ liệu riêng, không viết tay trong migration (chuyển nguyên từ cuối lược đồ gốc):

- 103 đơn vị hành chính cấp xã (31 phường, 72 xã) và bản ghi lịch sử trước 01/7/2025, kèm
  `admin_unit_mapping`.
- 28 chi nhánh Văn phòng Đăng ký đất đai và địa bàn phụ trách.
- 486 vùng giá trị, bảng giá đất kỳ áp dụng từ 01/01/2026, hệ số K (đất ở tại đô thị 1,15; đất nông
  nghiệp 1,00).
- Phân vùng `audit_log`, `integration_call_log`, `listing_view`, `notification` cho các tháng tiếp
  theo, do job `partition_maintenance` tạo trước 3 tháng.
- `retention_policy` và `periodic_report_schedule`: còn `[CẦN CHỐT]`, không đặt số thay.
- Dải IP mạng cơ quan nạp vào `admin_ip_allowlist` khi dựng bản triển khai (mọi dòng cần hai người
  xác nhận).
- Ngưỡng còn lại của `data_quality_threshold`; thành phần hồ sơ của tặng cho, thừa kế, thế chấp, cho
  thuê nạp vào `document_type` theo danh mục thủ tục hành chính của tỉnh.

Dữ liệu theo tỉnh phải nạp lại khi nhân bản sang địa phương khác (QĐ-1): `admin_unit`,
`admin_unit_mapping`, `registry_branch`, `registry_branch_coverage`, `land_price_zone`,
`land_price_table`, `k_coefficient`, `document_type`, `transaction_type_compatibility`, ba khoá
`system_setting` nhóm `admin_catalog` (`province_code`, `province_name`, `case_code_province_prefix`)
cùng `officer_ip_allowlist`, và `admin_ip_allowlist`, `retention_policy`, `periodic_report_schedule`.

## Tài khoản cơ sở dữ liệu (task T1.C1)

Căn cứ: `ADR-001` hệ quả 1 và 2 (theo bản chốt: mỗi service một tài khoản, chỉ quyền trên schema
của mình, ngoại lệ vùng `shared`); `docs/06` mục 3.2 lớp 2, mục 3.3, mục 4; CLAUDE.md ràng buộc 6,
9, 10. Tên vai trò, biến phiên, danh sách bảng có chính sách hàng là đề xuất của tài liệu. Nguồn:
`common/migrations/V002__roles.sql` và chín tệp `V<n>__access.sql`.

### Vai trò

| Vai trò | Đăng nhập | Thuộc tính | Dùng cho |
|---|---|---|---|
| `gddd_owner` | không | không SUPERUSER, không BYPASSRLS | Chủ mọi schema, bảng, view, hàm (trừ dòng dưới). Có `CREATE` trên cơ sở dữ liệu |
| `gddd_integrity` | không | **BYPASSRLS**, không SUPERUSER | Chủ năm hàm `SECURITY DEFINER`: `check_case_type_compatibility`, `check_case_submit_requirements`, `check_lease_within_parcel_term`, `check_heir_share_total`, `is_case_party`. Chỉ `SELECT` đúng bảng hàm đọc, `UPDATE (version)` trên `shared.land_parcel` để khoá dòng `FOR UPDATE` |
| `gddd_public_read` | không | không SUPERUSER, không BYPASSRLS | Chỉ `SELECT` trên `shared.public_land_parcel`, `transaction.public_listing`, `land_parcel.public_parcel_geometry`, `land_parcel.public_admin_unit` (hai view sau thêm ở T1.C5); `EXECUTE` hàm `land_parcel.public_parcel_geometry_in_bbox` (T1.C8) |
| `gddd_cdc` | không khi nạp; hạ tầng mở `LOGIN` lúc triển khai | **REPLICATION**, **BYPASSRLS**, không SUPERUSER, `NOINHERIT`, không là thành viên vai trò nào | Debezium (T1.C5). Chỉ `SELECT` trên 16 bảng của publication `gddd_cdc_publication` (`common/migrations/V003__cdc.sql`), không quyền ghi |
| `svc_identity`, `svc_land_parcel`, `svc_transaction`, `svc_pricing`, `svc_blockchain`, `svc_notification`, `svc_reporting`, `svc_document`, `svc_integration_gateway` | có, `PASSWORD NULL` | NOSUPERUSER, NOBYPASSRLS, NOCREATEDB, NOCREATEROLE, NOREPLICATION | Một tài khoản cho mỗi service. Không là chủ đối tượng nào, không là thành viên của `gddd_owner` hay `gddd_integrity` |

`svc_transaction`, `svc_land_parcel` là thành viên của `gddd_public_read` với `INHERIT FALSE, SET TRUE`:
không thừa hưởng quyền, chỉ `SET LOCAL ROLE gddd_public_read` được cho câu truy vấn công khai.

Hệ quả kiểm bằng phép thử T32: tài khoản ứng dụng không đặt được `session_replication_role`, không
`ALTER TABLE` (không tắt chính sách hàng, không tắt trigger, không gỡ ràng buộc), không `SET row_security
= off` để đọc vượt chính sách, không `TRUNCATE`, không `SET ROLE gddd_owner`.

### Ma trận quyền

S = `SELECT`, I = `INSERT`, U = `UPDATE`, D = `DELETE`. Không ai được `TRUNCATE`, `REFERENCES`,
`TRIGGER`, `CREATE` trên schema. Mọi vai trò có `USAGE` trên `common`; `public` giữ mặc định.

| Tài khoản | Schema được `USAGE` | Quyền trên bảng |
|---|---|---|
| `svc_identity` | `identity` | S I U mọi bảng; S I trên `admin_ip_allowlist_history`, `data_subject_request_action` (bất biến); D trên `role_permission`, `officer_data_scope`, `officer_assigned_case_type`, `registry_branch_coverage` |
| `svc_land_parcel` | `land_parcel`, `shared` | S I U trên `admin_unit`, `admin_unit_mapping`, `land_type`, `parcel_geometry`, `certificate`, `parcel_owner`, `parcel_restriction`, `outbox_event`, `shared.land_parcel`; S trên `sync_error_queue` (màn hình chất lượng dữ liệu); S I D trên `parcel_open_case` (V014, T4.C0) |
| `svc_integration_gateway` | `land_parcel` | S I U trên `integration_endpoint`, `sync_job`, `sync_error_queue`, `integration_verbose_window`, `integration_outbox_event`, `integration_webhook_receipt`; S I trên `integration_call_log` |
| `svc_transaction` | `transaction`, `shared` | S I U mọi bảng của `transaction` trừ dưới; S I trên `case_state_history`, `escrow_movement`, `system_setting_history` (bất biến), `listing_view`; D chỉ trên `case_party`; S I U trên `shared.transaction_case`, `shared.transaction_type_compatibility`; S trên `shared.land_parcel` |
| `svc_pricing` | `pricing` | S I U mọi bảng |
| `svc_document` | `document` | S I U mọi bảng |
| `svc_blockchain` | `blockchain` | S I U trên `blockchain_anchor`, `outbox_event`; S I trên `audit_log`, `transaction_hash_chain`, `anchor_record_link` (bất biến) |
| `svc_notification` | `notification` | S I U trên `notification`, `news_article`, `news_article_version`, `outbox_event`; S I trên `content_publication_log` |
| `svc_reporting` | `reporting` | S I U mọi bảng |

Không có quyền đọc chéo schema ngoài vùng `shared`: dữ liệu của service khác đi qua gRPC hoặc sự
kiện (`ADR-001` hệ quả 1, phép thử T31). Quyền cấp trên bảng cha phân vùng, không cấp trên từng phân
vùng: truy cập qua bảng cha, phân vùng mới do job của chủ bảng tạo không cần cấp thêm.

Không dùng `ALTER DEFAULT PRIVILEGES`: bảng mới trong migration sau phải tự `GRANT` và tự quyết có
chính sách hàng hay không, trong tệp của chính nó.

### Mật khẩu và cách chạy migration khi triển khai

- Không có mật khẩu trong migration. Sau khi nạp, người quản trị cụm đặt mật khẩu cho từng tài
  khoản từ kho bí mật, sao cho mật khẩu rõ không đi qua câu lệnh SQL (nhật ký máy chủ có thể ghi câu
  lệnh): dùng `\password svc_transaction` của `psql` (băm SCRAM phía máy khách), hoặc sinh sẵn chuỗi
  `SCRAM-SHA-256$...` từ kho bí mật rồi `ALTER ROLE svc_transaction PASSWORD '<chuỗi SCRAM>'`. Quay
  vòng mật khẩu bằng cùng cách. Chuỗi kết nối của service lấy mật khẩu từ Secret của Kubernetes,
  không từ tệp cấu hình trong kho.
- `common/migrations/V002__roles.sql` phải chạy bằng siêu người dùng (tạo vai trò `BYPASSRLS` và
  chuyển chủ hàm sang `gddd_integrity`), một lần cho mỗi cụm; chạy lại không lỗi. Tệp `V<n>__access.sql`
  của mỗi schema cũng chạy bằng siêu người dùng ở lần nạp đầu vì đổi chủ sở hữu.
- Migration sau đó chạy bằng một tài khoản đăng nhập riêng của công cụ di trú, là thành viên của
  `gddd_owner`, đầu mỗi tệp `SET ROLE gddd_owner;` để đối tượng mới thuộc `gddd_owner`. Tài khoản ứng
  dụng không bao giờ chạy migration.
- Debezium (CDC sang ClickHouse): vai trò `gddd_cdc` (T1.C5, mục "Thay đổi ở T1.C5" dưới). Thuộc tính
  `REPLICATION`, `BYPASSRLS` **không thừa hưởng qua thành viên**, nên Debezium phải đăng nhập bằng chính
  `gddd_cdc`: lúc triển khai, hạ tầng chạy `ALTER ROLE gddd_cdc LOGIN PASSWORD '<chuỗi SCRAM>'` như với
  `svc_*`. `V002__roles.sql` chạy lại không tắt `LOGIN` đã mở.
- Vai trò là đối tượng của cả cụm: mọi cơ sở dữ liệu trên cùng cụm dùng chung chín tên `svc_*`.

### Chính sách hàng

`ENABLE` và `FORCE ROW LEVEL SECURITY` trên 34 bảng (`docs/03` mục 2.7, `docs/06` mục 3.3; đếm lại trên cơ sở
dữ liệu nạp thật ở T4.C1, bản trước ghi 28): `shared`:
`land_parcel`, `transaction_case`; `land_parcel`: `certificate`, `parcel_owner`, `parcel_restriction`,
`sync_error_queue` (T2.C2, hai chính sách), `parcel_open_case` (T4.C0, hai chính sách);
`document`: `case_document`, `officer_signature_verification` (T2.C8), `signer_certificate_binding`,
`signing_request` (T2.C11), `retention_due_item`, `retention_legal_hold` (T4.C1, hai chính sách mỗi bảng); `transaction`: `case_party`, `case_mortgage_detail`, `case_lease_detail`,
`case_inheritance_detail`, `supplement_request`, `case_state_history`, `case_assignment`,
`verification_check`, `case_risk_flag`, `listing`, `listing_media`, `saved_listing`, `payment_order`,
`fee_item`, `payment_transaction`, `escrow_deposit`, `escrow_movement`, `treasury_reconciliation`,
`complaint`, `complaint_response`, `supplementary_check` (T2.C3). 52 chính sách trên cơ sở dữ liệu nạp thật sau T4.C1
(48 trước T4.C1; bản trước ghi 38 là số sau T2.C3).

Chưa bật ở: `identity` (công dân, cán bộ, uỷ quyền — đọc qua `identity-service`), `listing_view`,
`notification`, `outbox_event`, `parcel_geometry`, bảng cấu hình và nhật ký. `FORCE` làm chủ bảng
(`gddd_owner`) cũng chịu chính sách; siêu người dùng và `gddd_integrity` thì không.

Chính sách đọc sáu biến phiên `app.actor_kind`, `app.actor_id`, `app.roles`, `app.admin_unit_codes`,
`app.city_wide`, `app.can_view_case_content` qua các hàm `common.app_*` (`V002__roles.sql` mục 2).
Biến thiếu hoặc rỗng: không thấy dòng nào.

### Gddd.DataScope phải đặt biến phiên thế nào

Hiện trạng `libs/dotnet/Gddd.DataScope` (từ task T1.2b; mô tả ở đây là hợp đồng lớp 2 mà thư viện
phải giữ, phần hiện thực là đề xuất của thư viện):

- **Interceptor đặt biến phiên mỗi giao dịch.** `ScopedDbContext` khoá `OnConfiguring` và luôn gắn
  hai interceptor: một interceptor giao dịch chạy `set_config` ngay khi EF Core mở hoặc nhận giao dịch
  (`BeginTransaction`, `UseTransaction`, giao dịch tự mở của `SaveChanges` nhiều câu lệnh), một
  interceptor câu lệnh **tự bọc giao dịch** quanh câu lệnh chạy ngoài giao dịch tường minh (truy vấn,
  `SaveChanges` một câu lệnh, `ExecuteUpdate`, SQL thô), vì `set_config(..., true)` chỉ sống trong
  giao dịch hiện hành. Nhờ vậy `IgnoreQueryFilters()` hay SQL thô vẫn chịu chính sách hàng.
- Câu lệnh đặt biến, trước câu truy vấn đầu tiên và trong cùng giao dịch:

```sql
SELECT set_config('app.actor_kind',            @kind,   true),   -- officer | system | citizen | public
       set_config('app.actor_id',              @id,     true),   -- '' nếu không có
       set_config('app.roles',                 @roles,  true),   -- '{receiving_officer,unit_leader}'
       set_config('app.admin_unit_codes',      @codes,  true),   -- '{31117,31120}'; '{}' nếu toàn thành phố
       set_config('app.city_wide',             @city,   true),   -- 'on' | 'off'
       set_config('app.can_view_case_content', @content,true);   -- 'on' | 'off'
```

- Ánh xạ từ `DataScopeContext`: `Kind` `Officer` → `officer`, `ServiceAccount` → `system`, `Citizen`
  → `citizen`, `Public` → `public`, `None` → không đặt gì, không bọc giao dịch (chính sách hàng trả 0
  dòng, đóng mặc định); `ActorId` → `app.actor_id`; `RoleCodes` → `app.roles`; `AdminUnitCodes` →
  `app.admin_unit_codes` (`'{}'` khi toàn thành phố); `IsCityWide` → `app.city_wide`;
  `CanViewCaseContent` → `app.can_view_case_content`.
- **Đường công khai** (`Public`): cùng câu lệnh trên, đứng sau `SET LOCAL ROLE gddd_public_read;`
  trong cùng giao dịch, chỉ đọc được hai view công khai (RLS-05). Chỉ `svc_transaction` và
  `svc_land_parcel` là thành viên được `SET ROLE` này; service khác nhận `42501`.
- **Lỗi `42501`** (insufficient_privilege) khi ghi được ánh xạ ở `Gddd.Errors` (`DatabaseErrors`),
  không lộ 500: thông điệp chứa "row-level security" (chính sách hàng chặn) → `DATA_SCOPE_DENIED`;
  `42501` khác (thiếu `GRANT`, không được `SET ROLE`) → `PERMISSION_DENIED`. `42501` không có SQLSTATE
  riêng cho chính sách hàng nên thư viện nhận theo văn bản tiếng Anh của máy chủ: cụm phải giữ
  `lc_messages` mặc định (xem `docs/10-phi-chuc-nang.md`, yêu cầu về cụm PostgreSQL).

Lớp 1 (bộ lọc truy vấn và kiểm khi `SaveChanges` của `ScopedDbContext`) với hai loại ngữ cảnh không
có địa bàn — **đề xuất của tài liệu theo hiện thực T1.2b**, `docs/06` mục 3.2:

- **Công dân** (`Citizen`): không có địa bàn để lọc, nên bộ lọc mặc định **không trả** bản ghi có phạm
  vi (`IAdminUnitScoped`). Truy vấn của công dân phải tự lọc theo chủ thể (công dân lập hồ sơ hoặc là
  một bên) bằng `IgnoreQueryFilters()` kèm điều kiện tường minh; lớp 2 (RLS-04) vẫn chặn dưới đó.
  Việc ghi của công dân lớp 1 không kiểm (không biết chủ sở hữu bản ghi), **chính sách hàng RLS-04
  quyết**; lỗi chặn trả `DATA_SCOPE_DENIED` theo ánh xạ `42501` ở trên.
- **Đường công khai** (`Public`): lớp 1 **chặn mọi ghi** (`PERMISSION_DENIED`), trước khi tới cơ sở
  dữ liệu; lớp 2 chặn lần nữa vì `gddd_public_read` không có quyền ghi.

## Thay đổi ở T1.C5 (từ báo cáo T1.6, T1.7, T1.9)

Ba tệp mới, nạp sau chín tệp quyền (`db/thu-tu-nap.txt`); phép thử T38–T40 ở `specs/kiem-thu-rang-buoc.sql`.

- `land_parcel/migrations/V004__public_geo.sql`: view `public_parcel_geometry` (`parcel_id`, `geom`,
  `centroid` của đúng các thửa `shared.public_land_parcel` cho thấy; cùng mã `CẦN CHỐT:
  T1.C1-PUBLIC-COLUMNS`) và `public_admin_unit` (ranh giới mọi phiên bản kèm `valid_from`, `valid_to`;
  ràng buộc 1, 2), `GRANT SELECT` cho `gddd_public_read`. Thay hai quyền đọc cột mà `infra/geo-tile`
  (T1.9) đang tự cấp cho `geo_tile_owner` trên `parcel_geometry`, `admin_unit`; hàm MVT nên đọc qua hai
  view này và bỏ hai câu `GRANT SELECT (...)` đó (việc của `platform-infra`).
- `land_parcel/migrations/V005__integration_sync.sql`: `sync_error_queue.ilis_parcel_id` và
  `uq_sync_error_target` thêm `COALESCE(ilis_parcel_id, '')`: lỗi của hai thửa chưa có trên sàn không còn
  gộp làm một. **Phá tương thích với `integration-gateway` hiện tại**: mệnh đề `ON CONFLICT` của
  `QueueError` phải liệt kê thêm biểu thức thứ năm, nếu không PostgreSQL báo không có ràng buộc khớp.
  Bảng `integration_webhook_receipt` (QT-W2, QT-W4): `UNIQUE (endpoint_code, webhook_ref)`, nội dung jsonb
  đã che, `CHECK (masking_applied = true)`. Nơi lưu nội dung của `integration_verbose_window` chưa tạo:
  `CẦN CHỐT: T1.C5-INTEGRATION-PAYLOAD-STORE` (`docs/12` `CC-124`).
- `common/migrations/V003__cdc.sql`: quyền đọc và publication `gddd_cdc_publication` cho 16 bảng nguồn
  `docs/03` mục 14.1–14.2 nêu tên, trừ bảng có dữ liệu nhân thân nguyên bản và `outbox_event`
  (`CẦN CHỐT: T1.C5-CDC-TABLES`, `CC-125`). Debezium cấu hình `publication.autocreate.mode = disabled`.
  Nạp trên cụm `wal_level` khác `logical` thì PostgreSQL chỉ cảnh báo, không lỗi.
- **`sync_error_queue.locked_parcel` do `integration-gateway` đặt** khi nhận `parcel.locked`
  (`contracts/events/catalog.yaml`); `svc_land_parcel` giữ quyền chỉ đọc bảng này, đúng ranh giới
  dữ liệu (bảng thuộc `integration-gateway`). Luồng: `integration-gateway` phát `sync.error_queued` →
  `land-parcel-service` đặt `land_parcel.trade_status = 'locked'`, phát `parcel.locked` →
  `integration-gateway` đặt `locked_parcel = true`.
- **Không thêm bảng inbox khử trùng sự kiện.** `docs/04` QT-E1 quy định khử trùng theo `event_id` lưu
  Redis 24 giờ, không yêu cầu lưu bền trong PostgreSQL; bên tiêu thụ phải idempotent theo dữ liệu (ví dụ
  đặt khoá thửa đã khoá là không đổi gì). Muốn khử trùng bền thì sửa QT-E1 trước (task sửa chương 04).

Đếm đối tượng (cơ sở dữ liệu trống sau `db/nap-thu.sh`, mười schema của sàn): trước T1.C5 100 bảng (kể cả
phân vùng), 2 view, 308 chỉ mục, 486 ràng buộc, 95 trigger, 35 chính sách hàng, 85 enum, 12 vai trò
`gddd_*`/`svc_*`, 0 publication. Sau T1.C5: xem `specs/kiem-thu-rang-buoc.md`.

## Thay đổi ở T1.C8: view công khai và security_barrier (từ báo cáo T1.9b)

Vấn đề T1.9b đo được (dưới `geo_tile_owner`, `enable_seqscan = off`): `security_barrier = true` ở
`land_parcel.public_parcel_geometry` và `land_parcel.public_admin_unit` chặn đẩy điều kiện
`geom && <khung tile>` vào trong view, vì toán tử `&&` của PostGIS không `LEAKPROOF`; mỗi tile quét cả
bảng. Cách sửa dưới đây là **đề xuất của tài liệu** (không có quyết định riêng của chủ đầu tư về chi
tiết này); căn cứ: `ADR-010`, CLAUDE.md ràng buộc 9, 10.

### Phân tích an toàn

- **Vai trò công khai tạo được hàm rò rỉ.** Mặc định `PUBLIC` có quyền `TEMP` trên cơ sở dữ liệu, nên
  `svc_land_parcel`, `svc_transaction` sau `SET ROLE gddd_public_read` tạo được
  `pg_temp.<hàm>` bằng plpgsql (ngôn ngữ tin cậy) ghi lại mọi giá trị nó nhận. Vậy mọi view công khai
  phải coi người gọi là có hàm rò rỉ.
- **Barrier chỉ cần ở view tự loại dòng** (WHERE hoặc JOIN). Điều kiện của chính sách hàng luôn chạy
  trước điều kiện không leakproof của người gọi, có hay không có barrier; và hàm của người gọi chỉ nhận
  được cột của view.
  - `land_parcel.public_admin_unit`: không WHERE, không JOIN, `admin_unit` không bật chính sách hàng →
    mọi dòng bảng nền đều là dòng view. **Bỏ barrier** (`land_parcel/migrations/V006__public_geo_bbox.sql`).
  - `shared.public_land_parcel`: không WHERE, không JOIN; dòng do chính sách `p_land_parcel_public`
    của `shared.land_parcel` (FORCE) lọc. **Bỏ barrier** (`shared/migrations/V003__public_view_index.sql`),
    để phép nối theo `id` dùng `land_parcel_pkey` thay vì quét cả bảng.
  - `land_parcel.public_parcel_geometry`: tự lọc dòng bằng JOIN với `shared.public_land_parcel`, còn
    `parcel_geometry` **không** có chính sách hàng. Bỏ barrier thì điều kiện của người gọi trên `geom`
    bị đẩy xuống lần quét `parcel_geometry` và chạy trên hình học của thửa chính sách che. Đo thật: bỏ
    barrier trong một giao dịch, phiên thiếu biến (view trả 0 dòng), hàm `pg_temp` vẫn nhận 1 hình học.
    **Giữ barrier**, thêm hàm theo khung.
- **Hàm `land_parcel.public_parcel_geometry_in_bbox(bbox geometry)`**: `SECURITY DEFINER`, chủ
  `gddd_owner` (cùng chủ view), `STABLE`, `search_path = pg_catalog, public`, trả `SETOF
  land_parcel.public_parcel_geometry` (đúng ba cột `parcel_id`, `geom`, `centroid`). Điều kiện `&&` nằm
  trong câu truy vấn của hàm nên dùng `idx_parcel_geom`; người gọi chỉ truyền một giá trị hình học, không
  đưa được hàm nào vào trong. Nối `shared.public_land_parcel`, nên dòng ra đúng bằng dòng view cho thấy
  với cùng biến phiên (chính sách áp cho chủ hàm vì FORCE). Không cố định `app.actor_kind`: như view.
  Chỉ `gddd_public_read` có `EXECUTE`.
- Không thêm hàm cho ranh giới: sau khi bỏ barrier, `boundary && <khung>` trên `public_admin_unit` dùng
  thẳng `idx_admin_unit_boundary`.

**Luật giữ từ nay:** view công khai nào tự lọc dòng bằng WHERE hoặc JOIN thì phải có `security_barrier`;
thêm WHERE vào `public_admin_unit` hay `public_land_parcel` thì bật lại barrier cùng lúc (và cần hàm theo
khung nếu muốn dùng chỉ mục). Phép thử T41 (`specs/kiem-thu-rang-buoc.sql`) kiểm luật này, kiểm kế hoạch
dùng chỉ mục và kiểm hàm rò rỉ `pg_temp` nhận 0 giá trị.

Đề xuất làm cứng thêm `REVOKE TEMP ON DATABASE ... FROM PUBLIC`: **đã làm ở T2.C1** (`QD-TEMP-01`, mục
"Thay đổi ở T2.C1" dưới); bớt đường tạo hàm rò rỉ nhưng không thay được barrier.

**Việc của `platform-infra`** (`infra/geo-tile/sql/020-ham-mvt.sql`): trong `geo_tile.parcels` và
`geo_tile.listings`, thay `JOIN land_parcel.public_parcel_geometry g ON g.geom && b.env_4326` bằng
`CROSS JOIN LATERAL land_parcel.public_parcel_geometry_in_bbox(b.env_4326) g`. `geo_tile.admin_units`
không phải đổi. `geo_tile_owner` có `EXECUTE` qua tư cách thành viên `gddd_public_read`.

## Thay đổi ở T2.C1 (gom "Cần sửa hợp đồng" của Mốc 1)

Hai tệp mới, thứ tự ở `db/thu-tu-nap.txt`; phép thử T41(d) viết lại, T42 mới (`specs/kiem-thu-rang-buoc.sql`),
số ERROR kỳ vọng 74 → 77.

- `common/migrations/V004__temp_privilege.sql` — **quyết định của người điều hành dự án** `QD-TEMP-01`
  (12/12/2026, đồng ý đề xuất của T1.C8; ghi ở `docs/13` mục 13.2), không phải quyết định của chủ đầu tư.
  `REVOKE TEMPORARY ON DATABASE <current_database()> FROM PUBLIC` trong khối `DO`. Không cấp lại `TEMP` cho
  vai trò nào: tìm `CREATE TEMP`, `CREATE TEMPORARY`, `pg_temp`, `ON COMMIT DROP` trong `services/`,
  `services-go/`, `libs/`, `infra/` ra 0 kết quả. Service nào sau này cần bảng tạm thì thêm migration
  `GRANT TEMP ON DATABASE ... TO svc_<tên>` kèm lý do. Quyền trên cơ sở dữ liệu không đi theo lược đồ:
  dựng cơ sở dữ liệu mới thì chạy lại tệp này (siêu người dùng hoặc chủ cơ sở dữ liệu).
  - T41(d): `gddd_public_read` không còn tự tạo được `pg_temp.<hàm>`, nhưng view vẫn phải an toàn trước
    người gọi có hàm rò rỉ. Phép thử dựng hàm rò rỉ bằng siêu người dùng trong schema tạm `kiem_thu_ro_ri`,
    cấp `EXECUTE` cho `gddd_public_read`, gọi dưới `svc_land_parcel SET ROLE gddd_public_read`, rồi xoá
    schema. Phản chứng (chạy tay): bỏ barrier của `public_parcel_geometry` thì hàm vẫn nhận 1 hình học.
  - T42: 13 vai trò `gddd_*`, `svc_*` không có `TEMP`; ba lệnh tạo bảng tạm, hàm `pg_temp` bị chặn.
- `shared/migrations/V004__parcel_source_time.sql` — đề xuất của tài liệu, từ báo cáo T1.6b:
  - Cột `shared.land_parcel.source_updated_at timestamptz` (`docs/05` mục 5.11 nguyên tắc 4; `docs/03`
    mục 4.1). Nguồn: `payload.source_updated_at` của `ilis.parcel_snapshot_synced`; `null` khi iLIS không
    trả (`CC-08`). Quyền cấp ở mức bảng nên `svc_land_parcel` ghi được ngay; publication CDC theo bảng
    nên Debezium thấy cột mới.
  - View `shared.public_land_parcel` thêm `planning_affected_area_m2` ở cuối (`CREATE OR REPLACE VIEW`,
    giữ quyền, không barrier vì vẫn không WHERE, không JOIN). Vẫn thuộc `T1.C1-PUBLIC-COLUMNS`.
  - **Việc của `land-parcel-service`**: ghi `source_updated_at` khi áp ảnh dữ liệu, bỏ qua ảnh có
    `source_updated_at` cũ hơn giá trị đang lưu; `GET /map/parcels/{parcel_code}/planning` đọc
    `planning_affected_area_m2` từ view công khai thay vì trả `null`.

## Thay đổi ở T2.C2 (gom "Cần sửa hợp đồng" của đợt 2a)

Chín tệp mới, thứ tự ở `db/thu-tu-nap.txt`; phép thử T43–T49 mới (`specs/kiem-thu-rang-buoc.sql`), T39 ghi
dưới phiên `system`, số ERROR kỳ vọng 77 → 96. Mọi thay đổi là **đề xuất của tài liệu**, không phải bản chốt.

- `common/migrations/V005__monthly_partitions.sql` — `common.create_monthly_partition`,
  `common.ensure_monthly_partitions` (SECURITY DEFINER, chủ `gddd_owner`, không cấp `PUBLIC`). Cách chạy định
  kỳ và xử lý khi DEFAULT có dòng: `docs/10` mục 10.6 "Phân vùng theo tháng".
- Bốn bảng phân vùng có phân vùng DEFAULT và hàm bọc riêng, cấp `EXECUTE` cho đúng service sở hữu:
  `blockchain.ensure_audit_log_partitions` (`svc_blockchain`, trong `blockchain` V003),
  `notification.ensure_notification_partitions` (`svc_notification`, `notification` V003),
  `land_parcel.ensure_integration_call_log_partitions` (`svc_integration_gateway`, `land_parcel` V007),
  `transaction.ensure_listing_view_partitions` (`svc_transaction`, `transaction` V003).
- `identity/migrations/V003__officer_role_same_day.sql` — `chk_officer_role_validity` cho `valid_to = valid_from`
  (gán rồi bỏ cùng ngày).
- `document/migrations/V003__version_head_withdraw.sql` — hàm `document.case_document_version_head` (chủ
  `gddd_integrity`, chỉ `svc_document` gọi) cho số phiên bản kế tiếp mà bên đồng hồ sơ không thấy hết dòng;
  xoá mềm `withdrawn_at`, `withdrawn_by_citizen_id`, trigger `trg_case_document_withdrawn`; `CC-151`.
- `blockchain/migrations/V003__chain_seq_audit_ledger.sql` — trigger chuỗi băm cấp lại `seq` sau khoá
  tư vấn (thứ tự `seq` bằng thứ tự nối chuỗi); `svc_blockchain` có `USAGE` trên sequence; `audit_log`
  thêm `ledger_record_type`, `ledger_record_id`; `blockchain_anchor` thêm `tsa_token`, `tsa_authority`,
  `tsa_timestamp`. Không thêm cột mã xác minh (`CC-103` chưa chốt).
- `notification/migrations/V003__templates_dedup_partitions.sql` — `notification_template`,
  `notification_template_version`, `notification_dedup_key` (S/I/U hai bảng mẫu, S/I bảng khoá cho
  `svc_notification`), `notification.template_version_no`; `CC-152`.
- `land_parcel/migrations/V008__sync_error_scope.sql` — `sync_error_queue.admin_unit_code`,
  `admin_unit_candidate_codes`; `ENABLE`, `FORCE ROW LEVEL SECURITY` với `p_sync_error_scope` (theo
  `common.app_case_unit_in_scope`) và `p_sync_error_system` (`app.actor_kind = system`). Chính sách hàng
  nay trên 27 bảng, 37 chính sách (`docs/06` `RLS-07`).
- `transaction/migrations/V004__anchor_immediate_restriction.sql` — `anchor_immediate` thêm
  `restriction_add` (vào tập tối thiểu trigger giữ, QT-R5) và `restriction_remove` (chỉ giá trị, `CC-160`);
  ghi một dòng `system_setting_history`.

## Thay đổi ở T2.C3 (gom "Cần sửa hợp đồng" của đợt 2b)

Bốn tệp mới, thứ tự ở `db/thu-tu-nap.txt`; phép thử T50–T53 mới (`specs/kiem-thu-rang-buoc.sql`), số
ERROR kỳ vọng 96 → 108. Mọi thay đổi là **đề xuất của tài liệu**, không phải bản chốt.

- `transaction/migrations/V005__reject_template_checks.sql`
  - `chk_csh_reject_no_free_text`: dòng `case_state_history` với `action_code = reject` không có
    `reason_text` (CLAUDE.md ràng buộc 7). Áp cả cho lãnh đạo từ chối.
  - `chk_csh_action` thay bằng `chk_csh_action_code`, thêm `note` (ghi chú của cán bộ, không đổi trạng
    thái); `chk_csh_note` buộc `from_state = to_state`, nội dung không rỗng, ghi chú nội bộ không hiện cho
    công dân.
  - `verification_check` chỉ thêm (BR-015): bỏ `uq_verification_check`, thêm `superseded_at`,
    `superseded_by`, chỉ mục duy nhất một phần `uq_verification_check_current`, trigger
    `trg_verification_check_append_only`.
  - Enum `supplementary_check_code` (`no_right_restriction`) và bảng `supplementary_check` cho kiểm bổ
    sung thứ năm, có chính sách hàng `p_supplementary_check_case`. Chặn hay cảnh báo: `CC-167`.
- `identity/migrations/V004__access_review.sql` — bảng `access_review` (đợt rà soát quyền, AC-034).
- `blockchain/migrations/V004__security_alert_review.sql` — bảng `security_alert_review` (ghi nhận đã
  xem cảnh báo bảo mật), bất biến, `svc_blockchain` chỉ `SELECT`, `INSERT`.
- `notification/migrations/V004__account_security_topic.sql` — chủ đề `account_security` trong
  `chk_notif_topic`, `chk_nt_topic`; `content_kind` thêm `notification_template`.

Chính sách hàng nay trên 28 bảng, 38 chính sách.

**Thay đổi phá tương thích với mã đang chạy** (service phải sửa theo):

1. `transaction-service` ghi `reason_text` khi từ chối (`RejectCoreAsync`, lãnh đạo từ chối kèm `note`)
   sẽ bị CSDL từ chối. Bỏ trường; diễn giải cho công dân lấy ở `reject_reason.remediation_hint`.
2. `transaction-service` cập nhật kết quả `verification_check` tại chỗ (`RefreshAsync`, ghi kết quả chính
   thức) sẽ bị trigger chặn. Lần kiểm mới: trong một giao dịch, đặt `superseded_at`, `superseded_by` cho
   bản hiện hành rồi thêm bản mới. Đọc "kết quả hiện hành" phải lọc `superseded_at IS NULL`.
3. Mã đọc hoặc bắt tên ràng buộc `chk_csh_action` phải đổi sang `chk_csh_action_code`. Bản sao
   `services-go/notification/internal/dispatch/contract/common/types.v1.schema.json` còn
   `x-source` cũ, cần sao lại từ `contracts/events/common/`.

**Thay đổi phá tương thích ở hợp đồng API của T2.C3** (ghi ở đây vì `contracts/` chưa có README):

1. `POST /admin/cases/{id}/reject`: bỏ `reason_text`, thân `additionalProperties: false` (gửi trường lạ
   trả 400). `POST /admin/cases/{id}/leader-approve`: thân đóng, `note` chỉ khi `decision = approve`.
2. `POST /admin/users`: `Idempotency-Key` bắt buộc; `email`, `unit_name` bắt buộc, không nhận `null`
   (cả ở `PATCH`); phản hồi là `OfficerAccountCreateResult`. `PasswordResetResult` bắt buộc
   `one_time_password_redelivered`.
3. `AnchorProof.anchors` nay được rỗng (`anchor_status = pending`); `AuditLogEntry.anchor` nay được
   `null`. Client đang giả định có ít nhất một phần tử phải xử lý trạng thái chờ.
4. `POST /admin/cases/{id}/verification/refresh` không còn đổi `received → verifying`; dùng
   `POST /admin/cases/{id}/verification/claim`.
5. `POST /admin/sync-errors/{id}/resolve`: hành động không hợp lệ với mã lỗi trả 400 (chương 04 QT-I7);
   `manual_assign` cho `e_treasury_ref` chưa nhận (`CC-175`).

Thêm mới, không phá vỡ: năm RPC của `gddd.identity.v1.AccessService` (`buf breaking` so với `moc-2`
sạch), bảy đường dẫn, các trường tuỳ chọn, `revoked_by` của `security.session_revoked`.

## Thay đổi ở T2.C5 (gom "Cần sửa hợp đồng" của T2.2d, T2.3c, T2.4c, T2.6d, T2.7c, T2.13)

Ba tệp mới, thứ tự ở `db/thu-tu-nap.txt`; phép thử T54, T55 mới (`specs/kiem-thu-rang-buoc.sql`), số ERROR kỳ
vọng 108 → 110. Mọi thay đổi là **đề xuất của tài liệu**, không phải bản chốt.

- `common/migrations/V006__partition_concurrency.sql` — `common.create_monthly_partition` lấy khoá tư vấn mức
  giao dịch theo bảng cha trước bước kiểm tồn tại, và bắt `duplicate_table`, `unique_violation` của câu
  `CREATE TABLE ... PARTITION OF` (trả `NULL` như "đã có"). Sửa một chỗ cho cả bốn hàm bọc
  `ensure_*_partitions` (báo cáo T2.6d: 42P07 khi hai bản `transaction-service` gọi đồng thời). T54 dựng hai
  phiên bằng `dblink`; phản chứng đã chạy tay: nạp lại thân hàm của V005 thì phiên thứ hai báo
  `relation "listing_view_2099m01" already exists`.
- `land_parcel/migrations/V009__reconcile_request.sql` — `sync_error_queue` thêm `reconcile_request_id`,
  `requested_by_citizen_id`, `request_payload_sha256`, ràng buộc `chk_seq_reconcile_request`, chỉ mục
  `uq_sync_error_reconcile_request`; `uq_sync_error_target` thêm biểu thức thứ sáu. Cho RPC
  `IlisService.QueueReconcileRequest` (chương 04 QT-P5).
- `reporting/migrations/V003__export_case_list.sql` — `chk_export_report_code` thêm `case_list` (nút "Xuất danh
  sách" của A-02).

**Thay đổi phá tương thích với mã đang chạy** (service phải sửa theo):

1. `integration-gateway`: mệnh đề `ON CONFLICT` của `INSERT INTO land_parcel.sync_error_queue`
   (`services-go/integration-gateway/internal/store/syncjob.go`) liệt kê năm biểu thức; chỉ mục nay có sáu,
   nên câu lệnh cũ lỗi "there is no unique or exclusion constraint matching the ON CONFLICT specification".
   Thêm `COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid)` vào cuối danh sách.

**Thay đổi ở hợp đồng API, gRPC, sự kiện của T2.C5** (ghi ở đây vì `contracts/` chưa có README):

Phá tương thích:

1. `POST /admin/templates/{code}/drafts/{draft_id}/preview`: thiếu placeholder trả `400 VALIDATION_FAILED` (bỏ
   `422`; hiện thực T2.4c đang trả `422 CASE_INVALID_TRANSITION`).
2. `POST /admin/exports`: `report_code` nay là enum giá trị CSDL (`case_volume`, ..., `case_list`), không còn
   chuỗi tự do theo đoạn đường dẫn báo cáo (ví dụ cũ `by-admin-unit` sẽ bị 400). Chưa có service nào phục vụ
   (reporting-service ở Mốc 4).
3. `GET /me/parcels` `meta.ilis_available`: nghĩa đổi từ "lần đọc iLIS của yêu cầu này lỗi" sang "trạng thái
   đầu nối iLIS theo `integration-gateway`" (kiểu không đổi).

Thêm mới, không phá vỡ (`buf breaking` so với `moc-2` sạch): RPC `IlisService.QueueReconcileRequest`,
`IlisService.GetIlisAvailability`, `DocumentService.GetDownloadUrl`, trường tuỳ chọn `VerifySignatureRequest.signed_object` (thông điệp `SignedObject`, docs/09 mục 9.4a), dịch vụ mới
`gddd.transaction.v1.SettingService.GetSettings`, enum `gddd.landparcel.v1.SyncErrorStatus`; hai đường dẫn
`POST /admin/users/{id}/access-review`, `POST /admin/access-reviews/{id}/close` (229 đường dẫn); tham số lọc
`target_label`, `actor_kind`, `client_ip` của `GET /admin/audit-logs`; trường `AccessReview.closed_by`,
`AccessReview.version`, `ContentTemplateVersion.version`, `SecurityAlert.admin_unit_code`; `admin_unit_code` tuỳ
chọn trong `security.alert_raised` v2 (bên phát cũ vẫn hợp lệ); mã `502`, `409` của
`POST /me/parcels/reconcile-request`, `502` của `GET /cases/{id}/intake-receipt`.

## Thay đổi ở T2.C6 (gom "Cần sửa hợp đồng" của T2.10c)

Một tệp mới, thứ tự ở `db/thu-tu-nap.txt`; phép thử T56 mới (`specs/kiem-thu-rang-buoc.sql`), số ERROR kỳ vọng
110 → 113. Mọi thay đổi là **đề xuất của tài liệu**, không phải bản chốt.

- `land_parcel/migrations/V010__sync_error_resolution_key.sql` — `sync_error_queue` thêm
  `resolution_audit_log_id` (id dòng nhật ký kiểm toán của quyết định, cũng là `ledger_record.record_id` của
  `sync_error_resolution`; chương 09 mục 9.6 "Khoá ghi mốc", chương 04 QT-I9), ràng buộc
  `chk_seq_resolution_audit` (`NOT VALID`: dòng đóng phải có id này, id này chỉ có khi có `resolution_action`),
  chỉ mục `uq_sync_error_resolution_audit`. Lý do: khoá cũ `record_id = sync_error_queue.id` làm quyết định
  thứ hai của cùng một bản ghi lỗi trùng khoá khác băm, `blockchain-service` không nối chuỗi lần hai, nên quyết
  định đó không bao giờ được ghi mốc (ràng buộc 6).

**Thay đổi phá tương thích với mã đang chạy** (service phải sửa theo):

1. `integration-gateway`: câu `UPDATE land_parcel.sync_error_queue` ghi phán quyết
   (`services-go/integration-gateway/internal/store/admin.go`) phải đặt `resolution_audit_log_id` bằng
   `aggregate_id` của sự kiện `audit.entry_recorded` ghi cùng giao dịch; thiếu thì `chk_seq_resolution_audit`
   chặn (23514). `ledger_record.record_id` của sự kiện đó đổi từ `sync_error_queue.id` sang cùng giá trị
   `aggregate_id`; tra trạng thái ghi mốc (`AnchorService.BatchGetRecordAnchorStatus`) theo khoá mới.

**Thay đổi ở hợp đồng API, gRPC của T2.C6** (ghi ở đây vì `contracts/` chưa có README):

Phá tương thích:

1. `AnchorRef` (`common.yaml`): `status` bắt buộc; có `id` (chuỗi) thì bắt buộc `anchor_group_id`, `anchor_mode`,
   `network`, `anchor_role`, `status`, `cross_check_status`; `id` null hoặc vắng thì `merkle_root`, `chain_id`,
   `tx_hash`, `block_number` phải null hoặc vắng (chương 04 `QT-AP6`). Hiện thực `blockchain-service`,
   `integration-gateway`, `transaction-service` hiện có đã thoả; phá vỡ với bên trả nào đặt mã khi chưa có lô.
2. `SyncError.anchor` (`integration-gateway`) tra theo khoá mới `(sync_error_resolution, resolution_audit_log_id)`
   (chương 04 `QT-I9`); xem mục CSDL ở trên.

Thêm mới, không phá vỡ: `SyncError.resolution_audit_log_id`; `422` của
`POST /admin/cases/{id}/verification/refresh` (hiện thực đã trả); ghi rõ `404 intake_receipt/not_generated` của
`GET /cases/{id}/intake-receipt` khi `DocumentService.GetDownloadUrl` trả `NOT_FOUND`; `TemplatePreview.missing_placeholders`
`maxItems: 0`, `deprecated` (giữ trường); chú thích giới hạn 200 khoá của `SettingService.GetSettings` (chỉ đổi chú
thích `.proto`, mã sinh không đổi hành vi).

## Thay đổi ở T2.C7 (gom "Cần sửa hợp đồng" của T2.10d)

Một tệp mới, thứ tự ở `db/thu-tu-nap.txt`; phép thử T57 mới, T55 sửa dữ liệu (`specs/kiem-thu-rang-buoc.sql`), số
ERROR kỳ vọng 113 → 120. Mọi thay đổi là **đề xuất của tài liệu**, không phải bản chốt.

- `land_parcel/migrations/V011__sync_error_recurrence.sql`:
  1. `uq_sync_error_target` thành chỉ mục duy nhất **một phần** `WHERE status IN ('open', 'investigating')`: một
     đối tượng có nhiều nhất một dòng mở, nhiều dòng đã đóng. Trước đây lệch tái phát sau khi dòng đã `resolved`
     hoặc `ignored` va vào dòng đã đóng và bị bỏ qua lặng lẽ (không vào hàng đợi, không khoá thửa; trái ràng buộc
     3). Quy tắc mở lại và ngoại lệ `confirm_platform`, `ignored` cùng giá trị: chương 03 mục 10.5 "Lệch tái
     phát", chương 04 `QT-I10`, `[CẦN CHỐT]` `CC-186`. Chỉ mục mới `idx_sync_error_target_closed` để tra quyết
     định đóng gần nhất.
  2. `chk_seq_reconcile_value` (`NOT VALID`): dòng có `reconcile_request_id` ghi nội dung công dân khai vào
     `platform_value` với `source = citizen_reconcile_request`, `certificate_no` không rỗng, chỉ các khoá
     `map_sheet_no`, `parcel_no`, `admin_unit_code`, `note` ngoài ra; `external_value` rỗng. Dòng do đồng bộ phát
     hiện không mang `source = citizen_reconcile_request`. Khớp hiện thực T2.10d.

**Thay đổi phá tương thích với mã đang chạy** (service phải sửa theo):

1. `integration-gateway`, bộ đồng bộ (`services-go/integration-gateway/internal/store/syncjob.go`, `QueueError`):
   mệnh đề `ON CONFLICT (sáu biểu thức)` phải thêm vị từ `WHERE status IN ('open', 'investigating')` ngay sau danh
   sách biểu thức; thiếu thì lỗi "there is no unique or exclusion constraint matching the ON CONFLICT
   specification" (T57 chứng minh). Bỏ được `WHERE sync_error_queue.status IN (...)` của `DO UPDATE` (thừa). Khi
   không có dòng mở, thực hiện bước 2 của quy tắc lệch tái phát (chương 03 mục 10.5) trước khi chèn: tra dòng
   đóng gần nhất, nếu `confirm_platform` hoặc `ignored` và `platform_value`, `external_value` bằng đúng thì chỉ
   `UPDATE occurrence_count + 1, last_seen_at` của dòng đó, không chèn, không phát sự kiện. `QueuedError.Skipped`
   chỉ còn nghĩa cho trường hợp này.
2. `integration-gateway`, yêu cầu đối chiếu (`internal/store/reconcile.go` ở nhánh `m2/T2.10d`):
   đổi đích xung đột thành `ON CONFLICT (reconcile_request_id) WHERE reconcile_request_id IS NOT NULL DO NOTHING`;
   mệnh đề sáu biểu thức hiện tại lỗi như trên. Hình dạng `platform_value` đang ghi đã khớp
   `chk_seq_reconcile_value`; gỡ `CẦN CHỐT: T2.10d-RECONCILE-VALUE`.

**Thay đổi ở hợp đồng API, gRPC của T2.C7**: chỉ chú thích, không phá vỡ (`buf breaking` so với `moc-2` sạch).
`IlisService.GetIlisAvailability`: `available` khi `status` là `healthy` hoặc `degraded` và bộ ngắt mạch không
mở (bỏ giá trị `connected` không có trong enum; chương 04 `QT-P6`; gỡ `CẦN CHỐT: T2.10d-ILIS-AVAILABLE-STATUS`).
`IlisService.QueueReconcileRequest`: cùng `request_id` khác `citizen_id` trả `ALREADY_EXISTS`
(`IDEMPOTENCY_KEY_REUSED`), không lộ mục đã có (chương 04 `QT-P5`). OpenAPI `SyncError.platform_value`,
`external_value`, `occurrence_count` thêm mô tả.

## Thay đổi ở T2.C8 (gom "Cần sửa hợp đồng" của T2.15, T2.10e, T2.13b, T2.5d)

Một tệp mới, thứ tự ở `db/thu-tu-nap.txt`; phép thử T58 mới (`specs/kiem-thu-rang-buoc.sql`), số ERROR kỳ vọng
120 → 126. Mọi thay đổi là **đề xuất của tài liệu**, không phải bản chốt.

- `document/migrations/V004__officer_signature_verification.sql`: bảng `officer_signature_verification` lưu chuỗi
  JCS (`canonical_json`, `jcs-v1`) và bằng chứng của mỗi lần `DocumentService.VerifySignature` có `signed_object`
  và có kết luận, hợp lệ lẫn không hợp lệ (chương 03 mục 6.4a, chương 09 mục 9.4a; gỡ
  `CẦN CHỐT: T2.5d-JCS-STORAGE`). Bất biến (`forbid_update_delete`); `svc_document` chỉ `SELECT`, `INSERT`;
  chính sách hàng: ghi dưới phiên `system` hoặc của chính cán bộ ký, đọc dưới phiên `system` hoặc cán bộ được xem
  nội dung hồ sơ (quản trị hệ thống đọc 0 dòng). Ràng buộc: hợp lệ thì `canonical_sha256 = signed_digest`,
  `canonical_sha256 = sha256(canonical_json)`, `target_version` dạng thập phân ngắn nhất. Thời hạn lưu `CC-188`.

Không đổi lược đồ cho hai quy tắc lệch tái phát (chương 03 mục 10.5): phép tra dòng đóng gần nhất thêm vị từ
`reconcile_request_id IS NULL` trong câu truy vấn (`idx_sync_error_target_closed` không chứa cột này); bước chỉ
tăng `occurrence_count` cũng tăng `version`.

**Service phải làm theo** (không phá câu lệnh đang chạy; phần việc mới):

1. `document-service` (`VerifyOfficerSignature`): ghi một dòng `officer_signature_verification` cho mỗi lần kiểm có
   `signed_object` và có kết luận, trước khi trả phản hồi; ghi không được thì trả `UNAVAILABLE`. Gỡ
   `CẦN CHỐT: T2.5d-JCS-STORAGE`.
2. `integration-gateway` (bộ đồng bộ, bước 2 lệch tái phát): câu tra dòng đóng gần nhất thêm
   `AND reconcile_request_id IS NULL`; câu `UPDATE` chỉ tăng `occurrence_count` thêm `version = version + 1`,
   `updated_at = now()`.

## Thay đổi ở T2.C10 (từ báo cáo V2 lần 1: L1, G1–G4)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt.

| Tệp | Nội dung |
|---|---|
| `blockchain/migrations/V005__verification_code.sql` | Bảng `verification_code` (docs/03 mục 10.2c): mã xác minh của công dân, 22 ký tự base64url, duy nhất, bất biến. `trg_vc_guard` chỉ cho gán khi bản ghi thuộc lô primary `confirmed` (CLAUDE.md ràng buộc 6). `CC-103` vẫn mở, đây là đề xuất mặc định. Phép thử T59. |
| `land_parcel/migrations/V012__admin_unit_short_code_required.sql` | `chk_admin_unit_active_short_code` (`NOT VALID`): phường, xã đang hiệu lực phải có `short_code`, vì không sửa được sau khi nạp mà mã hồ sơ cần nó. Phép thử T60; T26, T28 thêm `short_code` cho dữ liệu thử. |
| `transaction/migrations/V006__case_code_sheet_group.sql` | `chk_case_seq_sheet_group` (`NOT VALID`): `case_code_sequence.map_sheet_no` là nhóm thứ 3 đã chuẩn hoá, đúng 3 chữ số (docs/03 mục 2.2, `CC-190`). Phép thử T61. |
| `document/migrations/V005__citizen_signature_verification.sql` | `officer_signature_verification`: `officer_id` thành nullable, thêm `citizen_id`, `chk_osv_signer` (đúng một người ký), `p_osv_insert` cho phép công dân ghi bản ghi của chính mình (docs/04 `QT-C18a`, `CC-189`). Phép thử T62. |

Thay đổi phá tương thích với dữ liệu hiện có: seed giả lập phải có `short_code` cho mọi phường, xã `active`; `transaction-service` phải ghi khoá đã chuẩn hoá vào `case_code_sequence`; mã đọc `officer_signature_verification.officer_id` phải chịu được null.

## Thay đổi ở T3.C1 (hợp đồng dòng tiền và tích hợp sau đợt 3a)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt; mã `CC` ở `docs/12`.

| Tệp | Nội dung |
|---|---|
| `identity/migrations/V005__finance_permissions.sql` | Ba mã quyền `case.register`, `escrow.dispute.record`, `integration.read` và sáu dòng gán (93 mã, 196 dòng; docs/06 mục 2.8; `CC-198`). `kiem-tra-doi-chieu.py` đổi sang đọc mọi khối `INSERT INTO permission`, `INSERT INTO role_permission`. |
| `transaction/migrations/V008__finance_registration.sql` | Khoá `escrow_release_due_working_days` (2, `BR-041`), `fee_schedule_hdnd` (mọi mức null, `CC-51`); bảng `business_code_sequence` (bộ đếm `order_code` toàn thành phố theo năm, `CC-200`); cột căn cứ đóng tranh chấp của `escrow_deposit` (`chk_escrow_dispute_closed`, `CC-202`); `case_party.citizen_linked_at`, `citizen_link_method` (`CC-204`). |
| `land_parcel/migrations/V013__treasury_queue_tax_tracking.sql` | `sync_error_queue.treasury_reconciliation_id` (`uq_sync_error_treasury_recon`, biểu thức thứ bảy của `uq_sync_error_target`); bảng `tax_declaration_tracking`; `integration_call_log.case_code` (`chk_icl_case_code`, `CC-205`). |
| `reporting/migrations/V004__export_integration_reconciliation.sql` | `chk_export_report_code` thêm `integration_call_log`, `treasury_reconciliation`. |

Thay đổi phá tương thích với mã đã hợp nhất: `uq_sync_error_target` có thêm biểu thức thứ bảy, nên mệnh đề
`ON CONFLICT` của `services-go/integration-gateway/internal/store/syncjob.go` (`QueueError`) phải thêm
`COALESCE(treasury_reconciliation_id, '00000000-0000-0000-0000-000000000000'::uuid)` vào cuối danh sách
biểu thức, nếu không PostgreSQL báo "there is no unique or exclusion constraint matching the ON CONFLICT
specification". `specs/kiem-thu-rang-buoc.sql` T57 đã sửa theo; T66 kiểm các ràng buộc mới (10 lệnh bị chặn).

## Thay đổi ở T3.C2 (hợp đồng sau đợt 3a'/3b)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt; mã `CC` ở `docs/12`.

| Tệp | Nội dung |
|---|---|
| `transaction/migrations/V009__party_unique_fee_roles.sql` | (1) Bỏ `uq_case_party`, thay bằng bốn chỉ mục duy nhất một phần: `uq_case_party_citizen` (`citizen_id`), `uq_case_party_nid` (`national_id_hash`, kể cả dòng đã gắn công dân), `uq_case_party_org` (`organization_id` khi không có băm), `uq_case_party_unknown` (dòng không định danh, một dòng mỗi vai như cũ). Nhiều người thừa kế chưa đăng nhập sàn ghi được cùng lúc (mã `T3.4-PARTY-UNIQUE`). (2) `fee_payer_role` thêm `donor`, `donee`, `heir`, `mortgagor`, `mortgagee`, `lessor`, `lessee`; `fee_type` thêm `mortgage_registration_fee`. Làm bằng đổi tên kiểu cũ, `CREATE TYPE` kiểu mới cùng tên, đổi kiểu cột, xoá kiểu cũ (không dùng `ADD VALUE`, lý do ở đầu tệp); giá trị mới đặt sau giá trị cũ để số thứ tự `.proto` không đổi. `trg_fee_item_payer_role_ins`, `_upd`: `payer_role` phải trùng vai của `payer_party_id`; dòng cũ của hồ sơ không phải chuyển nhượng được đổi theo vai thật. (3) `fee_schedule_hdnd` thêm khoá `mortgage_registration_fee_vnd` (null, `CC-51`). (4) `payment_order.order_kind` (`fee`, `escrow_deposit`; `chk_order_kind`). (5) `chk_mortgage_registration_no` (`NOT VALID`): thế chấp đã ghi `registered_at` phải có `registration_no`. (6) Trường của artboard ba màn nộp hồ sơ (báo cáo T3.5): `case_mortgage_detail.credit_institution_branch`, `loan_purpose` (`chk_mortgage_loan_purpose`); `case_lease_detail.land_use_purpose`; `lease_rent_cycle` thêm `semiannual` (đổi kiểu như mục 2; không có trong `.proto`); `case_inheritance_detail.decedent_died_on`, `decedent_last_residence_text`; `case_party.is_minor`, `resides_abroad`, `tax_code`, `representative_name`, `head_office_address` (`chk_party_org_fields`). |

Thay đổi phá tương thích với mã đã hợp nhất (`transaction-service` sau T3.4): (a) ghi `fee_item` của tặng cho,
thừa kế, thế chấp, cho thuê với `payer_role` `transferor`/`transferee` nay bị chặn: phải ghi đúng vai của bên
nộp (`FeeEstimator.PayerRole`, `FeeEstimator.PartyRole`, `FinanceQueries.PayerRoleOf`); (b) hoàn tất đăng ký thế
chấp ghi `registered_at` mà không ghi `registration_no` nay bị chặn (`docs/04` `QT-F15`); (c) `EnsureNoUnlinkedDuplicates`
trong `CitizenCaseCommands` không còn cần (CSDL chỉ chặn trùng thật, `409 CONFLICT_DUPLICATE`). T67 của
`specs/kiem-thu-rang-buoc.sql` kiểm các ràng buộc mới (7 lệnh bị chặn, tổng 183).

## Thay đổi ở T4.C0 (mở Mốc 4, hợp đồng treo sau V3)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt.

| Tệp | Nội dung |
|---|---|
| `land_parcel/migrations/V014__parcel_open_case.sql` | Bảng `parcel_open_case` (bản chiếu hồ sơ đang mở của thửa, nguồn `MyParcel.open_case`, `docs/04` `QT-P7`); khoá chính `(parcel_id, case_id)`, `chk_poc_case_code`, `idx_poc_parcel_held`; `svc_land_parcel` S I D; chính sách hàng `p_parcel_open_case_scope`, `p_parcel_open_case_citizen`. |
| `blockchain/migrations/V006__privacy_request_decision.sql` | `ledger_record_type` thêm `privacy_request_decision` (quyết định trả lời, từ chối yêu cầu của chủ thể dữ liệu; `docs/04` `QT-PR12`); dựng lại kiểu, đổi kiểu bốn cột `transaction_hash_chain.record_type`, `anchor_record_link.record_type`, `verification_code.record_type`, `audit_log.ledger_record_type`. |
| `transaction/migrations/V010__anchor_immediate_privacy.sql` | Giá trị `anchor_immediate` thêm `privacy_request_decision`; **không** đổi tập tối thiểu của `guard_system_setting`. |

Không phá tương thích với mã đã hợp nhất (thêm bảng, thêm giá trị enum cuối danh sách). Bộ ánh xạ enum `ledger_record_type` của `libs/dotnet/Gddd.Outbox` (`LedgerRecordType`, `AuditRecorder`) và `services-go/blockchain` phải thêm `privacy_request_decision` trước khi `identity-service` ghi loại này. `land-parcel-service` phải ghi bảng này khi nhận
`SetParcelCaseHold` có `case_ended`; `transaction-service` phải gửi `case_id`, `case_code`, `case_ended` và gửi lại
một lần cho mọi hồ sơ đang mở sau khi triển khai. `specs/kiem-thu-rang-buoc.sql` T70 kiểm bảng mới (4 lệnh bị chặn,
tổng 195).

## Thay đổi ở T4.C1 (hợp đồng sau T4.3 document-service)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt.

| Tệp | Nội dung |
|---|---|
| `blockchain/migrations/V007__retention_legal_hold.sql` | `ledger_record_type` thêm `retention_legal_hold` (đặt, gỡ cờ giữ lại vì lý do pháp lý; `docs/04` `QT-RT9`); dựng lại kiểu như V006. Ghi theo lô, không thêm vào `anchor_immediate`. |
| `transaction/migrations/V011__anchor_immediate_privacy_mandatory.sql` | Bổ sung từ báo cáo T4.9: định nghĩa lại `guard_system_setting`, tập tối thiểu của `anchor_immediate` thêm `privacy_request_decision` (năm loại; trước chỉ có trong giá trị từ V010). Câu `UPDATE` chỉ chạy khi giá trị thiếu loại này. `services-go/blockchain` (`MandatoryImmediate`, mặc định `GDDD_ANCHOR_IMMEDIATE_TYPES`) và `libs/dotnet/Gddd.Outbox` (`AuditRecorder.MandatoryImmediateTypes`) phải thêm; tới khi đó `kiem-tra-ghi-moc-tuc-thoi.py` ghi `[CHO]` cho đúng loại này. |
| `document/migrations/V007__retention_hold_history.sql` | (1) `document_type.retention_policy_code` (khoá ngoài, rỗng là chưa gắn thời hạn). (2) Bảng `retention_policy_history` (chỉ thêm, ghi bằng `trg_retention_policy_history_ins`, `_upd`); `retention_policy` không xoá, không đổi mã, mỗi lần sửa tăng `version` (`trg_retention_policy_guard_upd`, `trg_retention_policy_no_delete`); `retention_due_item.policy_version`. (3) Bảng `retention_legal_hold` (cờ mức hồ sơ, `uq_rlh_active_case`, `chk_rlh_*`, `trg_rlh_guard_upd`, `trg_rlh_no_delete`); `retention_due_item.legal_hold_id`, `legal_hold_release_reason` (`chk_rdi_hold_release`); `trg_rdi_hold_blocks_destroy` với hàm `retention_case_on_hold` (`SECURITY DEFINER`, chủ `gddd_integrity`). (4) `case_document.destroyed_at`, `destroyed_by_due_item_id` (`chk_doc_destroyed`, `trg_case_document_destroyed`). (5) Chính sách hàng `p_rdi_scope`, `p_rdi_system`, `p_rlh_scope`, `p_rlh_system`; `svc_document` S I trên `retention_policy_history`, S I U trên `retention_legal_hold`. |

Đếm sau T4.C1 trên cơ sở dữ liệu nạp thật: 34 bảng có chính sách hàng, 52 chính sách. Không phá tương thích với mã đã
hợp nhất, trừ một điểm: `retention_due_item` bật chính sách hàng, nên `document-service` phải chạy tiến trình nền dưới
phiên `system` và đọc, xác nhận dưới phiên cán bộ có phạm vi (đã làm vậy ở T4.3 theo báo cáo; nếu chưa thì danh sách
trả rỗng). Bộ ánh xạ `ledger_record_type` của `libs/dotnet/Gddd.Outbox` và `services-go/blockchain` phải thêm
`retention_legal_hold` trước khi `document-service` ghi loại này. `specs/kiem-thu-rang-buoc.sql` T71 kiểm phần mới.

## Thay đổi ở T4.C2 (hợp đồng sau T4.5, T4.6, T4.12; phần D từ T4.1, phần E từ T4.11)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt.

| Tệp | Nội dung |
|---|---|
| `blockchain/migrations/V008__setting_complaint_ledger.sql` | `ledger_record_type` thêm `setting_change`, `complaint_response` (`docs/04` `QT-S9`, `QT-K8`, `CC-233`); dựng lại kiểu như V006, V007. Ghi theo lô. |
| `transaction/migrations/V012__setting_approval_complaint_code.sql` | (1) `system_setting_history` thêm `change_kind` (`applied`, `proposed`, `approved`, `rejected`; mặc định `applied`), `proposal_id` (tự tham chiếu), `rejected_by_officer_id`, `decision_note`; ràng buộc `chk_ssh_change_kind`, `chk_ssh_proposal_link`, `chk_ssh_proposed`, `chk_ssh_approved`, `chk_ssh_rejected`, `chk_ssh_rejected_by_only_rejected`; `uq_ssh_decision`; trigger `trg_ssh_decision_ins` (đề nghị cùng khoá, người quyết định khác người đề nghị). Dòng có sẵn phân loại lại theo quy ước T4.5 (tạm tắt trigger chỉ-INSERT trong giao dịch của migration). (2) `business_code_sequence.chk_bcs_kind` thêm `complaint`. |
| `common/migrations/V007__cdc_branch_sync_error.sql` | Publication CDC thêm `identity.registry_branch` và `land_parcel.sync_error_queue` với **danh sách cột** không có dữ liệu cá nhân; `GRANT SELECT` của `gddd_cdc` theo cột. Chạy bằng siêu người dùng; chạy lại không lỗi. |
| `notification/migrations/V005__officer_deadline_topics.sql` | `chk_notif_topic`, `chk_nt_topic` thêm `privacy_request`, `periodic_report`. |
| `notification/migrations/V006__news_version_pin.sql` | `news_article_version.is_pinned` (ghim theo phiên bản, `docs/04` `QT-NW13`); phiên bản đang phát hành nhận giá trị hiện tại của tin. |

Tương thích với mã đã hợp nhất: mọi cột mới có mặc định hoặc cho phép rỗng, giá trị enum thêm cuối danh sách, nên mã
hiện có vẫn chạy. Việc của từng service: `transaction-service` ghi `change_kind`, `proposal_id`, phục vụ
`approve`/`reject`, cấp mã khiếu nại bằng `business_code_sequence` (`QT-K9`), ghi mốc `setting_change`,
`complaint_response`; `libs/dotnet/Gddd.Outbox` và `services-go/blockchain` thêm hai giá trị `ledger_record_type`;
`notification-service` dùng hai chủ đề mới và ghi ghim theo phiên bản; `platform-infra` thêm hai bảng vào
`table.include.list` của Debezium. `specs/kiem-thu-rang-buoc.sql` T72 kiểm phần mới (8 lệnh bị chặn, tổng 213).

## Thay đổi ở T4.C3 (hợp đồng nhỏ trước V4; từ báo cáo T4.16, T4.11)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt.

| Tệp | Nội dung |
|---|---|
| `transaction/migrations/V013__complaint_code_counter_seed.sql` | Đặt `business_code_sequence.last_value` của `code_kind = 'complaint'` từng năm bằng số thứ tự lớn nhất đã cấp trong năm đó, đọc từ `complaint.complaint_code` và `complaint.receipt_no` (năm lấy từ chính mã). Lần cấp đầu sau khi chuyển sang bộ đếm (T4.16, `QT-K9`) không trùng mã cũ. Idempotent: `ON CONFLICT ... GREATEST`, không lùi bộ đếm. |
| `notification/migrations/V007__news_pin_follows_version.sql` | Hàm `guard_news_article_pin`, trigger `trg_na_pin_follows_version_ins`, `trg_na_pin_follows_version_upd`: tin `published` thì `news_article.is_pinned` bằng `news_article_version.is_pinned` của `published_version_no`; tin `draft`, `withdrawn` thì `is_pinned = false`. Hàm `guard_news_version_pin_frozen`, trigger `trg_nav_pin_frozen`: phiên bản đã rời nháp không đổi `is_pinned`. Dòng có sẵn được chuẩn hoá trước khi tạo trigger (`docs/04` `QT-NW13`). |

Tương thích với mã đã hợp nhất: `notification-service` (T4.11 sau T4.C2) đã cập nhật phiên bản trước rồi mới cập nhật
tin, tạo tin với `is_pinned = false`, thu hồi đặt `false`, nên không lỗi. `transaction-service` không phải sửa mã.
`specs/kiem-thu-rang-buoc.sql` T73 kiểm phần mới.

## Thay đổi ở T4.C4 (hợp đồng sau V4 lần 1)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt.

| Tệp | Nội dung |
|---|---|
| `transaction/migrations/V014__history_write_seq.sql` | Cột `seq bigint GENERATED ALWAYS AS IDENTITY` (`NOT NULL`, `UNIQUE`: `uq_csh_seq`, `uq_ssh_seq`, `uq_ca_seq`, `uq_cr_seq`) trên `case_state_history`, `system_setting_history`, `case_assignment`, `complaint_response`; chỉ mục `idx_csh_case_seq`, `idx_ssh_key_seq`, `idx_ca_case_role_seq`, `idx_cr_complaint_seq`. Dòng có sẵn đánh số theo mốc giờ cũ, `id` làm khoá phụ (tạm tắt trigger chỉ-INSERT, trigger `updated_at` và `FORCE ROW LEVEL SECURITY` trong giao dịch của migration, bật lại ngay). Quy tắc "mới nhất theo `seq`" ở `docs/03` mục 2.8. |

Tương thích với mã đã hợp nhất: cột do CSDL cấp, `INSERT` không gửi `seq` vẫn chạy; `svc_transaction` không cần quyền
trên chuỗi định danh (kiểm ở T74). Việc của `transaction-service`: thay mọi `OrderByDescending(OccurredAt | CreatedAt |
AssignedAt | RespondedAt)` dùng để chọn dòng mới nhất bằng `seq`; khai `seq` là cột CSDL sinh trong ánh xạ ORM; khoá
dòng cha (`transaction_case`, `system_setting`, `complaint`) trước khi ghi dòng lịch sử. `specs/kiem-thu-rang-buoc.sql`
T74 kiểm phần mới.

## Thay đổi ở T4.C6 (hợp đồng sau V4 lần 2; G-03)

Mọi thay đổi dưới đây là đề xuất của tài liệu, không phải bản chốt.

| Tệp | Nội dung |
|---|---|
| `transaction/migrations/V015__two_level_threshold_unset.sql` | Bỏ giá trị khởi tạo `10000000000` của `two_level_approval_vnd` (G-03, NB-04, docs/10 mục 10.8.4): nếu giá trị đang đúng bằng mặc định cũ thì đặt thành JSON `null` (chưa đặt) và ghi một dòng `system_setting_history` (`change_kind = 'applied'`, `changed_by_label = 'migration'`); bản triển khai đã đặt ngưỡng khác thì giữ nguyên. `chk_setting_value_matches_type` cho phép JSON `null` đúng một khoá `two_level_approval_vnd` (cột `value` vẫn `NOT NULL`); khoá khác vẫn phải khớp `value_type`. Giữ dòng để `PUT /admin/settings/two_level_approval_vnd` vẫn đặt được ngưỡng; khi còn `null`, duyệt hồ sơ trả `503 INTEGRATION_NOT_CONNECTED` (T4.31). |

Tương thích với mã đã hợp nhất: `transaction-service` đã đọc `two_level_approval_vnd` dạng nullable từ T4.31 (thiếu hoặc sai dạng thì `503 INTEGRATION_NOT_CONNECTED`, cảnh báo lúc khởi động); `PUT /admin/settings/two_level_approval_vnd` đổi được JSON `null` thành số nguyên dương. Giá trị ngưỡng là cấu hình của bản triển khai (docs/10 mục 10.8.1 điểm 5), không có mặc định trong mã hay lược đồ. `specs/kiem-thu-rang-buoc.sql` T75 kiểm phần mới (tổng 220 dòng `ERROR`).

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
  hoặc gỡ ràng buộc; giải bằng tài khoản CSDL riêng từng service, việc mở trước V2.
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
| `common` | không service nào; nền dùng chung, không có bảng | `common/migrations/V001__init.sql` |
| `identity` | `identity-service` | `identity/migrations/V001__init.sql` |
| `land_parcel` | `land-parcel-service` (và sáu bảng của `integration-gateway`, xem dưới) | `land_parcel/migrations/V001__init.sql`, `V002__parcel.sql` |
| `pricing` | `pricing-service` | `pricing/migrations/V001__init.sql` |
| `shared` | vùng dùng chung `transaction-service` + `land-parcel-service` | `shared/migrations/V001__init.sql` |
| `transaction` | `transaction-service` | `transaction/migrations/V001__init.sql` |
| `document` | `document-service` | `document/migrations/V001__init.sql` |
| `blockchain` | `blockchain-service` | `blockchain/migrations/V001__init.sql` |
| `notification` | `notification-service` | `notification/migrations/V001__init.sql` |
| `reporting` | `reporting-service` | `reporting/migrations/V001__init.sql` |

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

Bản Technical Design không cho `integration-gateway` schema riêng trong tám schema. Sáu bảng của nó
(`integration_endpoint`, `sync_job`, `sync_error_queue`, `integration_verbose_window`,
`integration_call_log` kèm phân vùng) đặt ở schema `land_parcel`, vì phần lớn lỗi đồng bộ là lỗi iLIS
trên thửa đất và màn hình chất lượng dữ liệu của `land-parcel-service` đọc hàng đợi lỗi. Tài khoản của
`integration-gateway` chỉ được quyền trên sáu bảng đó và hộp thư ra riêng `integration_outbox_event`
(thêm ở T0.7), cấp theo bảng. Khoá ngoại giữa sáu bảng này với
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
common V001 → identity V001 → land_parcel V001 → pricing V001 → shared V001
            → land_parcel V002 → transaction V001 → document V001 → blockchain V001
            → notification V001 → reporting V001
```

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

## Chưa làm trong T0.3

- Tài khoản cơ sở dữ liệu và `GRANT` riêng cho từng service (`ADR-001` hệ quả 1). Lược đồ đã tách
  sẵn để cấp quyền theo schema; việc tạo tài khoản thuộc hạ tầng.

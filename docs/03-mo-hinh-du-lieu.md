# Chương 03 — Mô hình dữ liệu

Chương này trả lời câu hỏi: hệ thống lưu những gì, mỗi trường nghĩa là gì, dữ liệu nào là bản sao đọc từ hệ thống khác và dữ liệu nào do sàn sở hữu. Người đọc cần: kỹ sư viết mã, người thiết kế tích hợp, và cán bộ nghiệp vụ kiểm tra tính đúng đắn của mô hình.

**Nguồn chuẩn của lược đồ và mọi enum là các migration trong `../db/<schema>/migrations/`** (mỗi service một schema, `../db/README.md`). `../specs/schema.sql` là bản gộp sinh tự động bằng `../db/gop-schema.sh`, chỉ để đọc một chỗ và để hai script đối chiếu; không sửa tay. Chương này và `db/` phải khớp; khi lệch thì `db/` đúng và chương này phải sửa. Đường dẫn và tham số API nằm ở [đặc tả API](04-api.md). Quyết định kiến trúc liên quan nằm ở [kiến trúc hệ thống](02-kien-truc.md).

Cột **Nguồn** trong từ điển dữ liệu có đúng ba giá trị:

| Giá trị | Nghĩa |
|---|---|
| `sàn` | Sàn sở hữu, sàn ghi, sàn chịu trách nhiệm về tính đúng. |
| `iLIS` | Bản sao đọc từ VNPT iLIS. Chỉ đọc trong sàn. Sàn không ghi về iLIS. Sửa sai phải sửa trên iLIS. |
| `VNeID` | Lấy từ VNeID và Cơ sở dữ liệu quốc gia về dân cư. Chỉ đọc. Sai thì công dân sửa trên ứng dụng VNeID. |

Ngoài ra có `thuế`, `kho bạc`, `công chứng`, `toà án`, `quy hoạch` cho các trường lấy từ hệ thống tương ứng.

---

## 1. Sơ đồ thực thể

### 1.1 Nhóm thửa đất, Giấy chứng nhận, ngăn chặn

```mermaid
erDiagram
  admin_unit ||--o{ admin_unit_mapping : "ánh xạ cũ sang mới"
  admin_unit ||--o{ land_parcel : "nơi có đất"
  admin_unit ||--o{ registry_branch_coverage : "địa bàn phụ trách"
  registry_branch ||--o{ registry_branch_coverage : "phụ trách"
  land_type ||--o{ land_parcel : "loại đất"
  land_parcel ||--|| parcel_geometry : "hình học"
  land_parcel ||--o{ certificate : "Giấy chứng nhận"
  land_parcel ||--o{ parcel_owner : "chủ sử dụng"
  land_parcel ||--o{ parcel_restriction : "ngăn chặn, hạn chế"
  land_parcel ||--o{ transaction_case : "hồ sơ giao dịch"
  land_price_zone ||--o{ land_price_table : "giá theo vùng"
  land_type ||--o{ land_price_table : "giá theo loại đất"
  land_type ||--o{ k_coefficient : "hệ số K"
```

### 1.2 Nhóm người dùng, vai trò, uỷ quyền

```mermaid
erDiagram
  citizen ||--o{ consent : "đồng ý xử lý dữ liệu"
  citizen ||--o{ delegation : "uỷ quyền cho"
  citizen ||--o{ parcel_owner : "đứng tên"
  citizen ||--o{ case_party : "là một bên"
  citizen ||--o{ saved_listing : "tin đã lưu"
  organization ||--o{ case_party : "là một bên"
  organization ||--o{ citizen : "người đại diện"
  officer ||--o{ officer_role : "được gán"
  role ||--o{ officer_role : "gán cho"
  role ||--o{ role_permission : "có quyền"
  permission ||--o{ role_permission : "thuộc"
  officer ||--o{ officer_data_scope : "phạm vi dữ liệu"
  admin_unit ||--o{ officer_data_scope : "giới hạn theo"
  registry_branch ||--o{ officer : "thuộc đơn vị"
  officer ||--o{ case_assignment : "được phân công"
  officer ||--o{ officer_second_factor : "yếu tố thứ hai"
  officer ||--o{ officer_session : "phiên làm việc"
  officer ||--o{ officer_assigned_case_type : "hình thức được giao"
  officer ||--o{ admin_ip_allowlist : "khai dải IP"
  admin_ip_allowlist ||--o{ admin_ip_allowlist_history : "lịch sử thay đổi"
```

### 1.3 Nhóm hồ sơ giao dịch

```mermaid
erDiagram
  transaction_case ||--o{ case_party : "các bên"
  transaction_case ||--o{ case_document : "giấy tờ"
  transaction_case ||--o{ case_state_history : "lịch sử trạng thái"
  transaction_case ||--o{ case_assignment : "phân công"
  transaction_case ||--o{ verification_check : "4 điều kiện Điều 55"
  transaction_case ||--o{ supplement_request : "yêu cầu bổ sung"
  transaction_case ||--o{ case_risk_flag : "cờ rủi ro"
  transaction_case ||--o| case_mortgage_detail : "điều khoản thế chấp"
  transaction_case ||--o| case_lease_detail : "điều khoản cho thuê"
  transaction_case ||--o| case_inheritance_detail : "căn cứ thừa kế"
  case_party ||--o| case_mortgage_detail : "bên nhận thế chấp"
  case_party ||--o| case_lease_detail : "bên thuê"
  case_party ||--o| case_inheritance_detail : "người để lại di sản"
  transaction_case ||--o| listing : "tin rao bán"
  transaction_case ||--o{ fee_item : "khoản phải nộp"
  transaction_case ||--o| escrow_deposit : "tiền đặt cọc"
  transaction_case ||--o{ complaint : "phản ánh liên quan"
  document_type ||--o{ case_document : "loại giấy tờ"
  reject_reason ||--o{ case_state_history : "lý do từ chối"
  supplement_request ||--o{ case_document : "nộp bổ sung"
```

### 1.4 Nhóm tài chính

```mermaid
erDiagram
  transaction_case ||--o{ fee_item : "nghĩa vụ tài chính"
  payment_order ||--o{ fee_item : "gom khoản"
  payment_order ||--o{ payment_transaction : "lần nộp"
  payment_transaction ||--o| treasury_reconciliation : "đối soát"
  transaction_case ||--o| escrow_deposit : "cọc"
  escrow_deposit ||--o{ escrow_movement : "biến động"
  escrow_movement ||--o| treasury_reconciliation : "đối soát"
```

### 1.5 Nhóm hệ thống

```mermaid
erDiagram
  audit_log ||--o| blockchain_anchor : "thuộc lô ghi mốc (chỉ immediate)"
  transaction_hash_chain ||--o{ anchor_record_link : "lá của lô ghi mốc"
  blockchain_anchor ||--o{ anchor_record_link : "gồm các bản ghi"
  integration_endpoint ||--o{ sync_job : "chạy job"
  sync_job ||--o{ sync_error_queue : "sinh lỗi"
  land_parcel ||--o{ sync_error_queue : "liên quan thửa"
  system_setting ||--o{ system_setting_history : "lịch sử thay đổi"
  citizen ||--o{ notification : "nhận"
  officer ||--o{ notification : "nhận"
  officer ||--o{ report_export_request : "yêu cầu kết xuất"
  integration_endpoint ||--o{ integration_verbose_window : "cửa sổ gỡ lỗi"
  integration_endpoint ||--o{ integration_call_log : "nhật ký gọi"
  citizen ||--o{ data_subject_request : "gửi yêu cầu"
  data_subject_request ||--o{ data_subject_request_action : "các lần xử lý"
  officer ||--o{ data_subject_request : "được phân công xử lý"
  retention_policy ||--o{ retention_due_item : "sinh mục đến hạn"
  retention_policy ||--o{ personal_data_field_catalog : "thời hạn áp cho trường"
  document_template ||--o{ document_template_version : "phiên bản"
  news_article ||--o{ news_article_version : "phiên bản"
  document_template ||--o{ content_publication_log : "nhật ký phát hành"
  news_article ||--o{ content_publication_log : "nhật ký phát hành"
  periodic_report_schedule ||--o{ periodic_report : "kỳ báo cáo"
  document_template ||--o{ periodic_report_schedule : "biểu mẫu của kỳ"
  sync_error_queue }o--|| data_quality_threshold : "vượt ngưỡng"
```

---

## 2. Quy ước chung

### 2.1 Khoá chính

| Loại bảng | Khoá chính | Lý do |
|---|---|---|
| Bảng nghiệp vụ | `id uuid` sinh theo **UUID v7** ở tầng ứng dụng | Sinh được không tập trung (API, job đồng bộ, nhập tay đều sinh được), tăng dần theo thời gian nên chỉ mục B-tree không phân mảnh, không làm lộ khối lượng nghiệp vụ qua đường dẫn công khai. Xem `ADR-012` trong [kiến trúc](02-kien-truc.md). |
| Bảng danh mục có mã tự nhiên ổn định | `code text` | `admin_unit.code`, `land_type.code`, `document_type.code`, `reject_reason.code`, `permission.code`. Mã này xuất hiện trong văn bản pháp lý và trong cấu hình, dùng trực tiếp làm khoá giúp đọc dữ liệu không cần join. |
| Bảng nối | Khoá chính kép | `role_permission(role_code, permission_code)`, `registry_branch_coverage(branch_id, admin_unit_code)`. |

Mặc định dự phòng trong DDL là `gen_random_uuid()` (pgcrypto) cho trường hợp bản ghi do job nền hoặc câu SQL thủ công tạo. Mã nghiệp vụ mà người đọc (`case_code`, `order_code`, `complaint_code`) luôn là cột riêng có `UNIQUE`, không phải khoá chính.

### 2.2 Cách đánh mã hồ sơ

Mã hồ sơ giao dịch `transaction_case.case_code` có dạng `CT-NK-025-148`:

| Nhóm | Ví dụ | Nghĩa | Độ dài |
|---|---|---|---|
| 1 | `CT` | Tiền tố địa bàn triển khai, lấy từ `system_setting.case_code_province_prefix`. Bản Cần Thơ là `CT`. **Không viết cứng trong mã nguồn**: khi nhân bản sang tỉnh khác, đổi khoá cấu hình là đủ | 2 chữ cái |
| 2 | `NK` | `admin_unit.short_code` — mã viết tắt của phường, xã nơi có đất | 2 chữ cái |
| 3 | `025` | Số tờ bản đồ địa chính của thửa đất, đệm 0 bên trái | 3 chữ số |
| 4 | `148` | Số thứ tự hồ sơ, tăng dần theo từng tổ hợp (phường xã, tờ bản đồ) | 3 chữ số, tràn thì lên 4 |

Mã sinh ở tầng ứng dụng bằng hàm `generateCaseCode()`, lấy số thứ tự từ bảng chuỗi riêng `case_code_sequence(admin_unit_code, map_sheet_no, next_value)` cập nhật bằng `UPDATE ... RETURNING` trong cùng giao dịch, để không nhảy số khi rollback. `case_code` có ràng buộc `UNIQUE` và `CHECK` theo biểu thức chính quy `^[A-Z]{2}-[A-Z]{2}-\d{3}-\d{3,4}$`. Biểu thức chỉ kiểm hình dạng, không khoá cứng tiền tố `CT`, vì khả năng nhân bản sang tỉnh khác là yêu cầu hợp đồng; tiền tố đúng của bản triển khai do tầng ứng dụng kiểm theo `system_setting.case_code_province_prefix`.

**Nhóm thứ 3 lấy từ số tờ bản đồ như thế nào** — đề xuất của tài liệu (task T2.C10, từ báo cáo V2 ghi nhận G3, thay `CẦN CHỐT: T2.6-MAP-SHEET-FORMAT`), không phải bản chốt. `land_parcel.map_sheet_no` là dữ liệu của iLIS, giữ nguyên văn, sàn không ràng buộc dạng (ràng buộc 3). Khi sinh mã: bỏ khoảng trắng hai đầu; phần còn lại phải **chỉ gồm chữ số** và có giá trị **1–999** (số 0 đứng đầu được, ví dụ `08`, `025`); nhóm thứ 3 là giá trị đó đệm 0 bên trái thành 3 chữ số. Số tờ có chữ, hậu tố hoặc lớn hơn 999 (ví dụ `42a`, `GL01`, `1024`) thì **không sinh mã**, trả `422 PARCEL_NOT_TRADABLE` theo [API](04-api.md) `QT-C4a`; cách đánh mã cho các dạng này: `CC-190`. Bộ đếm `case_code_sequence` khoá theo nhóm thứ 3 **đã chuẩn hoá**, không theo nguyên văn (mục 6.10), để `25` và `025` dùng chung một dãy số. Phường, xã của thửa phải có `admin_unit.short_code` (mục 3.1); thiếu thì cũng trả `QT-C4a`.

`[CẦN CHỐT]` Trên các màn hình đã thiết kế, nhóm thứ 3 không nhất quán: `CT-NK-025-148` khớp số tờ bản đồ 25 ở màn hình Chi tiết thửa đất nhưng không khớp số tờ bản đồ 42 ở màn hình Chi tiết hồ sơ. Cần chốt: nhóm thứ 3 là **số tờ bản đồ** hay **mã chi nhánh Văn phòng Đăng ký đất đai (khu vực I–XXVIII)**? Nếu là mã chi nhánh thì phải đổi `CHECK` và cách sinh. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ.

`[CẦN CHỐT]` Mã hồ sơ có cần chứa năm không? Hiện không có, nên số thứ tự phải không đặt lại hằng năm. Nếu tỉnh yêu cầu đặt lại theo năm thì mã phải thêm nhóm năm, nếu không sẽ trùng. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ.

Các mã nghiệp vụ khác:

| Bảng | Cột | Dạng | Ví dụ |
|---|---|---|---|
| `complaint` | `complaint_code` | `<PA\|KN\|TC>-<năm>-<số thứ tự 5 chữ số>` | `PA-2026-00847`, `KN-2026-00112` |
| `payment_order` | `order_code` | `DN-<năm>-<số thứ tự 6 chữ số>` | `DN-2026-004871` |
| `payment_transaction` | `receipt_no` | `BL-<năm>-<số thứ tự 5 chữ số>` do bên thu cấp; chuyển khoản, nộp quầy tạm dùng mã giao dịch Kho bạc (mục 8.3, `CC-221`) | `BL-2026-04871`, `KBGL0000000002` |
| `report_export_request` | `export_code` | `BC-T<tháng>-<năm>` hoặc `BC-<năm>-<số thứ tự>` | `BC-T12-2026` |

### 2.3 Thời gian

- Mọi cột thời gian dùng `timestamptz` (có múi giờ), lưu ở UTC, hiển thị theo `Asia/Ho_Chi_Minh`.
- Cột ngày thuần (ngày cấp Giấy chứng nhận, ngày hiệu lực văn bản) dùng `date`, không có giờ.
- Tên cột: `*_at` cho thời điểm (`submitted_at`), `*_date` cho ngày thuần (`issued_date`), `*_from`/`*_to` cho khoảng hiệu lực (`valid_from`, `valid_to`).
- Mọi bảng nghiệp vụ có `created_at timestamptz NOT NULL DEFAULT now()` và `updated_at timestamptz NOT NULL DEFAULT now()`, `updated_at` do trigger `trg_set_updated_at` cập nhật.
- Thời hạn theo **ngày làm việc** (SLA bước 2, 3, 4, 7) được tính bằng lịch ngày làm việc lưu trong `system_setting` khoá `working_calendar`, không tính bằng cách cộng ngày thường.

### 2.4 Xoá dữ liệu

| Nhóm bảng | Chính sách | Lý do |
|---|---|---|
| `transaction_case`, `case_*`, `verification_check`, `fee_item`, `payment_*`, `escrow_*`, `complaint*`, `audit_log`, `transaction_hash_chain`, `blockchain_anchor`, `anchor_record_link` | **Không xoá, không soft delete**. Vòng đời kết thúc bằng trạng thái (`cancelled`, `rejected`, `closed`). | Tài liệu lưu trữ nhà nước. Yêu cầu xoá dữ liệu cá nhân theo Nghị định 13/2023/NĐ-CP không áp dụng với hồ sơ đã nộp. |
| `listing`, `listing_media`, `saved_listing`, `notification` | **Soft delete** bằng `deleted_at timestamptz NULL`, mọi truy vấn thêm `deleted_at IS NULL`. | Gỡ tin không được làm mất dấu, nhưng không phải tài liệu lưu trữ. |
| `land_parcel`, `certificate`, `parcel_owner`, `parcel_restriction` | **Không xoá**. Bản ghi hết hiệu lực đánh dấu bằng `valid_to` hoặc `status`. Bản ghi iLIS không còn thì đặt `sync_status = not_found`, không xoá. | Phải tra được lịch sử thửa đất, kể cả bản ghi đã bị iLIS thay đổi. |
| `admin_unit`, `land_price_table`, `k_coefficient`, `system_setting` | **Không xoá**. Phiên bản hoá bằng `valid_from`, `valid_to`. | Phải tra được địa chỉ cũ trên Giấy chứng nhận cấp trước 01/7/2025 và bảng giá của kỳ trước. |
| `parcel_open_case` (task T4.C0, đề xuất) | **Xoá cứng** khi hồ sơ kết thúc. Không có `version`, không `UPDATE`. | Là bản chiếu suy ra từ `transaction_case`, không phải dữ liệu nghiệp vụ; lịch sử hồ sơ nằm ở `transaction_case`, `case_state_history`. |
| `citizen`, `organization`, `officer` | **Không xoá**. Khoá tài khoản bằng `account_status`. Rút lại đồng ý ghi vào `consent`, không xoá bản ghi người dùng. | Cần cho truy vết nhật ký kiểm toán. |

### 2.5 Khoá lạc quan (optimistic lock) và phiên bản

- Mọi bảng nghiệp vụ có cột `version integer NOT NULL DEFAULT 1`.
- Mọi lệnh `UPDATE` từ giao diện có dạng `UPDATE ... SET ..., version = version + 1 WHERE id = $1 AND version = $2`. Nếu `rowCount = 0` thì API trả lỗi `CONFLICT_STALE_VERSION` (HTTP 409), client phải tải lại.
- API trả `version` trong mọi phản hồi chi tiết; client gửi lại trong thân yêu cầu `PATCH`/`PUT`.
- Chuyển trạng thái hồ sơ luôn đi qua `CaseStateMachine.transition()` và dùng `SELECT ... FOR UPDATE` trên `transaction_case` để tuần tự hoá, vì ở đây xung đột không được phép giải quyết bằng "ghi sau thắng".
- `case_document` có `version_no integer` là **phiên bản tài liệu nghiệp vụ** (v1, v2 như hiển thị trên màn hình Chi tiết hồ sơ), khác với `version` khoá lạc quan. Hai cột tồn tại song song, không gộp.

### 2.6 Dữ liệu cá nhân cần mã hoá

Theo `ADR-011`. Mỗi trường cá nhân cần tra cứu được lưu thành ba cột:

| Hậu tố cột | Kiểu | Nội dung | Có chỉ mục |
|---|---|---|---|
| `_enc` | `bytea` | `pgp_sym_encrypt(giá_trị, :key)`. Khoá nằm ngoài cơ sở dữ liệu. | Không |
| `_hash` | `bytea` | `digest(giá_trị \|\| :pepper, 'sha256')`. Dùng để so khớp bằng `=` và để join. | Có |
| `_masked` | `text` | Dạng che một phần để hiển thị danh sách mà không cần giải mã, ví dụ `0920•••••417`, `0939•••321`. | Không |

Áp dụng cho: `citizen.national_id`, `citizen.phone`, `citizen.email`, `organization.tax_code`, `case_party.national_id`, `parcel_owner.national_id`, `complaint.reporter_phone`.

Không mã hoá: họ tên (cần tìm kiếm và hiển thị trong hồ sơ, đã có bộ lọc phạm vi dữ liệu bảo vệ), địa chỉ cấp phường xã (là mã đơn vị hành chính, không phải địa chỉ chi tiết).

Không lưu: ảnh Căn cước, dữ liệu sinh trắc, số tài khoản ngân hàng của công dân.

Danh mục đầy đủ từng trường dữ liệu cá nhân kèm mục đích xử lý, cơ sở pháp lý, cách lưu và cách che nằm trong bảng `personal_data_field_catalog` ở mục 10.13. Bảng đó là nguồn cho màn hình "Dữ liệu của tôi" ở cổng công dân, nên quy ước ba cột ở đây và danh mục ở đó phải khớp nhau: thêm một trường dữ liệu cá nhân mà không thêm dòng danh mục là một trường công dân không biết hệ thống đang lưu.

`[CẦN CHỐT]` Hệ quản lý khoá mã hoá: tỉnh có HSM hoặc dịch vụ quản lý khoá sẵn có không, hay dùng khoá nạp từ biến môi trường do đơn vị vận hành giữ? Ai trả lời: đơn vị quản trị hạ tầng của Sở Nông nghiệp và Môi trường.

### 2.7 Tài khoản cơ sở dữ liệu và chính sách hàng

Thêm ở task T1.C1. Nguồn chuẩn: `db/common/migrations/V002__roles.sql` và tệp `V<n>__access.sql` của từng schema; ma trận quyền đầy đủ ở `../db/README.md` mục "Tài khoản cơ sở dữ liệu". Việc mỗi service một tài khoản, chỉ quyền trên schema của mình, là **theo bản chốt** (`ADR-001` hệ quả 1 ở [kiến trúc](02-kien-truc.md), D-03 ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2). Tên vai trò, tên biến phiên, danh sách bảng bật chính sách hàng và cột của hai view công khai dưới đây là **đề xuất của tài liệu**.

- **Chủ sở hữu tách khỏi tài khoản ứng dụng.** Mọi schema, bảng, hàm thuộc vai trò không đăng nhập `gddd_owner`. Chín tài khoản ứng dụng (`svc_identity`, `svc_land_parcel`, `svc_transaction`, `svc_pricing`, `svc_blockchain`, `svc_notification`, `svc_reporting`, `svc_document`, `svc_integration_gateway`) không là chủ bảng nào, không là siêu người dùng, không `BYPASSRLS`, nên không `ALTER TABLE`, không gỡ trigger hay ràng buộc, không tắt chính sách hàng, không đặt `session_replication_role`. Đây là lời giải cho giới hạn "chủ bảng bỏ qua được trigger" đã ghi ở mục 10.6.
- **Quyền tối thiểu.** `SELECT`, `INSERT`, `UPDATE` trên bảng của schema mình; bảng bất biến (trigger `forbid_update_delete`) chỉ `SELECT`, `INSERT`; `DELETE` chỉ ở năm bảng nghiệp vụ cần; không `TRUNCATE` ở đâu. Không đọc chéo schema, trừ vùng `shared` cho `svc_transaction` và `svc_land_parcel` (`ADR-001` hệ quả 2).
- **Chính sách hàng** (`ENABLE` và `FORCE ROW LEVEL SECURITY`) trên 34 bảng (đếm trên cơ sở dữ liệu nạp thật ở task T4.C1; bản trước ghi 28 vì không đếm bốn bảng thêm sau T2.C3): `shared.land_parcel`, `shared.transaction_case`; `certificate`, `parcel_owner`, `parcel_restriction`, `sync_error_queue` (thêm ở task T2.C2), `parcel_open_case` (task T4.C0); `case_document`, `officer_signature_verification` (task T2.C8), `signer_certificate_binding`, `signing_request` (task T2.C11), `retention_due_item`, `retention_legal_hold` (task T4.C1); và 21 bảng nội dung hồ sơ, tài chính, khiếu nại, tin rao bán của schema `transaction` (gồm `supplementary_check`, thêm ở task T2.C3). Tổng 52 chính sách. Bảng con thừa hưởng phạm vi của `transaction_case` hoặc `land_parcel` qua câu con `EXISTS`. Chính sách đọc sáu biến phiên `app.*` do service đặt mỗi giao dịch; thiếu biến thì không thấy dòng nào; vai trò `system_admin` không thấy dòng nội dung hồ sơ nào. Chi tiết ở [phân quyền](06-phan-quyen.md) mục 3.3.
- **Hàm kiểm ràng buộc liên dòng chạy bằng quyền riêng.** `check_case_type_compatibility`, `check_case_submit_requirements`, `check_lease_within_parcel_term`, `check_heir_share_total` là `SECURITY DEFINER`, chủ là `gddd_integrity` (`BYPASSRLS`, không đăng nhập, chỉ `SELECT` đúng bảng hàm đọc). Lý do: ma trận tương thích phải thấy mọi hồ sơ mở trên cùng thửa, kể cả hồ sơ ngoài phạm vi của phiên đang ghi; nếu chịu chính sách hàng thì câu đọc rỗng và ma trận bị lách (phép thử T35).
- **Đường công khai.** Bốn view chỉ gồm cột công khai, đọc dưới vai trò `gddd_public_read` (chỉ có quyền trên bốn view): `shared.public_land_parcel`, `transaction.public_listing` (T1.C1), `land_parcel.public_parcel_geometry` (hình học `parcel_id`, `geom`, `centroid` của đúng các thửa view thứ nhất cho thấy) và `land_parcel.public_admin_unit` (ranh giới phường, xã mọi phiên bản kèm `valid_from`, `valid_to`) (T1.C5, cho `pg_tileserv` theo `ADR-010`). Lọc hình học thửa theo khung dùng hàm `land_parcel.public_parcel_geometry_in_bbox(bbox)` (T1.C8, đề xuất của tài liệu): `SECURITY DEFINER`, trả đúng ba cột và đúng các dòng của `public_parcel_geometry`, chỉ `gddd_public_read` được gọi. Lý do: `public_parcel_geometry` tự lọc dòng bằng JOIN trên bảng không có chính sách hàng nên phải giữ `security_barrier`, mà barrier chặn đẩy `geom && <khung>` (toán tử không leakproof) vào view, mất chỉ mục GiST; hàm đặt điều kiện khung bên trong nên dùng `idx_parcel_geom`. Hai view không tự lọc dòng (`public_admin_unit`: không WHERE, bảng nền không có chính sách hàng; `shared.public_land_parcel`: không WHERE, dòng do chính sách hàng của `shared.land_parcel` lọc) bỏ `security_barrier` để dùng chỉ mục trực tiếp. Luật: view công khai tự lọc dòng bằng WHERE hoặc JOIN phải giữ `security_barrier`. Phân tích và phép thử: `db/README.md` mục "Thay đổi ở T1.C8", `specs/kiem-thu-rang-buoc.sql` T41. Task T2.C1 thêm cột `planning_affected_area_m2` vào cuối `shared.public_land_parcel` (đề xuất của tài liệu: cùng loại thông tin quy hoạch với `planning_status` đã công khai; vẫn thuộc `T1.C1-PUBLIC-COLUMNS`).
- **Không ai có quyền `TEMP`** (task T2.C1, `QD-TEMP-01`: đề xuất của task T1.C8, người điều hành dự án đồng ý ngày 12/12/2026, không phải quyết định của chủ đầu tư). `db/common/migrations/V004__temp_privilege.sql` thu `TEMPORARY` của `PUBLIC` trên cơ sở dữ liệu hiện tại và không cấp lại cho tài khoản nào, vì không mã nguồn nào dùng bảng tạm. Tài khoản ứng dụng, kể cả sau `SET ROLE gddd_public_read`, không tạo được bảng tạm hay hàm `pg_temp` (phép thử T42). Việc này bớt một đường tạo hàm rò rỉ, không thay `security_barrier`.
- **Tài khoản CDC.** Vai trò `gddd_cdc` (T1.C5): `REPLICATION`, `BYPASSRLS` vì câu đọc của lần chụp đầu chịu chính sách hàng, chỉ `SELECT` đúng các bảng trong publication `gddd_cdc_publication`, không quyền ghi. Danh sách bảng còn `CẦN CHỐT` (`CC-125`); chi tiết ở `../db/README.md`. `[CẦN CHỐT]` danh sách cột công khai, mã `T1.C1-PUBLIC-COLUMNS`. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

### 2.8 Thứ tự ghi của bảng lịch sử

Đề xuất của tài liệu (task T4.C4, từ T4.23, T4.24; `../db/transaction/migrations/V014__history_write_seq.sql`). Mốc giờ treo tường (`occurred_at`, `created_at`, `assigned_at`, `responded_at`) không dùng được làm thứ tự ghi: đồng hồ máy chủ có thể bước lùi khi đồng bộ giờ, nên dòng ghi sau mang mốc sớm hơn dòng ghi trước. Bốn bảng có suy luận "dòng mới nhất" có thêm cột `seq bigint GENERATED ALWAYS AS IDENTITY` (`NOT NULL`, `UNIQUE`) do cơ sở dữ liệu cấp:

| Bảng | "Mới nhất" dùng cho | Khoá nhóm | Chỉ mục |
|---|---|---|---|
| `case_state_history` | Trạng thái và thao tác gần nhất của hồ sơ, mốc quyết định | `case_id` | `idx_csh_case_seq (case_id, seq DESC)` |
| `system_setting_history` | Giá trị gần nhất, đề nghị đang chờ của một khoá (`QT-S6`) | `setting_key` | `idx_ssh_key_seq (setting_key, seq DESC)` |
| `case_assignment` | Phân công gần nhất của một vai trò trên hồ sơ | `case_id`, `role_code` | `idx_ca_case_role_seq (case_id, role_code, seq DESC)` |
| `complaint_response` | Văn bản trả lời sau cùng của phản ánh, khiếu nại | `complaint_id` | `idx_cr_complaint_seq (complaint_id, seq DESC)` |

Quy tắc:

1. **"Mới nhất" của một khoá nhóm là dòng có `seq` lớn nhất.** Không sắp xếp theo mốc giờ để suy ra dòng mới nhất, kể cả khi cộng `id` làm khoá phụ. Mốc giờ chỉ để hiển thị và lọc theo khoảng thời gian.
2. `seq` cấp lúc `INSERT`, không lúc `COMMIT`. Để thứ tự `seq` trong một khoá nhóm trùng thứ tự commit, service phải tuần tự hoá việc ghi theo dòng cha trước khi `INSERT`: `SELECT ... FOR UPDATE` trên `transaction_case` (đã có, mục 2.5), trên `system_setting` theo `key`, trên `complaint` theo `id`. Giữa các khoá nhóm khác nhau `seq` không phản ánh thứ tự commit; không dùng `seq` làm con trỏ đọc tăng dần toàn bảng (đọc gia tăng toàn bảng dùng outbox, `ADR-003`).
3. Ứng dụng **không gửi** giá trị `seq` (`GENERATED ALWAYS`; `INSERT` kèm `seq` bị từ chối). Ánh xạ ORM khai cột do cơ sở dữ liệu sinh.
4. Dòng có trước V014 được đánh `seq` theo thứ tự mốc giờ cũ, `id` làm khoá phụ.
5. Mốc giờ vẫn giữ quy ước của T4.23, T4.24 (mốc dòng mới không trước mốc dòng mới nhất cùng khoá) để giao diện không hiện thời gian đi lùi; đó là việc hiển thị, không phải khoá thứ tự.

Khoá cấp dữ liệu khác có suy luận "mới nhất" chưa đổi trong task này: `land_parcel.parcel_open_case` (`held_at`, mục 4) và `case_document` (đã có `version_no`).

---

## 3. Nhóm danh mục

### 3.1 `admin_unit` — Đơn vị hành chính, lưu theo phiên bản

Bảng này là nền của toàn hệ thống. Từ 01/7/2025, theo Nghị quyết 1668/NQ-UBTVQH15, Cần Thơ hợp nhất với Hậu Giang và Sóc Trăng, **bỏ cấp trung gian giữa thành phố và phường xã**, còn 103 đơn vị hành chính cấp xã gồm 31 phường và 72 xã. Giấy chứng nhận cấp trước 01/7/2025 vẫn ghi địa chỉ theo đơn vị hành chính cũ, nên bảng phải lưu cả phiên bản cũ.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Mã đơn vị hành chính theo danh mục của Tổng cục Thống kê. Khoá chính. |
| `name` | `text` | có | — | sàn | Tên đầy đủ, ví dụ `Phường Ninh Kiều`, `Xã Phong Điền`. |
| `short_code` | `text` | không | — | sàn | Mã viết tắt 2 chữ cái dùng trong `case_code`, ví dụ `NK`, `TA`, `ST`, `VT`. Chỉ đơn vị đang hiệu lực mới cần; từ task T2.C10 **bắt buộc** với phường, xã đang hiệu lực (`chk_admin_unit_active_short_code`). |
| `level` | `admin_unit_level` | có | — | sàn | `city` (thành phố), `ward` (phường), `commune` (xã). Không có giá trị cho cấp trung gian vì cấp này đã bỏ từ 01/7/2025. |
| `parent_code` | `text` FK → `admin_unit.code` | không | — | sàn | Đơn vị cha. Với phường và xã hiện hành, luôn trỏ tới đơn vị `city`. Với bản ghi lịch sử, trỏ tới đơn vị cha ở thời điểm đó. |
| `status` | `admin_unit_status` | có | `active` | sàn | `active` đang hiệu lực, `merged` đã sắp xếp vào đơn vị khác, `dissolved` đã giải thể. |
| `valid_from` | `date` | có | — | sàn | Ngày bắt đầu hiệu lực. Với 103 đơn vị hiện hành là `2025-07-01`. |
| `valid_to` | `date` | không | — | sàn | Ngày hết hiệu lực. `NULL` nghĩa là đang hiệu lực. |
| `previous_code` | `text` FK → `admin_unit.code` | không | — | sàn | Đơn vị tiền nhiệm trực tiếp, khi quan hệ là một đối một. Khi một đơn vị cũ tách vào nhiều đơn vị mới thì dùng `admin_unit_mapping`. |
| `legal_basis` | `text` | không | — | sàn | Căn cứ pháp lý của phiên bản, ví dụ `Nghị quyết 1668/NQ-UBTVQH15`. |
| `legacy_province_code` | `text` | không | — | sàn | Địa bàn trước sắp xếp, dùng cho báo cáo so sánh: `92` Cần Thơ cũ, `93` Hậu Giang cũ, `94` Sóc Trăng cũ. `[CẦN CHỐT]` mã chính thức của ba địa bàn cũ dùng trong báo cáo — Cục Thống kê hay Sở Nông nghiệp và Môi trường xác nhận. |
| `centroid` | `geometry(Point,4326)` | không | — | sàn | Tâm đơn vị, dùng để đặt tiêu điểm bản đồ. |
| `boundary` | `geometry(MultiPolygon,4326)` | không | — | quy hoạch | Ranh giới hành chính, lớp bản đồ `Ranh giới phường, xã`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | Theo quy ước mục 2. |

Ràng buộc: `CHECK (valid_to IS NULL OR valid_to > valid_from)`. Chỉ mục duy nhất một phần `UNIQUE (short_code) WHERE status = 'active' AND short_code IS NOT NULL` để bảo đảm mã viết tắt trong `case_code` không trùng giữa các đơn vị đang hiệu lực. `chk_admin_unit_active_short_code` (task T2.C10, `../db/land_parcel/migrations/V012__admin_unit_short_code_required.sql`, đề xuất của tài liệu): `level = 'city' OR status <> 'active' OR short_code IS NOT NULL`, khai `NOT VALID` nên chỉ áp cho dòng ghi mới và dòng được cập nhật. Lý do chặn ngay lúc nạp: bảng có phiên bản, `short_code` không sửa được sau khi nạp, nên phường, xã nạp thiếu mã viết tắt sẽ không bao giờ sinh được mã hồ sơ. Đóng hiệu lực một dòng cũ thiếu mã vẫn được vì dòng mới không còn `active`.

Không sửa trực tiếp, không xoá (CLAUDE.md ràng buộc 2), chặn ở tầng cơ sở dữ liệu bằng hàm `guard_admin_unit_version` và trigger `trg_admin_unit_versioned` (`UPDATE`, `DELETE`), `trg_admin_unit_no_truncate`. Đổi tên, mã, cấp, đơn vị cha, ranh giới là tạo bản ghi mới (`previous_code`, `admin_unit_mapping`) rồi đóng hiệu lực bản ghi cũ. Cột được `UPDATE` chỉ là cột vòng đời của việc đóng hiệu lực: `valid_to` đặt một lần từ `NULL` (không mở lại, không dời ngày); `status` chỉ đi từ `active` sang `merged` hoặc `dissolved`; cộng `updated_at`, `version`. Phép thử: `specs/kiem-thu-rang-buoc.sql` T26–T27.

`[CẦN CHỐT]` (`CC-107`, `T0.8-ADMIN-UNIT-GEOMETRY`) Chỉnh `centroid`, `boundary` hoặc `short_code` mà không có thay đổi pháp lý (đo lại ranh giới, nạp bổ sung) có phải tạo phiên bản mới không? Lược đồ hiện chặn (đề xuất của tài liệu: coi như sửa dữ liệu danh mục, phải tạo phiên bản). Ai trả lời: Văn phòng Đăng ký đất đai.

Truy vấn địa chỉ trên Giấy chứng nhận cấp trước 01/7/2025: tìm `admin_unit` theo tên cũ với điều kiện `valid_from <= ngày_cấp_GCN AND (valid_to IS NULL OR valid_to > ngày_cấp_GCN)`, rồi đi theo `admin_unit_mapping` để ra đơn vị hiện hành.

### 3.2 `admin_unit_mapping` — Ánh xạ đơn vị cũ sang đơn vị mới

Một đơn vị cũ có thể tách vào nhiều đơn vị mới. Màn hình Quản lý thửa đất cho thấy 918.642 thửa cần xác minh thủ công vì địa chỉ cũ tách vào hai đơn vị mới trở lên, và 11.431 thửa không khớp.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `old_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Đơn vị hành chính cũ (bản ghi có `valid_to` không rỗng). |
| `new_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Đơn vị hành chính hiện hành. |
| `is_ambiguous` | `boolean` | có | `false` | sàn | `true` khi một `old_unit_code` ánh xạ tới nhiều `new_unit_code`, buộc cán bộ chọn. |
| `resolution_hint` | `text` | không | — | sàn | Gợi ý phân biệt, ví dụ theo tên ấp, khu vực, tên đường. |
| `effective_date` | `date` | có | — | sàn | Ngày ánh xạ có hiệu lực, với Nghị quyết 1668 là `2025-07-01`. |
| `legal_basis` | `text` | không | — | sàn | Căn cứ pháp lý. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (old_unit_code, new_unit_code)`, `CHECK (old_unit_code <> new_unit_code)`.

### 3.3 `land_type` — Loại đất

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Mã loại đất theo Luật Đất đai 2024, ví dụ `ODT`, `ONT`, `TMD`, `SKC`, `CLN`, `LUA`, `NNP`. |
| `name` | `text` | có | — | sàn | Tên tiếng Việt, ví dụ `Đất ở tại đô thị`. |
| `group_code` | `text` | có | — | sàn | Nhóm: `residential`, `agricultural`, `commercial`, `production`, `public`, `other`. Dùng cho bộ lọc tra cứu. |
| `default_term_type` | `land_use_term_type` | có | — | sàn | `indefinite` (lâu dài) hoặc `fixed_term` (có thời hạn). |
| `is_tradable` | `boolean` | có | `true` | sàn | Loại đất có được đưa vào giao dịch trên sàn hay không. |
| `sort_order` | `integer` | có | `0` | sàn | Thứ tự hiển thị. |
| `is_active` | `boolean` | có | `true` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 3.4 `land_price_zone` — Vùng giá trị

Bảng giá hiện hành có 486 vùng giá trị.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `zone_code` | `text` | có | — | sàn | Mã vùng giá trị, duy nhất trong một kỳ bảng giá. |
| `name` | `text` | có | — | sàn | Tên vùng, thường theo tên đường hoặc khu vực, ví dụ `Đường Nguyễn Văn Cừ`. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Phường, xã chứa vùng. |
| `street_name` | `text` | không | — | sàn | Tên đường, nếu vùng được xác định theo đường. |
| `segment_desc` | `text` | không | — | sàn | Mô tả đoạn, ví dụ `từ cầu A đến ngã tư B`. |
| `geom` | `geometry(MultiPolygon,4326)` | không | — | sàn | Hình học vùng, dùng cho lớp `Bản đồ giá đất theo vùng`. |
| `price_period_id` | `uuid` | có | — | sàn | Kỳ bảng giá, trỏ tới `land_price_table.period_id` logic (xem 3.5). |
| `is_active` | `boolean` | có | `true` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (zone_code, price_period_id)`.

### 3.5 `land_price_table` — Bảng giá đất

Bảng giá hiện hành áp dụng từ 01/01/2026, cập nhật hằng năm theo Luật Đất đai 2024. Giá chia theo vị trí 1 đến 4 tính từ mặt tiền đường, như màn hình Tra cứu giá đất.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `period_id` | `uuid` | có | — | sàn | Nhóm các dòng cùng một kỳ bảng giá do Hội đồng nhân dân thành phố ban hành. |
| `period_name` | `text` | có | — | sàn | Tên kỳ, ví dụ `Bảng giá đất TP Cần Thơ áp dụng từ 01/01/2026`. |
| `zone_id` | `uuid` FK → `land_price_zone.id` | có | — | sàn | Vùng giá trị. |
| `land_type_code` | `text` FK → `land_type.code` | có | — | sàn | Loại đất. |
| `position_code` | `land_price_position` | có | — | sàn | `position_1` mặt tiền đường, `position_2` hẻm rộng từ 5 m, `position_3` hẻm rộng 3 m đến dưới 5 m, `position_4` hẻm rộng dưới 3 m. |
| `position_desc` | `text` | không | — | sàn | Mô tả vị trí để hiển thị. |
| `price_per_m2` | `numeric(18,0)` | có | — | sàn | Giá bảng, đồng trên mét vuông. Số nguyên vì bảng giá luôn là số nguyên đồng. |
| `valid_from` | `date` | có | — | sàn | Ngày bắt đầu áp dụng. |
| `valid_to` | `date` | không | — | sàn | `NULL` nghĩa là đang áp dụng. |
| `legal_basis` | `text` | không | — | sàn | Nghị quyết hoặc quyết định ban hành. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (zone_id, land_type_code, position_code, valid_from)`, `CHECK (price_per_m2 > 0)`.

Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, **không phải giá thị trường**. Giao diện phải nói rõ điều này, và tài liệu không được trình bày giá bảng như giá giao dịch.

### 3.6 `k_coefficient` — Hệ số điều chỉnh giá đất

Hệ số K hiện hành: đất ở tại đô thị 1,15; đất nông nghiệp 1,00.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `land_type_code` | `text` FK → `land_type.code` | có | — | sàn | Loại đất áp dụng. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | không | — | sàn | `NULL` nghĩa là áp dụng toàn thành phố. |
| `coefficient` | `numeric(6,4)` | có | — | sàn | Hệ số K, ví dụ `1.1500`, `1.0000`. |
| `valid_from` | `date` | có | — | sàn | |
| `valid_to` | `date` | không | — | sàn | |
| `legal_basis` | `text` | không | — | sàn | Quyết định của Ủy ban nhân dân thành phố ban hành hằng năm. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (land_type_code, admin_unit_code, valid_from)`, `CHECK (coefficient > 0)`.

Giá tham chiếu nhà nước của một thửa đất tính bằng `land_price_table.price_per_m2 × k_coefficient.coefficient × land_parcel.area_m2`. Công thức này dùng ở ba chỗ: màn hình Thửa đất của tôi, màn hình Nộp hồ sơ giao dịch (đối chiếu giá khai), và `case_risk_flag` mã `low_price`.

### 3.7 `registry_branch` — Chi nhánh Văn phòng Đăng ký đất đai

Bản triển khai Cần Thơ có 28 chi nhánh theo khu vực I đến XXVIII. **Số lượng chi nhánh là dữ liệu của từng tỉnh, không phải ràng buộc của lược đồ**: ràng buộc chỉ kiểm `region_no` là số dương. Danh sách chi nhánh và địa bàn phụ trách nạp khi triển khai, xem mục 15.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `branch_code` | `text` | có | — | sàn | Mã chi nhánh, ví dụ `KV-I`, `KV-XXVIII`. `UNIQUE`. |
| `name` | `text` | có | — | sàn | Tên đầy đủ, ví dụ `Chi nhánh Văn phòng Đăng ký đất đai khu vực I`. |
| `region_no` | `integer` | có | — | sàn | Số khu vực 1 đến 28, dùng để sắp xếp. |
| `address` | `text` | không | — | sàn | Địa chỉ trụ sở. |
| `phone` | `text` | không | — | sàn | Số điện thoại công khai. |
| `email` | `text` | không | — | sàn | Hộp thư công khai. |
| `is_active` | `boolean` | có | `true` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (region_no >= 1)`. Không giới hạn trên theo số chi nhánh của Cần Thơ.

### 3.8 `registry_branch_coverage` — Địa bàn chi nhánh phụ trách

Dùng để phân công tự động theo địa bàn.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `branch_id` | `uuid` FK → `registry_branch.id` | có | — | sàn | Phần khoá chính kép. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Phần khoá chính kép. Phải là đơn vị `status = 'active'`. |
| `valid_from` | `date` | có | — | sàn | |
| `valid_to` | `date` | không | — | sàn | |
| `created_at` | `timestamptz` | có | `now()` | sàn | |

Mỗi phường, xã đang hiệu lực phải thuộc đúng một chi nhánh tại một thời điểm. Kiểm bằng chỉ mục duy nhất một phần `UNIQUE (admin_unit_code) WHERE valid_to IS NULL`.

### 3.9 `document_type` — Loại giấy tờ

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Ví dụ `certificate_scan`, `change_registration_form`, `cadastral_extract`, `marital_status_cert`, `delegation_deed`, `notarized_contract`, `mortgage_release`. |
| `name` | `text` | có | — | sàn | Tên tiếng Việt, ví dụ `Giấy chứng nhận quyền sử dụng đất (bản scan)`. |
| `applies_to_case_types` | `case_type[]` | có | `'{}'` | sàn | Loại giao dịch cần giấy tờ này. Mảng rỗng nghĩa là áp dụng cho mọi loại. |
| `is_required` | `boolean` | có | `true` | sàn | Bắt buộc hay không. |
| `requires_digital_signature` | `boolean` | có | `false` | sàn | Phải có chữ ký số hợp lệ mới nhận. |
| `requires_notarization` | `boolean` | có | `false` | sàn | Phải có công chứng, ví dụ văn bản uỷ quyền. |
| `max_file_size_mb` | `integer` | có | `10` | sàn | Giới hạn kích thước mỗi tệp. |
| `allowed_mime_types` | `text[]` | có | `'{application/pdf,image/jpeg,image/png}'` | sàn | |
| `ocr_enabled` | `boolean` | có | `false` | sàn | **Giai đoạn sau.** Có chạy bóc tách văn bản và ghi `ocr_confidence` hay không. Giai đoạn 1 để `false` cho mọi loại giấy tờ. |
| `legal_basis` | `text` | không | — | sàn | Thủ tục hành chính quy định thành phần hồ sơ này. |
| `sort_order` | `integer` | có | `0` | sàn | |
| `is_active` | `boolean` | có | `true` | sàn | |
| `retention_policy_code` | `text` FK → `retention_policy.code` | không | — | sàn | Dòng danh mục thời hạn lưu trữ áp cho loại giấy tờ này (mục 10.14). Thêm ở task T4.C1 (`document` V007), **đề xuất của tài liệu**; gắn hoặc gỡ qua `PUT /admin/document-types/{code}/retention-policy` (`docs/04` `QT-RT6b`, task T4.C6, đề xuất). Rỗng: loại giấy tờ chưa được gắn thời hạn, tiến trình nền không lập mục đến hạn nào (`QT-RT6` còn chờ Sở). Gắn hoặc đổi dòng không đổi hạn của mục đã lập (`QT-RT5`). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Lưu ý nguyên tắc: giấy tờ nhân thân của hai bên **không** có trong bảng này với `is_required = true`, vì hệ thống lấy từ VNeID và công dân không phải nộp. `delegation_deed` là giấy tờ duy nhất sàn yêu cầu nộp ngoài hồ sơ nghiệp vụ.

### 3.10 `reject_reason` — Mẫu lý do từ chối

Từ chối hồ sơ phải chọn lý do theo mẫu chuẩn kèm căn cứ pháp lý; công dân có quyền khiếu nại trong 30 ngày.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Ví dụ `no_certificate`, `under_dispute`, `seized_for_enforcement`, `term_expired`, `restricted_by_planning`, `owner_mismatch`, `document_invalid`, `price_declaration_invalid`. Không có mẫu nào cho quá hạn bổ sung (xem dưới bảng). |
| `name` | `text` | có | — | sàn | Lý do ngắn in trên quyết định. |
| `description` | `text` | có | — | sàn | Diễn giải đầy đủ. |
| `legal_basis` | `text` | có | — | sàn | Căn cứ pháp lý, ví dụ `Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023`. Bắt buộc, không cho rỗng. |
| `related_condition` | `verification_condition_code` | không | — | sàn | Điều kiện Điều 55 bị vi phạm, nếu lý do gắn với một trong bốn điều kiện. |
| `is_appealable` | `boolean` | có | `true` | sàn | Có quyền khiếu nại hay không. Mặc định có. |
| `appeal_days` | `integer` | có | `30` | sàn | Số ngày khiếu nại kể từ ngày nhận quyết định. |
| `remediation_hint` | `text` | không | — | sàn | Hướng dẫn công dân cần làm gì để nộp lại được. |
| `sort_order` | `integer` | có | `0` | sàn | |
| `is_active` | `boolean` | có | `true` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (length(btrim(legal_basis)) > 0)`.

**Quá hạn bổ sung không phải lý do từ chối** (luật đã chốt: phân biệt `rejected` với `returned`, CLAUDE.md). Hồ sơ quá 15 ngày không nộp bổ sung chỉ đi đường hệ thống `awaiting_supplement` → `returned` (`action_code = 'return'`, [nghiệp vụ](01-nghiep-vu.md) mục 3.2), công dân nộp hồ sơ mới, không có quyền khiếu nại như với quyết định từ chối. `transaction` V001 từng nạp mẫu `supplement_expired` ("Quá hạn bổ sung hồ sơ") vào bảng này, nên cán bộ từ chối được hồ sơ bằng lý do đó (báo cáo V2 lần 3, lỗi L10). Từ task T2.C12 (`../db/transaction/migrations/V007__reject_reason_not_return.sql`; cách chặn là **đề xuất của tài liệu**):

- Mẫu `supplement_expired` có `is_active = false`; không xoá vì `case_state_history.reject_reason_code` tham chiếu bảng này. `chk_reject_not_return_group` chặn bật lại mẫu đó, kể cả qua `PUT /admin/reject-reasons/{code}`.
- Dòng `case_state_history` có `action_code = 'reject'` chỉ nhận mẫu đang `is_active` (`trg_csh_reject_reason_active`, chỉ kiểm khi thêm dòng; dòng đã ghi giữ nguyên vì bảng bất biến). Áp cho mọi mẫu bị ngừng dùng sau này.
- `chk_csh_reject_to_rejected`, `chk_csh_return_to_returned`, `chk_csh_returned_not_reject` (mục 6.5): `reject` chỉ dẫn tới `rejected`, `return` chỉ dẫn tới `returned`, dòng chuyển vào `returned` không mang `reject_reason_code`.
- `GET /admin/reject-reasons` và hộp thoại từ chối (`UI-11`) chỉ liệt kê mẫu đang hiệu lực; `transaction-service` từ chối mã không còn hiệu lực bằng `422 CASE_REJECT_REASON_REQUIRED` ([API](04-api.md) `QT-AC10a`).

### 3.11 `transaction_type_compatibility` — Ma trận tương thích giữa các hình thức giao dịch

Bảng tra trả lời: trên một thửa đất đang có một hồ sơ mở của hình thức A, có mở được thêm hồ sơ hình thức B hay không. Thay quy tắc cũ "một thửa đất chỉ một hồ sơ mở". Ma trận nghiệp vụ đầy đủ và lý do từng ô ở [chương nghiệp vụ](01-nghiep-vu.md) mục 3.4; bảng này là chỗ lưu để cơ sở dữ liệu tự chặn.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `type_a` | `case_type` | có | — | sàn | Phần khoá chính kép. Hình thức của hồ sơ đang mở. |
| `type_b` | `case_type` | có | — | sàn | Phần khoá chính kép. Hình thức của hồ sơ muốn mở thêm. |
| `is_compatible` | `boolean` | có | — | sàn | `true` là mở được cùng lúc. |
| `requires_disjoint_area` | `boolean` | có | `false` | sàn | `true` thì cả hai hồ sơ phải là hồ sơ một phần (`transaction_case.is_partial = true`) và hai phần diện tích không chồng lấn. |
| `reason` | `text` | có | — | sàn | Lý do ngắn, hiển thị nguyên văn cho công dân khi hệ thống chặn. Không cho rỗng. |
| `legal_basis` | `text` | không | — | sàn | Căn cứ pháp lý của ô, nếu có. |
| `approved_by_label` | `text` | không | — | sàn | Đơn vị đã duyệt ô này. Rỗng nghĩa là chưa được duyệt. |
| `approved_at` | `date` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: khoá chính `(type_a, type_b)`, `CHECK (length(btrim(reason)) > 0)`, `CHECK (is_compatible = true OR requires_disjoint_area = false)`.

Quy ước nạp dữ liệu: nạp đủ **cả 25 cặp có thứ tự**, kể cả cặp trùng hình thức (`transfer`, `transfer`), và ô `(A, B)` phải bằng ô `(B, A)`. Trigger chặn hồ sơ khi gặp cặp chưa có trong bảng, để một ô bị bỏ sót không trở thành cho phép ngầm. Tính đối xứng không đặt được thành ràng buộc trong bảng (sẽ cần kiểm chéo giữa hai dòng), nên kiểm bằng một truy vấn trong bộ kiểm thử di trú và một truy vấn trong tác vụ tự kiểm cấu hình.

`[CẦN CHỐT]` Dữ liệu khởi tạo của bảng đã nạp theo ma trận ở [chương nghiệp vụ](01-nghiep-vu.md) mục 3.4, nhưng `approved_by_label` và `approved_at` còn rỗng vì Văn phòng Đăng ký đất đai chưa duyệt. Không bật hình thức thế chấp và cho thuê trên môi trường thật trước khi hai cột này có giá trị. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

---

## 4. Nhóm thửa đất

Toàn bộ nhóm này là **bản sao đọc** từ VNPT iLIS, trừ các cột trạng thái do sàn tính ra. Nguyên tắc NT-1: sàn không ghi về iLIS; khi lệch thì tạm khoá giao dịch thửa đất chứ không tự sửa.

### 4.1 `land_parcel` — Thửa đất

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | Khoá nội bộ của sàn. |
| `parcel_code` | `text` | có | — | iLIS | Mã thửa theo cách hiển thị trên các màn hình, dạng `<số thửa>-<mã đơn vị>-<năm>`, ví dụ `148-TA-2026`. `UNIQUE`. |
| `ilis_parcel_id` | `text` | không | — | iLIS | Khoá của thửa đất trong iLIS, dùng để đồng bộ. `UNIQUE` khi không rỗng. |
| `map_sheet_no` | `text` | có | — | iLIS | Số tờ bản đồ địa chính, ví dụ `42`, `08`. Giữ dạng `text` vì có thể có số đệm 0 hoặc hậu tố. |
| `parcel_no` | `text` | có | — | iLIS | Số thửa trên tờ bản đồ, ví dụ `148`. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Phường, xã hiện hành nơi có đất. Do sàn xác định qua `admin_unit_mapping`, không phải sao trực tiếp từ iLIS. |
| `address_text` | `text` | không | — | iLIS | Địa chỉ dạng văn bản, ví dụ `Số 15 Trần Hưng Đạo, Phường Tân An`. |
| `legacy_address_text` | `text` | không | — | iLIS | Địa chỉ theo đơn vị hành chính cũ như ghi trên Giấy chứng nhận cấp trước 01/7/2025. |
| `legacy_admin_unit_code` | `text` FK → `admin_unit.code` | không | — | sàn | Bản ghi `admin_unit` lịch sử tương ứng với địa chỉ cũ. |
| `address_resolution_status` | `text` | có | `pending` | sàn | `auto_matched` đã đối chiếu tự động, `needs_manual` địa chỉ cũ tách vào 2 đơn vị mới trở lên, `unresolved` không khớp, `confirmed` cán bộ đã xác nhận, `pending` chưa xử lý. |
| `address_confirmed_by` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ xác nhận đơn vị hành chính đúng. |
| `address_confirmed_at` | `timestamptz` | không | — | sàn | |
| `land_type_code` | `text` FK → `land_type.code` | có | — | iLIS | Loại đất. |
| `area_m2` | `numeric(14,2)` | có | — | iLIS | Diện tích theo Giấy chứng nhận, mét vuông. |
| `area_m2_cadastral` | `numeric(14,2)` | không | — | iLIS | Diện tích theo trích lục bản đồ địa chính. Lệch quá 0,5% so với `area_m2` thì sinh lỗi đồng bộ `e_area_diff`. |
| `ownership_form` | `ownership_form` | không | — | iLIS | `sole` riêng, `joint_household` hộ gia đình, `co_owned` đồng sử dụng. |
| `use_origin` | `text` | không | — | iLIS | Nguồn gốc sử dụng, ví dụ `Nhà nước giao đất có thu tiền`. |
| `term_type` | `land_use_term_type` | có | — | iLIS | `indefinite` lâu dài, `fixed_term` có thời hạn. |
| `term_end_date` | `date` | không | — | iLIS | Ngày hết thời hạn sử dụng. Bắt buộc khi `term_type = 'fixed_term'`. Là căn cứ điều kiện 4 Điều 55. |
| `planning_status` | `text` | không | — | quy hoạch | Tình trạng quy hoạch, ví dụ `Phù hợp quy hoạch sử dụng đất 2021–2030`, `Thuộc quy hoạch đất giao thông`. |
| `planning_affected_area_m2` | `numeric(14,2)` | không | — | quy hoạch | Diện tích thuộc quy hoạch thu hồi hoặc hành lang, nếu chỉ một phần thửa bị ảnh hưởng. |
| `trade_status` | `parcel_trade_status` | có | `not_digitized` | sàn | `tradable` có thể giao dịch, `restricted` đang bị hạn chế, `in_case` đang có hồ sơ xử lý, `locked` tạm khoá do lệch dữ liệu, `not_digitized` chưa số hoá. Sàn tính ra, không sao từ iLIS. |
| `trade_status_reason` | `text` | không | — | sàn | Lý do để hiển thị cho công dân, ví dụ `Đang thế chấp tại ngân hàng`. |
| `sync_status` | `parcel_sync_status` | có | `syncing` | sàn | `matched` khớp, `syncing` đang đồng bộ, `mismatched_owner` lệch chủ sử dụng, `mismatched_area` lệch diện tích, `mismatched_address` lệch địa chỉ, `not_found` iLIS không còn bản ghi. |
| `synced_at` | `timestamptz` | không | — | sàn | Thời điểm bản sao này khớp iLIS lần cuối. Hiển thị trên màn hình Thửa đất của tôi. |
| `source_updated_at` | `timestamptz` | không | — | iLIS | Thời điểm VNPT iLIS cập nhật bản ghi thửa, lấy từ `payload.source_updated_at` của sự kiện `ilis.parcel_snapshot_synced`. So thứ tự hai ảnh dữ liệu theo cột này, không theo `synced_at` ([tích hợp](05-tich-hop.md) mục 5.11 nguyên tắc 4). `null` khi iLIS không trả trường này (`CC-08`); khi đó không suy đoán thứ tự. Thêm ở task T2.C1 (`db/shared/migrations/V004__parcel_source_time.sql`), đề xuất của tài liệu. |
| `is_digitized` | `boolean` | có | `false` | iLIS | Thửa đã được số hoá trong cơ sở dữ liệu địa chính hay chưa. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (map_sheet_no, parcel_no, admin_unit_code)`, `CHECK (area_m2 > 0)`, `CHECK (term_type = 'indefinite' OR term_end_date IS NOT NULL)`.

### 4.2 `parcel_geometry` — Hình học thửa đất

Tách khỏi `land_parcel` vì hình học nặng, ít đọc cùng với dữ liệu nghiệp vụ, và được `geo-tile` đọc trên replica.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `parcel_id` | `uuid` PK FK → `land_parcel.id` | có | — | sàn | Một thửa một bản ghi hình học. |
| `geom` | `geometry(MultiPolygon,4326)` | có | — | iLIS | Ranh giới thửa, hệ WGS 84, dùng để vẽ bản đồ và sinh tile. |
| `geom_3405` | `geometry(MultiPolygon,3405)` | không | — | sàn | Bản chiếu VN-2000 để tính diện tích và khoảng cách. Sinh bằng `ST_Transform`. |
| `centroid` | `geometry(Point,4326)` | không | — | sàn | Tâm thửa, dùng đặt pin giá trên bản đồ. |
| `computed_area_m2` | `numeric(14,2)` | không | — | sàn | Diện tích tính từ hình học (`ST_Area(geom_3405)`). So với `land_parcel.area_m2` để phát hiện lệch. |
| `source_srid` | `integer` | không | — | iLIS | Hệ quy chiếu gốc của dữ liệu nhận từ iLIS, trước khi chuẩn hoá. |
| `synced_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (ST_IsValid(geom))`.

`[CẦN CHỐT]` Hệ quy chiếu và kinh tuyến trục của dữ liệu địa chính ba cơ sở dữ liệu nguồn (Cần Thơ, Sóc Trăng, Hậu Giang cũ) sau khi hợp nhất. Nếu khác nhau thì phải chuẩn hoá lúc nhập và lưu `source_srid` cho từng thửa. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ và VNPT.

### 4.3 `certificate` — Giấy chứng nhận quyền sử dụng đất

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `parcel_id` | `uuid` FK → `land_parcel.id` | có | — | sàn | Thửa đất. |
| `certificate_no` | `text` | có | — | iLIS | Số Giấy chứng nhận, ví dụ `CT 024781`, `BT 456789`. |
| `issued_date` | `date` | không | — | iLIS | Ngày cấp. |
| `issued_by` | `text` | không | — | iLIS | Cơ quan cấp. |
| `status` | `certificate_status` | có | `issued` | iLIS | `issued` đã cấp, `processing` đang xử lý, `not_issued` chưa cấp, `revoked` đã thu hồi, `replaced` đã cấp đổi. |
| `issued_address_text` | `text` | không | — | iLIS | Địa chỉ **đúng như ghi trên Giấy chứng nhận**, giữ nguyên văn, kể cả theo đơn vị hành chính cũ. Không được chuẩn hoá cột này. |
| `issued_admin_unit_code` | `text` FK → `admin_unit.code` | không | — | sàn | Bản ghi `admin_unit` lịch sử tương ứng `issued_address_text`. |
| `area_m2` | `numeric(14,2)` | không | — | iLIS | Diện tích ghi trên Giấy chứng nhận. |
| `term_type` | `land_use_term_type` | không | — | iLIS | Thời hạn ghi trên Giấy chứng nhận. |
| `term_end_date` | `date` | không | — | iLIS | |
| `replaced_by_id` | `uuid` FK → `certificate.id` | không | — | sàn | Giấy chứng nhận mới cấp đổi, khi sang tên ở bước 7. |
| `ilis_certificate_id` | `text` | không | — | iLIS | Khoá trong iLIS. |
| `synced_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (certificate_no, parcel_id)`.

### 4.4 `parcel_owner` — Chủ sử dụng thửa đất

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `parcel_id` | `uuid` FK → `land_parcel.id` | có | — | sàn | |
| `certificate_id` | `uuid` FK → `certificate.id` | không | — | sàn | Giấy chứng nhận ghi tên chủ sử dụng này. |
| `owner_kind` | `party_kind` | có | `citizen` | iLIS | `citizen` cá nhân hoặc hộ gia đình, `organization` tổ chức. |
| `full_name` | `text` | có | — | iLIS | Họ tên hoặc tên tổ chức như ghi trên Giấy chứng nhận. |
| `national_id_enc` | `bytea` | không | — | iLIS | Số định danh cá nhân, mã hoá. |
| `national_id_hash` | `bytea` | không | — | sàn | Băm để khớp với `citizen.national_id_hash`. Có chỉ mục. |
| `national_id_masked` | `text` | không | — | sàn | Dạng che một phần để hiển thị. |
| `tax_code_enc` | `bytea` | không | — | iLIS | Mã số thuế tổ chức, mã hoá. |
| `citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | Liên kết tới tài khoản công dân trên sàn khi khớp được bằng `national_id_hash`. Rỗng nghĩa là chủ sử dụng chưa có tài khoản, hoặc chưa đối chiếu. Đề xuất của tài liệu (task T2.C11, từ báo cáo T2.6f): `land-parcel-service` là bên duy nhất ghi cột này, theo [API](04-api.md) `QT-P1a` — khi công dân gọi `land-parcel-service` (băm số định danh lấy từ `AccessService.ResolveCitizenBySubject`) và khi đồng bộ iLIS tạo dòng chủ sử dụng mới (`AccessService.ResolveCitizenByNationalId` theo `national_id_hash`); không có sự kiện riêng. |
| `organization_id` | `uuid` FK → `organization.id` | không | — | sàn | Tương tự cho tổ chức. |
| `share_ratio` | `numeric(6,4)` | không | — | iLIS | Tỷ lệ phần quyền khi đồng sử dụng, ví dụ `0.5000`. |
| `is_primary` | `boolean` | có | `true` | iLIS | Người đứng tên chính. |
| `valid_from` | `date` | không | — | iLIS | Thời điểm bắt đầu đứng tên. |
| `valid_to` | `date` | không | — | iLIS | `NULL` nghĩa là đang đứng tên. |
| `match_status` | `text` | có | `matched` | sàn | `matched` khớp, `name_mismatch` tên trên sàn khác hồ sơ địa chính, `not_in_population_db` không tìm thấy trong Cơ sở dữ liệu quốc gia về dân cư. Lệch thì sinh lỗi đồng bộ `e_mismatch_owner`. |
| `synced_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 4.5 `parcel_restriction` — Văn bản ngăn chặn và hạn chế quyền

Là căn cứ xác định điều kiện 3 và 4 theo Điều 55. Màn hình Ngăn chặn và hạn chế quyền cho thấy bốn nguồn tiếp nhận, trong đó nguồn Toà án nhân dân chưa liên thông và phải nhập tay.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `parcel_id` | `uuid` FK → `land_parcel.id` | có | — | sàn | Thửa đất bị ảnh hưởng. |
| `document_no` | `text` | có | — | theo nguồn | Số văn bản, ví dụ `QĐ 412/QĐ-CTHADS`, `HĐ 2024/TC-AGR`, `VB 078/TA-DS`. |
| `restriction_type` | `restriction_type` | có | — | theo nguồn | `seizure` kê biên thi hành án, `mortgage` thế chấp, `planning_recovery` quy hoạch thu hồi, `court_order` văn bản toà án, `other`. |
| `issuing_authority` | `text` | có | — | theo nguồn | Cơ quan ban hành, ví dụ `Chi cục Thi hành án dân sự khu vực I`, `Agribank chi nhánh Cần Thơ`, `Toà án nhân dân TP Cần Thơ`. |
| `issued_date` | `date` | không | — | theo nguồn | Ngày ban hành văn bản. |
| `effective_from` | `date` | có | — | theo nguồn | Ngày bắt đầu hiệu lực. |
| `effective_to` | `date` | không | — | theo nguồn | Ngày hết hiệu lực. `NULL` khi chưa xác định hoặc đến khi có bản án. |
| `effective_to_note` | `text` | không | — | theo nguồn | Diễn giải khi `effective_to` rỗng, ví dụ `Chưa xác định`, `Đến khi có bản án`. |
| `status` | `restriction_status` | có | `active` | sàn | `active` đang chặn, `expiring` sắp hết hiệu lực trong 30 ngày, `expired` đã hết hiệu lực, `released` đã gỡ, `pending_review` cần cán bộ rà. |
| `impact` | `restriction_impact` | có | `block_all` | sàn | `block_all` chặn toàn bộ giao dịch, `partial_limit` hạn chế một phần (ví dụ chỉ phần diện tích thuộc hành lang), `informational` chỉ ghi nhận. |
| `affected_area_m2` | `numeric(14,2)` | không | — | theo nguồn | Diện tích bị ảnh hưởng khi `impact = 'partial_limit'`. |
| `affects_condition` | `verification_condition_code[]` | có | `'{}'` | sàn | Điều kiện Điều 55 bị tác động, thường `{no_seizure}` hoặc `{within_term}`. |
| `source` | `restriction_source` | có | — | sàn | `ilis_sync`, `enforcement_agency`, `planning_db`, `court_manual`, `bank_manual`, `officer_manual`. |
| `entered_by` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ nhập, bắt buộc khi `source` là `*_manual`. |
| `scanned_document_key` | `text` | không | — | sàn | Khoá tệp bản scan văn bản giấy trên MinIO, bắt buộc khi nhập tay. |
| `released_by` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ xác nhận gỡ chặn. Hết hiệu lực **không** tự gỡ chặn. |
| `released_at` | `timestamptz` | không | — | sàn | |
| `release_note` | `text` | không | — | sàn | |
| `last_checked_at` | `timestamptz` | không | — | sàn | Thời điểm tra cứu lần cuối, hiển thị trên màn hình Chi tiết hồ sơ. |
| `synced_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (document_no, parcel_id)`, `CHECK (effective_to IS NULL OR effective_to >= effective_from)`, `CHECK (source NOT IN ('court_manual','bank_manual','officer_manual') OR entered_by IS NOT NULL)`.

Quy tắc nghiệp vụ: khi chèn hoặc cập nhật bản ghi có `status = 'active'` và `impact = 'block_all'`, hệ thống phát sự kiện `restriction.created` làm hai việc tự động: đặt `land_parcel.trade_status = 'restricted'` và chuyển mọi `transaction_case` đang mở của thửa đó sang `suspended`. Hết hiệu lực thì `status` chuyển `expired` nhưng `land_parcel.trade_status` **không** tự mở lại; cán bộ phải xác nhận gỡ chặn (`released_by`).

### 4.6 `parcel_open_case` — Bản chiếu hồ sơ đang mở của thửa

Đề xuất của tài liệu (task T4.C0, `../db/land_parcel/migrations/V014__parcel_open_case.sql`), không phải bản chốt. Schema `land_parcel`, chủ ghi `land-parcel-service`. Là nguồn của `MyParcel.open_case` ở `GET /me/parcels` ([API](04-api.md) `QT-P7`): `land-parcel-service` không đọc `transaction_case` (`QT-R8`) và không gọi ngược `transaction-service`, nên giữ bản chiếu này, ghi khi nhận gRPC `LandParcelService.SetParcelCaseHold` có `case_id`, `case_code`, `case_ended`. Chỉ có khoá và mã hồ sơ, không có trạng thái, các bên hay dữ liệu cá nhân. Xoá dòng là xoá bản chiếu khi hồ sơ kết thúc, không phải xoá dữ liệu nghiệp vụ (hồ sơ vẫn ở `transaction_case`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `parcel_id` | `uuid` FK → `land_parcel.id` | có | — | sàn | Phần khoá chính kép. Thửa đất. |
| `case_id` | `uuid` | có | — | sàn | Phần khoá chính kép. `transaction_case.id`, không khoá ngoại vì bảng hồ sơ thuộc `transaction-service`. |
| `case_code` | `text` | có | — | sàn | `transaction_case.case_code` lúc mở hồ sơ. |
| `held_at` | `timestamptz` | có | `now()` | sàn | Thời điểm nhận lời gọi mở. Nhiều hồ sơ mở thì `open_case` là dòng mới nhất. |

Ràng buộc: khoá chính `(parcel_id, case_id)`, `chk_poc_case_code` (`case_code` không rỗng, không có khoảng trắng hai đầu), chỉ mục `idx_poc_parcel_held (parcel_id, held_at DESC)`. Quyền: `svc_land_parcel` `SELECT`, `INSERT`, `DELETE` (không `UPDATE`). Chính sách hàng như `certificate`: `p_parcel_open_case_scope` (phiên cán bộ và `system` theo phạm vi của `land_parcel`), `p_parcel_open_case_citizen` (công dân đọc dòng của thửa mình đang đứng tên).

---

## 5. Nhóm người dùng, vai trò, uỷ quyền

### 5.1 `citizen` — Công dân

Không có cột mật khẩu. Không có luồng đăng ký. Danh tính lấy từ VNeID mức 2.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `vneid_subject_id` | `text` | có | — | VNeID | Định danh chủ thể do VNeID cấp. `UNIQUE`. Khoá liên kết duy nhất với VNeID. |
| `full_name` | `text` | có | — | VNeID | Họ và tên. Chỉ đọc; sai thì sửa trên ứng dụng VNeID. |
| `national_id_enc` | `bytea` | có | — | VNeID | Số định danh cá nhân, mã hoá. |
| `national_id_hash` | `bytea` | có | — | sàn | Băm, `UNIQUE`, có chỉ mục. Dùng để khớp với `parcel_owner`. |
| `national_id_masked` | `text` | có | — | sàn | Ví dụ `0920•••••417`. |
| `date_of_birth_enc` | `bytea` | không | — | VNeID | Ngày sinh, mã hoá. Hiển thị dạng `••/••/1985`. |
| `residence_admin_unit_code` | `text` FK → `admin_unit.code` | không | — | VNeID | Nơi thường trú ở mức phường, xã. Không lưu địa chỉ chi tiết. |
| `identity_level` | `identity_level` | có | `level_2` | VNeID | Mức định danh. Nộp hồ sơ và đăng tin cần `level_2`. |
| `phone_enc` | `bytea` | không | — | sàn | Số điện thoại công dân tự khai, mã hoá. |
| `phone_hash` | `bytea` | không | — | sàn | |
| `phone_masked` | `text` | không | — | sàn | Ví dụ `0939•••321`. |
| `email_enc` | `bytea` | không | — | sàn | Hộp thư công dân tự khai, mã hoá. |
| `email_hash` | `bytea` | không | — | sàn | |
| `notification_channels` | `notification_channel[]` | có | `'{in_app}'` | sàn | Kênh nhận thông báo đã chọn: `zalo`, `sms`, `email`, `in_app`. |
| `notification_topics` | `text[]` | có | `'{case_state,supplement,financial}'` | sàn | Loại thông báo đã bật. `supplement` luôn bật vì có thời hạn phản hồi, không cho tắt. |
| `has_personal_signature` | `boolean` | có | `false` | VNeID | Đã có chứng thư số cá nhân hay chưa. Cần để ký hợp đồng chuyển nhượng. |
| `represented_organization_id` | `uuid` FK → `organization.id` | không | — | VNeID | Tổ chức mà người này là người đại diện, lấy từ tài khoản định danh tổ chức trên VNeID. |
| `onboarding_completed_at` | `timestamptz` | không | — | sàn | Thời điểm hoàn thiện hồ sơ (liên hệ và đồng ý xử lý dữ liệu). |
| `account_status` | `account_status` | có | `active` | sàn | `active`, `locked`, `suspended`. Giá trị `revoked` của enum chỉ dùng cho tài khoản cán bộ. |
| `last_login_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (notification_topics @> ARRAY['supplement'])` để bảo đảm thông báo yêu cầu bổ sung không bị tắt.

### 5.2 `organization` — Tổ chức

Bắt buộc định danh điện tử tổ chức từ 01/7/2025 theo Nghị định 69/2024/NĐ-CP. Đầu nối Cơ sở dữ liệu quốc gia về doanh nghiệp **chưa kết nối**, nên hiện phải kiểm tra thủ công giấy đăng ký kinh doanh.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `vneid_org_id` | `text` | không | — | VNeID | Định danh tổ chức trên VNeID. `UNIQUE` khi không rỗng. |
| `name` | `text` | có | — | VNeID | Tên tổ chức, ví dụ `Công ty TNHH Đầu tư Mekong Land`. |
| `tax_code_enc` | `bytea` | có | — | VNeID | Mã số thuế, mã hoá. |
| `tax_code_hash` | `bytea` | có | — | sàn | `UNIQUE`, có chỉ mục. |
| `tax_code_masked` | `text` | có | — | sàn | Ví dụ `1801••••42`. |
| `org_identity_level` | `identity_level` | có | `level_2` | VNeID | Mức định danh tổ chức. |
| `business_registry_verified` | `boolean` | có | `false` | sàn | Đã xác thực với Cơ sở dữ liệu quốc gia về doanh nghiệp hay chưa. Hiện luôn `false` vì đầu nối chưa kết nối. |
| `business_registry_checked_at` | `timestamptz` | không | — | sàn | |
| `manual_verification_doc_key` | `text` | không | — | sàn | Bản scan giấy đăng ký kinh doanh do cán bộ kiểm tra thủ công. Bỏ khi đầu nối hoạt động. |
| `address_text` | `text` | không | — | VNeID | |
| `account_status` | `account_status` | có | `active` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 5.3 `officer` — Cán bộ

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `username` | `text` | có | — | sàn | Tên tài khoản, ví dụ `tranhai`, `vttam`. `UNIQUE`. |
| `full_name` | `text` | có | — | sàn | |
| `email` | `text` | có | — | sàn | Hộp thư công vụ, ví dụ `tranhai@cantho.gov.vn`. `UNIQUE`. |
| `phone` | `text` | không | — | sàn | |
| `registry_branch_id` | `uuid` FK → `registry_branch.id` | không | — | sàn | Chi nhánh Văn phòng Đăng ký đất đai. Rỗng với cán bộ của Sở hoặc đơn vị khác. |
| `unit_name` | `text` | có | — | sàn | Tên đơn vị hiển thị, ví dụ `Sở Nông nghiệp và Môi trường`, `CN VPĐKĐĐ khu vực I`. |
| `vneid_subject_id` | `text` | không | — | VNeID | **Giai đoạn 1 luôn rỗng.** Cán bộ đăng nhập qua realm cán bộ của Keycloak, không dùng VNeID (D-08). Cột giữ lại làm chỗ ràng số định danh cá nhân của cán bộ nếu cần thực thi `AC-039`. Xem [tổng quan](00-tong-quan.md) nguyên tắc NT-03. |
| `external_id` | `text` | không | — | Keycloak | Định danh người dùng trong realm cán bộ của Keycloak (claim `sub` của token), là khoá nối giữa token và bản ghi này (`AC-063`). Kiểu cột cho phép rỗng nhưng `chk_officer_credential` buộc có giá trị với mọi tài khoản. `UNIQUE (identity_source, external_id)` khi không rỗng. |
| `identity_source` | `officer_identity_source` | có | `keycloak` | sàn | Nguồn danh tính, theo `AC-063`. Theo D-08 mọi tài khoản của giai đoạn 1 là `keycloak`. `platform_db` bị ràng buộc cấm; `agency_directory`, `city_sso` chưa dùng, xem ràng buộc dưới bảng. |
| `account_valid_to` | `date` | không | — | sàn | `AC-070`: tài khoản cán bộ **có thời hạn**, không vô thời hạn. Đến ngày này mà lãnh đạo đơn vị không gia hạn thì tài khoản tự chuyển `suspended`. |
| `mfa_enabled` | `boolean` | có | `true` | sàn | Khẳng định xác thực hai yếu tố bắt buộc (`AC-030`); Keycloak thực thi. `CHECK (mfa_enabled = true)`, không cho đặt `false` qua API. |
| `signing_certificate_serial` | `text` | không | — | sàn | Số sê-ri chứng thư số cá nhân dùng khi duyệt hồ sơ. Từ task T2.C11 không dùng để kiểm chữ ký: nguồn gắn chứng thư là `document.signer_certificate_binding` (mục 6.4b); giữ, bỏ hay đồng bộ: `CC-191`. |
| `signing_certificate_valid_to` | `date` | không | — | sàn | Ngày hết hạn chứng thư, để cảnh báo trước. |
| `allowed_ip_cidrs` | `cidr[]` | có | `'{}'` | sàn | Dải IP được phép đăng nhập. Mảng rỗng nghĩa là lấy theo chính sách chung trong `system_setting`. |
| `ui_preferences` | `jsonb` | có | `'{}'` | sàn | Tuỳ chọn giao diện, trong đó `table_density` nhận `compact`, `default`, `comfortable` (xem mục 9 của [kiến trúc](02-kien-truc.md)). |
| `account_status` | `account_status` | có | `active` | sàn | `locked` khi 5 lần đăng nhập sai liên tiếp (`AC-035`; Keycloak đếm, `identity-service` nhận sự kiện khoá và ghi lại); `suspended` khi hết hạn theo `account_valid_to` hoặc không đăng nhập quá lâu (`AC-068`); `revoked` khi thu hồi vì chuyển công tác hoặc nghỉ việc (`AC-038`). Thu hồi **không** xoá tài khoản và **không** xoá nhật ký (`AC-072`). |
| `last_login_at` | `timestamptz` | không | — | Keycloak | Cập nhật từ sự kiện đăng nhập của Keycloak (`AC-068`). |
| `last_access_review_at` | `date` | không | — | sàn | Lần rà soát quyền gần nhất. Kỳ rà soát 6 tháng. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

**Theo bản chốt D-08** (chủ đầu tư chốt 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2): cán bộ đăng nhập qua Keycloak tự host. Bảng này **không có cột mật khẩu, giá trị băm, khoá yếu tố thứ hai hay bộ đếm đăng nhập sai**; những thứ đó nằm trong Keycloak. Bản trước của mục này mô tả phương án tài khoản nội bộ theo QĐ-4 (mật khẩu băm lưu trong cơ sở dữ liệu của sàn); D-08 đã thay phương án đó, các cột tương ứng đã bỏ khỏi `V001` khi lược đồ chưa phát hành (`../db/README.md`).

**Ràng buộc `chk_officer_credential`:**

```sql
CHECK (identity_source <> 'platform_db' AND external_id IS NOT NULL)
```

Mọi tài khoản cán bộ phải có `external_id`; với nguồn `keycloak` đó là `sub` của người dùng trong realm cán bộ. `platform_db` bị cấm vì sàn không còn giữ mật khẩu, nên không có đường nào xác thực được một tài khoản nguồn đó. Giữ `CHECK (mfa_enabled = true)`.

Đề xuất của tài liệu: giữ ba giá trị cũ của `officer_identity_source` thay vì xoá, vì liên kết thư mục người dùng của cơ quan hay đăng nhập một lần của thành phố nay làm **trong Keycloak** ([phân quyền](06-phan-quyen.md) mục 5.3), không đổi nguồn ở sàn. `[CẦN CHỐT]` Bỏ hẳn `platform_db`, `agency_directory`, `city_sso` khỏi enum hay giữ. Ai trả lời: kiến trúc trưởng dự án (mã `T0.7-OFFICER-SOURCE`).

Chi tiết chính sách mật khẩu, yếu tố thứ hai và việc thu hồi tài khoản ở [chương phân quyền](06-phan-quyen.md) mục 5 và [chương bảo mật](09-bao-mat.md). Bảng yếu tố thứ hai, phiên, hình thức giao dịch được giao và dải IP ở mục 5.12 và 5.14 đến 5.17; mục 5.11 và 5.13 ghi hai bảng đã bỏ theo D-08.

### 5.4 `role` — Vai trò

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | `receiving_officer` cán bộ tiếp nhận cấp xã, `verification_officer` cán bộ xác thực tại chi nhánh, `unit_leader` lãnh đạo đơn vị, `system_admin` quản trị hệ thống. |
| `name` | `text` | có | — | sàn | Tên tiếng Việt. |
| `description` | `text` | không | — | sàn | |
| `can_view_case_content` | `boolean` | có | `true` | sàn | `false` với `system_admin`: quản trị hệ thống cấu hình được nhưng **không được xem nội dung hồ sơ nghiệp vụ**. |
| `requires_data_scope` | `boolean` | có | `true` | sàn | Vai trò bắt buộc phải có phạm vi dữ liệu theo đơn vị hành chính. |
| `is_system` | `boolean` | có | `true` | sàn | Vai trò do hệ thống định nghĩa, không cho xoá. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

`[CẦN CHỐT]` Màn hình Người dùng và phân quyền còn hiển thị vai trò `Cán bộ thống kê` thuộc Chi cục Thống kê (xem toàn thành phố nhưng chỉ số liệu tổng hợp, không xem được thông tin cá nhân chủ sử dụng), nhưng ngữ cảnh nghiệp vụ chỉ nêu 4 vai trò. Cần chốt: có vai trò thứ năm `statistics_officer` không, và phạm vi quyền chính xác của vai trò đó? Ai trả lời: Sở Nông nghiệp và Môi trường TP Cần Thơ.

### 5.5 `permission` — Quyền theo hành động

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Dạng `<đối tượng>.<hành động>`, có mức phạm vi trong chính mã khi cần phân biệt: `case.list`, `case.read`, `case.intake`, `case.approve`, `case.approve.dual`, `case.reject`, `parcel.legal.update`, `restriction.release`, `session.read_own`, `session.read_any`, `news.draft`, `news.publish`. **Bộ mã chuẩn duy nhất nằm ở [phân quyền](06-phan-quyen.md) mục 2.8**, nạp sẵn ở `../specs/schema.sql` mục 12.4. |
| `name` | `text` | có | — | sàn | Tên tiếng Việt của quyền. |
| `module` | `text` | có | — | sàn | Module sở hữu quyền, trùng tên dịch vụ ở [kiến trúc](02-kien-truc.md) mục 4: `identity`, `parcel`, `listing`, `case`, `payment`, `audit`, `reporting`, `settings`, `content`, `privacy`. |
| `is_sensitive` | `boolean` | có | `false` | sàn | Quyền nhạy cảm, mọi lần sử dụng ghi `audit_log` với `category = 'case_decision'` hoặc `'data_edit'`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Bảng `permission` nạp đủ 94 mã quyền ở `../specs/schema.sql` mục 12.4 (90 mã ở `identity` V001, ba mã ở V005 từ task T3.C1, một mã `delegation.verify` ở V006 cho luồng uỷ quyền công dân, đề xuất của tài liệu), và `role_permission` nạp 198 dòng gán cho bốn vai trò cán bộ ở mục 12.5. Năm mã chỉ của bên dân (`case.create`, `case.withdraw`, `payment.submit`, `complaint.create`, `authorization.manage`) không có dòng gán nào, vì bảng `role` chỉ chứa vai trò cán bộ; quyền của công dân kiểm theo quyền sở hữu bản ghi và theo uỷ quyền, xem [phân quyền](06-phan-quyen.md) mục 7.1.

### 5.6 `role_permission` — Gán quyền cho vai trò

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `role_code` | `text` FK → `role.code` | có | — | sàn | Phần khoá chính kép. |
| `permission_code` | `text` FK → `permission.code` | có | — | sàn | Phần khoá chính kép. |
| `granted_at` | `timestamptz` | có | `now()` | sàn | |
| `granted_by` | `uuid` FK → `officer.id` | không | — | sàn | |

### 5.7 `officer_role` — Gán vai trò cho cán bộ

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `role_code` | `text` FK → `role.code` | có | — | sàn | |
| `valid_from` | `date` | có | `CURRENT_DATE` | sàn | |
| `valid_to` | `date` | không | — | sàn | Rỗng nghĩa là đang hiệu lực. |
| `assigned_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `UNIQUE (officer_id, role_code) WHERE valid_to IS NULL`. `chk_officer_role_validity`: `valid_to IS NULL OR valid_to >= valid_from` (task T2.C2, sửa lỗi; trước là `>`). `valid_to = valid_from` là khoảng rỗng: vai trò gán rồi thu hồi trong cùng ngày, không hiệu lực ngày nào; dòng giữ lại làm lịch sử vì `svc_identity` không có quyền `DELETE` trên bảng này.

### 5.8 `officer_data_scope` — Phạm vi dữ liệu theo đơn vị hành chính

Không giới hạn phạm vi thì một cán bộ xem được dữ liệu đất đai của toàn thành phố. Quyền theo hành động không thay thế được giới hạn này.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `scope_kind` | `text` | có | — | sàn | `city` toàn thành phố, `branch` theo chi nhánh, `admin_unit` theo từng phường xã, `self` chỉ dữ liệu của chính mình. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | không | — | sàn | Bắt buộc khi `scope_kind = 'admin_unit'`. |
| `registry_branch_id` | `uuid` FK → `registry_branch.id` | không | — | sàn | Bắt buộc khi `scope_kind = 'branch'`. |
| `allow_personal_data` | `boolean` | có | `true` | sàn | `false` nghĩa là chỉ xem số liệu tổng hợp, không xem thông tin cá nhân chủ sử dụng. |
| `valid_from` | `date` | có | `CURRENT_DATE` | sàn | |
| `valid_to` | `date` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK ((scope_kind = 'admin_unit' AND admin_unit_code IS NOT NULL) OR (scope_kind = 'branch' AND registry_branch_id IS NOT NULL) OR scope_kind IN ('city','self'))`.

Mọi truy vấn dữ liệu nghiệp vụ của cán bộ đi qua hàm `applyDataScope(query, officerId)` trong `packages/db`, sinh ra điều kiện `admin_unit_code IN (...)`. Không được dựa vào giao diện để chặn.

### 5.9 `delegation` — Uỷ quyền

Uỷ quyền phải có văn bản công chứng. Đây là giấy tờ duy nhất sàn yêu cầu nộp vì nội dung uỷ quyền không có trong cơ sở dữ liệu quốc gia.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `principal_citizen_id` | `uuid` FK → `citizen.id` | có | — | sàn | Người uỷ quyền. |
| `agent_citizen_id` | `uuid` FK → `citizen.id` | có | — | sàn | Người được uỷ quyền. |
| `relationship` | `text` | không | — | sàn | Quan hệ tự khai, ví dụ `con gái`. |
| `scope_parcel_id` | `uuid` FK → `land_parcel.id` | không | — | sàn | Giới hạn theo một thửa đất. Rỗng nghĩa là mọi thửa của người uỷ quyền. |
| `scope_actions` | `text[]` | có | `'{submit_case,upload_document,pay_fee}'` | sàn | Hành động được uỷ quyền. Không bao giờ bao gồm `sign_contract` vì ký hợp đồng cần chữ ký số cá nhân của chính chủ. |
| `deed_document_key` | `text` | có | — | sàn | Khoá tệp văn bản uỷ quyền đã công chứng trên MinIO. Bắt buộc. |
| `deed_notary_org` | `text` | không | — | công chứng | Tổ chức công chứng đã chứng nhận. |
| `deed_signature_status` | `document_signature_status` | có | `not_applicable` | sàn | Kết quả kiểm chữ ký số của tổ chức công chứng trên tệp. |
| `valid_from` | `date` | có | — | sàn | |
| `valid_to` | `date` | có | — | sàn | Bắt buộc, uỷ quyền phải có thời hạn. |
| `status` | `delegation_status` | có | `pending_verification` | sàn | `pending_verification`, `active`, `expired`, `revoked`. |
| `verified_by` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ xác nhận văn bản uỷ quyền hợp lệ. |
| `verified_at` | `timestamptz` | không | — | sàn | Thời điểm cán bộ xác nhận văn bản uỷ quyền; có cùng lúc với `verified_by` (`chk_delegation_verified`, thêm ở `identity` V006). |
| `revoked_at` | `timestamptz` | không | — | sàn | |
| `revoke_reason` | `text` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (principal_citizen_id <> agent_citizen_id)`, `CHECK (valid_to > valid_from)`, `CHECK (NOT ('sign_contract' = ANY(scope_actions)))`, `CHECK ((verified_by IS NULL) = (verified_at IS NULL))`.

Luồng uỷ quyền (đề xuất của tài liệu, theo `QT-ID7`, `QT-ID8`): bản ghi mới có `status = pending_verification`; tệp văn bản công chứng do `document-service` lưu và trả `deed_document_key` (khoá không rời `document-service`, `QT-C11`) cùng `deed_signature_status`; cán bộ có quyền `delegation.verify` (`verification_officer`, `unit_leader`) xác nhận qua `POST /api/v1/admin/delegations/{id}/verify`, ghi `verified_by` và `verified_at` rồi chuyển `active`. Hồ sơ tạo theo uỷ quyền: `transaction_case.created_by_citizen_id` là người được uỷ quyền, `created_via_delegation_id` là uỷ quyền; dòng `case_party` thay mặt người uỷ quyền có `citizen_id` là người uỷ quyền và `delegation_id` là uỷ quyền.

### 5.10 `consent` — Đồng ý xử lý dữ liệu cá nhân

Theo Nghị định 13/2023/NĐ-CP. Phải ghi được mục đích, thời điểm đồng ý và thời điểm rút lại.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | Chủ thể dữ liệu là cá nhân. |
| `organization_id` | `uuid` FK → `organization.id` | không | — | sàn | Chủ thể dữ liệu là tổ chức. |
| `purpose` | `consent_purpose` | có | — | sàn | `case_processing` giải quyết hồ sơ giao dịch (bắt buộc để dùng sàn), `case_notification` nhận thông báo về hồ sơ, `policy_newsletter` nhận tin chính sách và quy hoạch (không bắt buộc), `price_publication` cho phép công bố giá giao dịch sau khi hoàn tất, `analytics` phục vụ phân tích tổng hợp. |
| `purpose_text` | `text` | có | — | sàn | Nguyên văn nội dung công dân đã đồng ý, lưu lại để chứng minh về sau. |
| `is_mandatory` | `boolean` | có | `false` | sàn | `true` với `case_processing`: rút lại thì không dùng được sàn, nhưng hồ sơ đã nộp vẫn lưu trữ. |
| `policy_version` | `text` | có | — | sàn | Phiên bản Thông báo xử lý dữ liệu cá nhân mà công dân đã đọc. |
| `status` | `consent_status` | có | `granted` | sàn | `granted`, `withdrawn`. |
| `granted_at` | `timestamptz` | có | `now()` | sàn | Thời điểm đồng ý. |
| `withdrawn_at` | `timestamptz` | không | — | sàn | Thời điểm rút lại. |
| `withdraw_reason` | `text` | không | — | sàn | |
| `source_ip` | `inet` | không | — | sàn | Địa chỉ IP lúc đồng ý, để chứng minh. |
| `user_agent` | `text` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK ((citizen_id IS NOT NULL) <> (organization_id IS NOT NULL))`, `CHECK (status = 'granted' OR withdrawn_at IS NOT NULL)`.

Rút lại đồng ý **không** làm xoá hồ sơ đã nộp: hồ sơ là tài liệu lưu trữ nhà nước. Rút lại chỉ áp dụng cho các mục đích không bắt buộc. Yêu cầu xoá dữ liệu của công dân ghi vào `complaint` loại `feedback` kèm nhãn riêng, không xoá trực tiếp.

### 5.11 Lịch sử mật khẩu cán bộ — đã bỏ theo D-08

Bảng lịch sử mật khẩu của bản trước đã bỏ khỏi lược đồ. `AC-067` (chặn dùng lại mật khẩu gần nhất) nay là chính sách lịch sử mật khẩu của realm cán bộ trong Keycloak ([phân quyền](06-phan-quyen.md) mục 5.4 và 5.7). Cơ sở dữ liệu nghiệp vụ của sàn không giữ giá trị băm mật khẩu nào, kể cả mật khẩu cũ.

### 5.12 `officer_second_factor` — Yếu tố thứ hai của cán bộ

Xác thực hai yếu tố bắt buộc với mọi tài khoản cán bộ, không trừ tài khoản nào (`AC-030`); Keycloak thực thi (D-08). **Khoá TOTP, khoá công khai của thiết bị và mã dự phòng nằm trong Keycloak, không nằm ở bảng này.** Bảng giữ hai thứ: siêu dữ liệu các yếu tố đã đăng ký, đồng bộ từ sự kiện quản trị của Keycloak để màn hình quản trị người dùng hiển thị được; và dấu vết mỗi lần đặt lại yếu tố thứ hai kèm xác nhận của lãnh đạo đơn vị ([phân quyền](06-phan-quyen.md) mục 5.5). Thiết kế cho nhiều phương án cùng tồn tại trên một tài khoản.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `method` | `second_factor_method` | có | — | Keycloak | `totp` ứng dụng sinh mã, `security_key` thiết bị khoá vật lý, `sms` tin nhắn gửi mã. `[CẦN CHỐT]` phương án dùng cho giai đoạn 1. |
| `status` | `second_factor_status` | có | `pending_enrollment` | Keycloak | `pending_enrollment` đang đăng ký, `active` đang dùng, `revoked` đã vô hiệu. |
| `label` | `text` | không | — | Keycloak | Nhãn thiết bị do cán bộ tự đặt. |
| `credential_ref` | `text` | không | — | Keycloak | Mã credential trong Keycloak. Không chứa khoá, không chứa dữ liệu cá nhân. Bắt buộc khi `status <> 'pending_enrollment'` (`chk_osf_material`). |
| `enrolled_at` | `timestamptz` | không | — | Keycloak | Bắt buộc khi `status = 'active'`. |
| `last_used_at` | `timestamptz` | không | — | Keycloak | |
| `revoked_at` | `timestamptz` | không | — | sàn | |
| `revoked_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Người yêu cầu đặt lại. |
| `revoke_reason` | `text` | không | — | sàn | Bắt buộc khi `status = 'revoked'`. |
| `leader_confirmed_by` | `uuid` FK → `officer.id` | không | — | sàn | Lãnh đạo đơn vị xác nhận khi quản trị hệ thống đặt lại yếu tố thứ hai cho người khác. |
| `leader_confirmed_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc `chk_osf_reset_confirmed`: khi người vô hiệu không phải chính chủ tài khoản thì phải có `leader_confirmed_by` và `leader_confirmed_at`, và người xác nhận phải khác người yêu cầu. Đây là đường đi vòng quanh biện pháp bảo vệ mạnh nhất của hệ thống nên không để một người làm một mình. `identity-service` chỉ gọi Keycloak xoá credential sau khi đã ghi được dòng thoả ràng buộc này. Chỉ mục duy nhất một phần `UNIQUE (officer_id, method) WHERE status = 'active'`.

### 5.13 Mã dự phòng dùng một lần — đã bỏ theo D-08

Bảng mã dự phòng của bản trước đã bỏ khỏi lược đồ. Nếu dùng mã dự phòng thì đó là mã dự phòng của Keycloak ([phân quyền](06-phan-quyen.md) mục 5.5); sàn không lưu giá trị băm nào của mã.

### 5.14 `officer_session` — Phiên và thiết bị của cán bộ

Nguồn dữ liệu cho nhóm chức năng 4 ở [đặc tả API](04-api.md) mục 3.20. Bảng này **không lưu giá trị token**: danh tính của phiên là `sid`, trùng claim `sid` của phiên Keycloak ([phân quyền](06-phan-quyen.md) `KC-03`); danh sách phiên đã thu hồi nằm trong Redis tới khi `exp` trôi qua. Dòng chỉ được tạo khi sàn nhận token hợp lệ đã qua hai yếu tố; các bước chưa hoàn tất (chờ yếu tố thứ hai, đăng ký yếu tố thứ hai, đổi mật khẩu) diễn ra trên trang của Keycloak trước khi có token, nên bảng không còn cột trạng thái phiên chưa hoàn tất và enum tương ứng đã bỏ theo D-08. Địa chỉ IP chỉ lưu dạng đã che tám bit cuối (`QT-SS6`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `sid` | `text` PK | có | — | Keycloak | Mã phiên Keycloak (claim `sid`), trùng với `audit_log.session_id`. |
| `officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `device_label` | `text` | có | — | sàn | Nhãn thiết bị và trình duyệt, ví dụ `Windows 11 — Chrome 142`. |
| `user_agent_hash` | `bytea` | không | — | sàn | Băm chuỗi trình duyệt để nhận ra thiết bị cũ mà không lưu dấu vết nhận dạng cá nhân. |
| `client_ip_masked` | `text` | có | — | sàn | Che tám bit cuối. **Không lưu IP dạng rõ.** |
| `client_ip_in_allowlist` | `boolean` | có | `true` | sàn | `false` thì phiên bị khoá ngay và phát sinh cảnh báo (mục 5.6 chương 06). |
| `second_factor_method` | `second_factor_method` | không | — | Keycloak | Phương án đã dùng cho phiên này, suy từ claim `amr` của token nếu Keycloak cung cấp. |
| `second_factor_at` | `timestamptz` | có | — | Keycloak | Thời điểm xác thực đủ hai yếu tố (claim `auth_time`). |
| `started_at` | `timestamptz` | có | `now()` | sàn | |
| `last_seen_at` | `timestamptz` | có | `now()` | sàn | |
| `idle_expires_at` | `timestamptz` | có | — | sàn | Hết hạn do không hoạt động. |
| `expires_at` | `timestamptz` | có | — | sàn | Hết hạn tuyệt đối. `[CẦN CHỐT]` giá trị cụ thể ở [bảo mật](09-bao-mat.md) mục 9.2. |
| `needs_review` | `boolean` | có | `false` | sàn | Đăng nhập ngoài giờ hành chính hoặc từ địa chỉ IP lạ (`AC-036`). |
| `ended_at` | `timestamptz` | không | — | sàn | |
| `end_reason` | `officer_session_end_reason` | không | — | sàn | Vì sao phiên kết thúc. Đi cùng `ended_at`. |
| `revoked_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `revoke_reason` | `text` | không | — | sàn | **Bắt buộc, không rỗng** khi `end_reason = 'revoked_by_other'` (`QT-SS2`). Thu hồi phiên của chính mình không cần lý do. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Bảng không chứa nội dung công việc cán bộ đang làm. Không bất biến: `last_seen_at` cập nhật theo mỗi yêu cầu, và phiên đã kết thúc quá thời hạn lưu bị dọn bởi tác vụ nền.

### 5.15 `officer_assigned_case_type` — Hình thức giao dịch được giao cho tài khoản

Chiều giới hạn thứ ba ở [phân quyền](06-phan-quyen.md) mục 1.4, độc lập với vai trò và với phạm vi dữ liệu. Lãnh đạo đơn vị đặt, không phải quản trị hệ thống.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `officer_id` | `uuid` FK → `officer.id` | có | — | sàn | Phần khoá chính kép. |
| `case_type` | `case_type` | có | — | sàn | Phần khoá chính kép. Mặc định khi tạo tài khoản là đủ năm hình thức, nạp bằng năm dòng. |
| `assigned_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `assigned_at` | `timestamptz` | có | `now()` | sàn | |
| `note` | `text` | không | — | sàn | |

Chỉ áp cho các hành động mang tính quyết định (`case.intake`, `case.verify.claim`, `case.eligibility.decide`, `case.approve`, `case.approve.dual`, `case.reject`). Hành động đọc không áp giới hạn này.

### 5.16 `admin_ip_allowlist` — Dải IP mạng cơ quan vào cổng quản trị

Thực hiện `AC-033` và mục 5.6 chương 06. Là dữ liệu cấu hình theo bản triển khai, không viết cứng. **Mọi thay đổi cần hai người xác nhận**, vì mở rộng dải IP là cách đơn giản nhất để vô hiệu hoá biện pháp này.

Quan hệ với hai chỗ khác lưu dải IP: khoá `system_setting` `officer_ip_allowlist` giữ nguyên để cấu hình lớp chặn ở mạng (ingress) lúc dựng bản triển khai; bảng này là **nguồn chuẩn cho lớp ứng dụng** và là nơi duy nhất có lịch sử thay đổi theo từng dải; `officer.allowed_ip_cidrs` là phần thu hẹp thêm cho một tài khoản cụ thể, không mở rộng được ra ngoài bảng này.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `cidr_range` | `cidr` | có | — | sàn | Một dải mạng. `UNIQUE` trong số dải đang hiệu lực. |
| `label` | `text` | có | — | sàn | Tên nơi dùng dải này, ví dụ `Mạng nội bộ Sở`, `Điểm tiếp nhận khu vực I`. |
| `is_active` | `boolean` | có | `true` | sàn | |
| `requested_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `approved_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | Ràng buộc buộc khác `requested_by_officer_id`. |
| `effective_from` | `timestamptz` | có | `now()` | sàn | |
| `effective_to` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 5.17 `admin_ip_allowlist_history` — Lịch sử thay đổi dải IP

Bảng bất biến: chỉ `INSERT` và `SELECT`, trigger `trg_aiah_immutable` chặn `UPDATE` và `DELETE`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `allowlist_id` | `uuid` | có | — | sàn | Dải bị thay đổi. Không đặt khoá ngoài để lịch sử vẫn còn khi dòng dải đã bị xoá. |
| `change_action` | `text` | có | — | sàn | `add`, `update`, `deactivate`, `reactivate`. |
| `cidr_range_before`, `cidr_range_after` | `cidr` | không | — | sàn | Giá trị trước và sau. |
| `is_active_before`, `is_active_after` | `boolean` | không | — | sàn | |
| `reason` | `text` | có | — | sàn | Không rỗng. |
| `changed_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `approved_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | Ràng buộc buộc khác `changed_by_officer_id`. |
| `changed_at` | `timestamptz` | có | `now()` | sàn | |
| `audit_log_id` | `uuid` | không | — | sàn | Bản ghi nhật ký kiểm toán tương ứng. Không đặt khoá ngoài vì `audit_log` là bảng phân vùng có khoá chính kép. |

### 5.18 `access_review` — Đợt rà soát quyền định kỳ

Thêm ở task T2.C3 (`../db/identity/migrations/V004__access_review.sql`), đề xuất của tài liệu cho `AC-034` và [màn hình](07-man-hinh.md) A-08 (bảng endpoint còn thiếu của cổng quản trị, mục 3). Tài khoản đã rà soát trong đợt là tài khoản `active` trong phạm vi có `officer.last_access_review_at` từ ngày mở đợt trở đi, nên không cần bảng dòng con.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `scope_kind` | `text` | có | — | sàn | `city` toàn thành phố, `branch` một chi nhánh. |
| `registry_branch_id` | `uuid` FK → `registry_branch.id` | không | — | sàn | Bắt buộc khi `scope_kind = 'branch'`, rỗng khi `city` (`chk_ar_scope`). |
| `opened_by` | `uuid` FK → `officer.id` | có | — | sàn | |
| `opened_at` | `timestamptz` | có | `now()` | sàn | |
| `due_date` | `date` | có | — | sàn | Không trước ngày mở (`chk_ar_due`). |
| `note` | `text` | không | — | sàn | |
| `status` | `text` | có | `open` | sàn | `open`, `closed`. |
| `closed_by`, `closed_at` | | không | — | sàn | Bắt buộc khi `status = 'closed'` (`chk_ar_closed`). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `uq_access_review_open`: mỗi phạm vi một đợt đang mở.

Quy tắc đánh dấu và đóng đợt (task T2.C5, báo cáo T2.2d, đề xuất của tài liệu, không đổi lược đồ): `POST /api/v1/admin/users/{id}/access-review` ghi `officer.last_access_review_at` = ngày hiện tại theo `Asia/Ho_Chi_Minh` cho tài khoản thuộc phạm vi một đợt đang mở, người đánh dấu khác người được đánh dấu (tự đánh dấu chính mình trả `403 PERMISSION_DENIED`, [API](04-api.md) mục 1.5); `outcome` (`confirmed`, `adjusted`) và mã đợt ghi ở `details` của `audit_log` (`user.review.mark`), không có bảng dòng con. `POST /api/v1/admin/access-reviews/{id}/close` đặt `status = 'closed'`, `closed_by`, `closed_at`; ghi chú đóng đợt (bắt buộc khi còn tài khoản chưa rà soát) ở `details` của `audit_log` (`user.review.close`). Cả hai dùng mã quyền `user.review.open`.

---

## 6. Nhóm hồ sơ giao dịch

### 6.1 Máy trạng thái hồ sơ

Quy trình nghiệp vụ 7 bước được thể hiện trên giao diện thành 8 bước. Bảng dưới đây là ánh xạ chính thức giữa bước hiển thị, giá trị `case_state` và thời hạn.

**Một tập `case_state` chung cho cả năm hình thức giao dịch.** Enum không có giá trị riêng theo hình thức; khác biệt nằm ở đường đi, quyết định bởi `transaction_case.case_type`. Bảng và sơ đồ dưới đây là đường của `transfer`. Bốn hình thức còn lại bỏ bước 4 và bước 5, nên không đi qua `deposit_held` và không sinh `listing`; với các hình thức đó, `published` có nghĩa là **đã duyệt, chờ công chứng**. Đường đi của từng hình thức ở [chương nghiệp vụ](01-nghiep-vu.md) mục 3.5.

| Bước hiển thị | `case_state` | Đơn vị xử lý | Thời hạn |
|---|---|---|---|
| 1. Nháp | `draft` | Công dân | Không có |
| 2. Gửi duyệt | `submitted` | Chờ Ủy ban nhân dân cấp xã tiếp nhận | 1 ngày làm việc |
| 2. Đã tiếp nhận | `received` | Đã tiếp nhận, chờ phân công | Trong cùng 1 ngày làm việc |
| 3. Xác thực pháp lý | `verifying` | Cán bộ xác thực tại chi nhánh Văn phòng Đăng ký đất đai | 3 ngày làm việc |
| 3b. Chờ lãnh đạo duyệt | `pending_leader_approval` | Lãnh đạo đơn vị, chỉ khi giá trị vượt ngưỡng | `[CẦN CHỐT]` thời hạn riêng cho bước duyệt hai cấp — Văn phòng Đăng ký đất đai trả lời |
| 4. Đăng sàn | `published` | Hệ thống công bố tin | 1 ngày làm việc |
| 5. Đặt cọc | `deposit_held` | Công dân nộp cọc, giữ tại Kho bạc | Giữ 30 ngày |
| 6. Ký hợp đồng | `contract_signing` | Tổ chức công chứng | `[CẦN CHỐT]` 7 ngày là số hiển thị trên giao diện công dân nhưng chưa có trong danh mục thời hạn đã chốt — Văn phòng Đăng ký đất đai xác nhận |
| 7. Đăng bộ, sang tên | `registering` | Chi nhánh Văn phòng Đăng ký đất đai | 10 ngày làm việc |
| 8. Hoàn tất | `completed` | — | Trạng thái cuối |
| Chờ bổ sung | `awaiting_supplement` | Công dân | 15 ngày, dừng đếm thời hạn xử lý |
| Tạm dừng | `suspended` | Cán bộ, do tranh chấp hoặc ngăn chặn | Dừng đếm thời hạn xử lý |
| Từ chối | `rejected` | — | Trạng thái cuối, khiếu nại trong 30 ngày |
| Trả lại | `returned` | — | Trạng thái cuối, do quá hạn bổ sung |
| Thu hồi | `cancelled` | Công dân tự thu hồi. Thu hồi từ `draft` là chắc chắn; các trạng thái khác được thu hồi `[CẦN CHỐT: CC-119]` (từ `deposit_held` theo `CC-30`) | Trạng thái cuối |

```mermaid
stateDiagram-v2
  [*] --> draft
  draft --> submitted: công dân gửi
  draft --> cancelled: công dân thu hồi
  submitted --> received: cán bộ tiếp nhận
  submitted --> cancelled: công dân thu hồi [CẦN CHỐT CC-119]
  submitted --> awaiting_supplement: thiếu thành phần hồ sơ
  submitted --> rejected: không thuộc thẩm quyền
  received --> verifying: phân công cán bộ xác thực
  verifying --> awaiting_supplement: yêu cầu bổ sung
  verifying --> rejected: không đủ điều kiện
  verifying --> pending_leader_approval: giá trị vượt ngưỡng
  verifying --> published: duyệt
  pending_leader_approval --> published: lãnh đạo duyệt
  pending_leader_approval --> verifying: lãnh đạo trả lại [CẦN CHỐT CC-120]
  pending_leader_approval --> rejected: lãnh đạo từ chối [CẦN CHỐT CC-120]
  awaiting_supplement --> verifying: công dân nộp bổ sung [CẦN CHỐT CC-122]
  awaiting_supplement --> submitted: nộp bổ sung từ bước tiếp nhận [CẦN CHỐT CC-122]
  awaiting_supplement --> returned: quá 15 ngày không phản hồi
  published --> deposit_held: bên nhận nộp cọc
  published --> contract_signing: thanh toán ngoài sàn
  published --> cancelled: công dân rút trước khi có cọc [CẦN CHỐT CC-119]
  deposit_held --> contract_signing: hai bên đến công chứng
  deposit_held --> cancelled: rút trước công chứng [CẦN CHỐT CC-30]
  contract_signing --> registering: hợp đồng đã công chứng
  registering --> completed: cấp Giấy chứng nhận mới
  registering --> rejected: iLIS từ chối biến động
  submitted --> suspended: ngăn chặn hoặc tranh chấp
  received --> suspended: ngăn chặn hoặc tranh chấp
  verifying --> suspended: ngăn chặn hoặc tranh chấp
  pending_leader_approval --> suspended: ngăn chặn hoặc tranh chấp
  awaiting_supplement --> suspended: ngăn chặn hoặc tranh chấp
  published --> suspended: ngăn chặn hoặc tranh chấp
  deposit_held --> suspended: ngăn chặn hoặc tranh chấp
  contract_signing --> suspended: ngăn chặn hoặc tranh chấp
  registering --> suspended: ngăn chặn hoặc tranh chấp
  suspended --> verifying: đã gỡ ngăn chặn [CẦN CHỐT CC-121]
  suspended --> rejected: xác định không đủ điều kiện
  completed --> [*]
  rejected --> [*]
  returned --> [*]
  cancelled --> [*]
```

`submitted → awaiting_supplement` (không phải `submitted → returned`): thiếu thành phần hồ sơ khi tiếp nhận là yêu cầu bổ sung. `returned` chỉ có một đường vào là `awaiting_supplement` quá 15 ngày không phản hồi, đúng định nghĩa ở bảng trên và ở [nghiệp vụ](01-nghiep-vu.md) mục 3.1; sửa ở task T1.C3 cho khớp bảng chuyển trạng thái chương 01 mục 3.2.

Đối chiếu với [nghiệp vụ](01-nghiep-vu.md) mục 3.2–3.3 ở task T1.C4: mọi cạnh trong sơ đồ trên hoặc có ở cả hai chương, hoặc gắn mã `CẦN CHỐT`. Bốn cạnh có căn cứ, đã thêm: `submitted → rejected` và `registering → rejected` (định nghĩa `rejected` ở chương 01 mục 3.1 là "bước 2, 3 hoặc 7"; ngoại lệ của bước 2 ở chương 01 mục 1); `published → contract_signing` (thanh toán ngoài sàn, ngoại lệ của bước 5 ở chương 01 mục 1); `→ suspended` từ **mọi** trạng thái mở (định nghĩa hồ sơ mở ở mục 6.14 cộng `BR-030`: mọi hồ sơ đang mở của thửa đất bị ngăn chặn đều tạm dừng). Ba chỗ là lựa chọn nghiệp vụ chưa ai quyết, vẽ cả hai phương án và đánh dấu:

- `[CẦN CHỐT: CC-120]` Lãnh đạo đơn vị ở `pending_leader_approval` được trả lại (`→ verifying`), từ chối trực tiếp (`→ rejected`), hay cả hai.
- `[CẦN CHỐT: CC-121]` Gỡ tạm dừng về `verifying` (như sơ đồ) hay về trạng thái trước khi tạm dừng (như bảng chương 01 mục 3.2).
- `[CẦN CHỐT: CC-122]` Nộp bổ sung xong khi yêu cầu bổ sung phát sinh lúc tiếp nhận: quay về `submitted` để tiếp nhận lại, hay đi thẳng `verifying` (bỏ qua `received`).

Ai trả lời cả ba: Văn phòng Đăng ký đất đai thành phố ([việc cần chốt](12-viec-can-chot.md)).

`[CẦN CHỐT: CC-119]` Tập trạng thái công dân được rút hồ sơ: chương này và chương 01 nói khác nhau. Các đường vào `cancelled` đánh dấu trên sơ đồ là chưa chốt; đề xuất của tài liệu cho tới khi có trả lời ở [việc cần chốt](12-viec-can-chot.md) `CC-119`: chỉ mở `draft → cancelled` và `published → cancelled` (hai đường cả hai chương cùng có), tập trạng thái được rút để trong cấu hình. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

Quy tắc: mọi chuyển trạng thái đi qua `CaseStateMachine.transition()`, ghi `transaction_case`, `case_state_history` và `outbox_event` (sự kiện nghiệp vụ cùng sự kiện `audit.entry_recorded` mang bản ghi kiểm toán) trong **một** giao dịch cơ sở dữ liệu. `transaction-service` không ghi thẳng `audit_log`: bảng đó thuộc schema `blockchain`, `blockchain-service` ghi khi tiêu thụ sự kiện (mục 10.1). Chuyển trạng thái không có trong sơ đồ trên bị từ chối với mã lỗi `CASE_INVALID_TRANSITION`.

### 6.2 `transaction_case` — Hồ sơ giao dịch

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_code` | `text` | có | — | sàn | Mã hồ sơ, `UNIQUE`, theo quy tắc mục 2.2. |
| `case_type` | `case_type` | có | — | sàn | Hình thức giao dịch: `transfer` chuyển nhượng, `gift` tặng cho, `mortgage` thế chấp, `inheritance` thừa kế, `lease` cho thuê. **Cả năm giá trị đều thuộc giai đoạn 1.** Giá trị này quyết định đường đi qua `case_state`, danh mục giấy tờ bắt buộc, bảng chi tiết nào phải có, và cặp vai bắt buộc trong `case_party`. |
| `state` | `case_state` | có | `draft` | sàn | Trạng thái hiện tại. |
| `step_no` | `smallint` | có | `1` | sàn | Bước hiển thị 1 đến 8. Dẫn xuất từ `state`, lưu để truy vấn nhanh và để biểu đồ phân bố theo bước. |
| `parcel_id` | `uuid` FK → `land_parcel.id` | có | — | sàn | Thửa đất giao dịch. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Phường, xã nơi có đất. Sao từ `land_parcel` lúc tạo hồ sơ để bộ lọc phạm vi dữ liệu không phải join. |
| `admin_unit_provisional` | `boolean` | có | `false` | sàn | `true` khi thửa đất chưa xác định được phường, xã mới (hàng đợi `e_addr_unresolved`): `admin_unit_code` chỉ là mã gắn tạm suy từ bản đồ chuyển đổi ([phân quyền](06-phan-quyen.md) `AC-002`). Thêm ở task T1.C1. |
| `admin_unit_candidate_codes` | `text[]` | không | — | sàn | Mọi phường, xã ứng viên khi địa bàn tạm. Cán bộ của **mọi** đơn vị trong danh sách đều thấy hồ sơ, ở lớp 1 (bộ lọc truy vấn) và lớp 2 (chính sách hàng, mục 2.7). Rỗng khi `admin_unit_provisional = false`. Thêm ở task T1.C1. |
| `registry_branch_id` | `uuid` FK → `registry_branch.id` | không | — | sàn | Chi nhánh phụ trách, xác định tự động theo `registry_branch_coverage`. |
| `declared_price_vnd` | `numeric(18,0)` | không | — | sàn | Giá các bên khai báo, đồng. Bắt buộc trước khi `submit`. |
| `declared_price_per_m2` | `numeric(18,0)` | không | — | sàn | Đơn giá khai, dẫn xuất `declared_price_vnd / land_parcel.area_m2`. |
| `reference_price_vnd` | `numeric(18,0)` | không | — | sàn | Giá tham chiếu nhà nước tại thời điểm nộp, bằng giá bảng nhân hệ số K nhân diện tích. Chốt tại thời điểm nộp, không tính lại khi bảng giá đổi. |
| `reference_price_period_id` | `uuid` | không | — | sàn | Kỳ bảng giá đã dùng để tính `reference_price_vnd`. |
| `price_deviation_pct` | `numeric(7,2)` | không | — | sàn | Chênh lệch phần trăm giữa giá khai và giá tham chiếu. Số dương là cao hơn bảng giá. |
| `payment_mode` | `text` | không | — | sàn | `through_platform` chuyển khoản qua sàn (giữ cọc tại Kho bạc), `direct_transfer` chuyển khoản trực tiếp, `other_agreement` thoả thuận khác. |
| `publish_listing` | `boolean` | có | `true` | sàn | Công dân có chọn đăng tin công khai hay không. |
| `allow_price_publication` | `boolean` | có | `false` | sàn | Cho phép công bố giá giao dịch sau khi hoàn tất, không kèm thông tin cá nhân. Liên kết `consent` mục đích `price_publication`. |
| `show_phone_on_listing` | `boolean` | có | `false` | sàn | Hiển thị số điện thoại trên tin đăng. |
| `submitted_at` | `timestamptz` | không | — | sàn | Thời điểm công dân gửi hồ sơ. |
| `received_at` | `timestamptz` | không | — | sàn | Thời điểm cơ quan tiếp nhận. |
| `verified_at` | `timestamptz` | không | — | sàn | Thời điểm xác thực pháp lý xong. |
| `published_at` | `timestamptz` | không | — | sàn | |
| `completed_at` | `timestamptz` | không | — | sàn | |
| `rejected_at` | `timestamptz` | không | — | sàn | Mốc bắt đầu đếm 30 ngày khiếu nại. |
| `current_step_due_at` | `timestamptz` | không | — | sàn | Hạn xử lý của bước hiện tại, tính theo lịch ngày làm việc. |
| `sla_paused_seconds` | `bigint` | có | `0` | sàn | Tổng thời gian ở `awaiting_supplement` và `suspended`, không tính vào thời hạn xử lý. |
| `sla_breached` | `boolean` | có | `false` | sàn | Đã vượt thời hạn bước hiện tại. Job `case_sla_monitor` cập nhật. |
| `sla_breach_days` | `integer` | không | — | sàn | Số ngày làm việc vượt hạn, hiển thị `Quá 6 ngày`. |
| `total_elapsed_days` | `integer` | không | — | sàn | Tổng thời gian hồ sơ, hiển thị `20 ngày / 30 ngày toàn trình`. |
| `requires_two_level_approval` | `boolean` | có | `false` | sàn | `true` khi `declared_price_vnd` vượt ngưỡng `two_level_approval_vnd`. |
| `leader_approved_by` | `uuid` FK → `officer.id` | không | — | sàn | Lãnh đạo đơn vị đã duyệt thêm. |
| `leader_approved_at` | `timestamptz` | không | — | sàn | |
| `notary_organization_name` | `text` | không | — | công chứng | Tổ chức công chứng, ví dụ `Văn phòng công chứng Ninh Kiều`. |
| `notarized_contract_no` | `text` | không | — | công chứng | Số hợp đồng công chứng. |
| `notarized_at` | `timestamptz` | không | — | công chứng | |
| `new_certificate_id` | `uuid` FK → `certificate.id` | không | — | sàn | Giấy chứng nhận mới cấp ở bước 7. |
| `current_certificate_id` | `uuid` FK → `certificate.id` | không | — | sàn | Đề xuất của tài liệu (task T3.C3, `shared` V005). Giấy chứng nhận hiện có (`status = issued`) của thửa lúc lập hồ sơ, `transaction-service` ghi một lần khi tạo hồ sơ từ `LandParcelService.GetParcel`; thửa không có đúng một giấy `issued` thì null. Đã ghi thì không đổi, không xoá (`trg_case_current_certificate_immutable_upd`). Dùng để kiểm `same_as_current` của `new_certificate_id` ([API](04-api.md) `QT-F15a`). Hồ sơ lập trước V005 có cột null. |
| `is_partial` | `boolean` | có | `false` | sàn | Hồ sơ chỉ ràng buộc một phần thửa đất. Giai đoạn 1 chỉ `mortgage` và `lease` được là hồ sơ một phần. Cột để ở bảng này chứ không ở bảng chi tiết vì trigger kiểm tương thích đọc nó mà không join. |
| `partial_area_m2` | `numeric(14,2)` | không | — | sàn | Diện tích phần bị ràng buộc. Bắt buộc khi `is_partial = true`. |
| `partial_description` | `text` | không | — | sàn | Mô tả vị trí phần đó và căn cứ xác định (trích đo, bản vẽ kèm hợp đồng). Bắt buộc khi `is_partial = true` (`BR-083`). |
| `created_by_citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | Công dân tạo hồ sơ. |
| `created_via_delegation_id` | `uuid` FK → `delegation.id` | không | — | sàn | Uỷ quyền dùng để tạo hồ sơ khi người tạo là người được uỷ quyền (đề xuất của tài liệu; xem mục 5.9). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (declared_price_vnd IS NULL OR declared_price_vnd > 0)`, `CHECK (state <> 'draft' OR submitted_at IS NULL)`, `CHECK (state <> 'rejected' OR rejected_at IS NOT NULL)`, `CHECK (step_no BETWEEN 1 AND 8)`, `CHECK (case_code ~ '^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$')`.

Ba ràng buộc thêm theo phạm vi năm hình thức giao dịch:

| Ràng buộc | Nội dung | Quy tắc nghiệp vụ |
|---|---|---|
| `chk_case_partial` | `is_partial = true` buộc có `partial_area_m2 > 0` và `partial_description` không rỗng | `BR-083` |
| `chk_case_partial_type` | `is_partial = true` chỉ cho `case_type IN ('mortgage','lease')` | mục 1 của [chương nghiệp vụ](01-nghiep-vu.md) |
| `chk_case_publish_listing` | `publish_listing = true` chỉ cho `case_type = 'transfer'` | `BR-088` |

Ràng buộc Giấy chứng nhận (task T3.C3, `shared` V005, đề xuất của tài liệu): `chk_case_new_certificate_differs` — `new_certificate_id` khác `current_certificate_id` khi cả hai có giá trị.

Ràng buộc địa bàn tạm (task T1.C1): `chk_case_provisional_unit` — hoặc `admin_unit_provisional = false` và `admin_unit_candidate_codes IS NULL`, hoặc `admin_unit_provisional = true`, danh sách ứng viên có ít nhất hai phần tử, không phần tử rỗng, và chứa `admin_unit_code`. Chỉ mục GIN một phần `idx_case_provisional_units` trên `admin_unit_candidate_codes` khi `admin_unit_provisional = true`. Theo `AC-002`, mọi lượt xem hồ sơ địa bàn tạm đều ghi nhật ký; việc đó ở tầng ứng dụng.

Lưu ý khi hiện thực: `publish_listing` có mặc định `true` nên tầng ứng dụng phải đặt `false` tường minh khi tạo hồ sơ của bốn hình thức còn lại; cố tình để mặc định sẽ bị cơ sở dữ liệu chặn ngay lúc chèn. Đây là chủ ý: sai sót thấy ngay chứ không âm thầm sinh tin rao bán cho một hồ sơ thế chấp.

Giá tham chiếu nhà nước (giá bảng nhân hệ số K nhân diện tích) là **thông tin tham khảo, không phải cơ sở pháp lý cho giao dịch**. Giao diện phải nói rõ. Giai đoạn 1 **không có** khoảng giá do mô hình học máy đưa ra: năm cột `ai_valuation_*` của bản thảo trước đã được gỡ khỏi bảng này theo quyết định tách ba khối AI sang giai đoạn sau. Nếu giai đoạn sau làm định giá tự động thì kết quả phải nằm ở bảng riêng của khối đó, không nhồi vào hồ sơ giao dịch, để không ai nhầm nó là một phần của quyết định hành chính.

### 6.3 `case_party` — Các bên tham gia hồ sơ

Một bảng dùng chung cho cả năm hình thức giao dịch; mỗi hình thức có cặp vai riêng, xem `role` dưới đây. Bảng **đỡ được thừa kế nhiều người nhận**: nhiều dòng cùng `case_id` và cùng `role = 'heir'` là hợp lệ, nên mỗi người nhận là một dòng. Từ task T3.C2 (`transaction` V009, đề xuất của tài liệu; mã `T3.4-PARTY-UNIQUE`) `uq_case_party` cũ (khoá `COALESCE(citizen_id, <uuid 0>)`, gộp mọi dòng chưa gắn công dân cùng vai thành một khoá, nên hai người thừa kế chưa đăng nhập sàn không ghi được cùng lúc) được thay bằng bốn chỉ mục duy nhất một phần trên `(case_id, role, …)`: `uq_case_party_citizen` theo `citizen_id` khi có; `uq_case_party_nid` theo `national_id_hash` khi có, **kể cả** dòng đã gắn công dân (một người không đứng hai dòng cùng vai); `uq_case_party_org` theo `organization_id` khi không có băm; `uq_case_party_unknown` cho dòng không có cả ba (một dòng mỗi vai, như cũ). Phần nhận của từng người ghi ở `share_pct` hoặc `share_area_m2`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `role` | `case_party_role` | có | — | sàn | Vai trong hồ sơ. Dùng cho mọi hình thức: `co_owner` đồng sử dụng, `delegate` người được uỷ quyền, `notary_office` tổ chức công chứng. Theo hình thức: `transfer` dùng `transferor` và `transferee`; `gift` dùng `donor` và `donee`; `inheritance` dùng `decedent` (người để lại di sản) và một hoặc nhiều `heir`; `mortgage` dùng `mortgagor` và `mortgagee` (tổ chức tín dụng, `party_kind = 'organization'`); `lease` dùng `lessor` và `lessee`. |
| `party_kind` | `party_kind` | có | `citizen` | sàn | |
| `citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | Với hồ sơ tạo theo uỷ quyền, dòng thay mặt người uỷ quyền có `citizen_id` là người uỷ quyền và `delegation_id` là uỷ quyền (đề xuất của tài liệu; xem mục 5.9). |
| `organization_id` | `uuid` FK → `organization.id` | không | — | sàn | |
| `full_name` | `text` | có | — | VNeID | Họ tên hoặc tên tổ chức tại thời điểm nộp hồ sơ. Chốt lại trong hồ sơ, không đổi khi người dùng đổi tên về sau. |
| `national_id_enc` | `bytea` | không | — | VNeID | |
| `national_id_hash` | `bytea` | không | — | sàn | |
| `national_id_masked` | `text` | không | — | sàn | |
| `residence_admin_unit_code` | `text` FK → `admin_unit.code` | không | — | VNeID | Nơi cư trú ở mức phường, xã. |
| `phone_masked` | `text` | không | — | sàn | |
| `vneid_verified` | `boolean` | có | `false` | sàn | Đã xác thực VNeID. |
| `vneid_verified_at` | `timestamptz` | không | — | sàn | |
| `vneid_session_ref` | `text` | không | — | sàn | Mã phiên xác thực VNeID, lưu để truy vết, không lưu dữ liệu sinh trắc. |
| `owner_match_status` | `text` | có | `pending` | sàn | `matched` khớp chủ sử dụng trên Giấy chứng nhận và Cơ sở dữ liệu quốc gia về dân cư, `name_mismatch`, `not_owner`, `pending`. |
| `marital_status_note` | `text` | không | — | sàn | Ghi chú tình trạng hôn nhân phục vụ xác thực, nếu cán bộ cần. Không lưu bản sao giấy tờ ngoài `case_document`. |
| `share_pct` | `numeric(7,4)` | không | — | sàn | Tỷ lệ phần nhận, phần trăm. Dùng cho thừa kế nhiều người nhận và tặng cho một phần. Tổng của mọi dòng vai `heir` trong một hồ sơ phải bằng đúng 100 (`BR-081`). |
| `share_area_m2` | `numeric(14,2)` | không | — | sàn | Phần nhận tính bằng diện tích, khi các bên chia theo diện tích thay vì theo tỷ lệ. Khi đó tổng phải bằng `land_parcel.area_m2`. Chọn cách chia bằng `case_inheritance_detail.share_mode`. |
| `relation_to_subject` | `text` | không | — | sàn | Quan hệ với người để lại di sản hoặc với bên tặng cho, phục vụ xét miễn thuế thu nhập cá nhân. `[CẦN CHỐT]` danh mục quan hệ được miễn — cơ quan thuế trả lời. |
| `delegation_id` | `uuid` FK → `delegation.id` | không | — | sàn | Uỷ quyền mà bên này dùng; với hồ sơ tạo theo uỷ quyền, dòng thay mặt người uỷ quyền có `citizen_id` là người uỷ quyền và `delegation_id` là uỷ quyền (đề xuất của tài liệu). |
| `signed_at` | `timestamptz` | không | — | sàn | Thời điểm bên này ký số. |
| `is_minor`, `resides_abroad` | `boolean` | không | — | dân cư, sàn | Người chưa đủ 18 tuổi (hệ thống suy từ ngày sinh trong dữ liệu dân cư), người đang ở nước ngoài (công dân khai): cờ để cán bộ xét riêng (artboard `SubmitInheritance`), không chặn gửi. Null là chưa biết. Thêm ở task T3.C2, đề xuất. |
| `tax_code`, `representative_name`, `head_office_address` | `text` | không | — | sàn | Bên là tổ chức: mã số doanh nghiệp, người đại diện theo pháp luật, địa chỉ trụ sở (artboard `SubmitLease`); đối chiếu Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp khi có đầu nối (`CC-20`). Bên là cá nhân thì để trống (`chk_party_org_fields`). Thêm ở task T3.C2, đề xuất. |
| `citizen_linked_at` | `timestamptz` | không | — | sàn | Thời điểm `citizen_id` được gắn. Thêm ở task T3.C1 (`transaction` V008), đề xuất, [nghiệp vụ](01-nghiep-vu.md) mục 3.6. |
| `citizen_link_method` | `text` | không | — | sàn | `creator` (người lập hồ sơ tự là bên này) hoặc `national_id_hash_match` (công dân đăng nhập VNeID có băm số định danh khớp, [API](04-api.md) `QT-C19`). Cùng có hoặc cùng rỗng với `citizen_linked_at`, có thì phải có `citizen_id`. Chỉ mục `idx_party_unlinked_hash` tìm dòng chưa gắn theo băm. Chờ `CC-204`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (case_id, role, COALESCE(citizen_id, '00000000-0000-0000-0000-000000000000'))` — cho nhiều dòng cùng vai khi khác người, chặn trùng người trong cùng một vai; `CHECK (party_kind = 'organization' OR citizen_id IS NOT NULL OR full_name IS NOT NULL)`; `CHECK (share_pct IS NULL OR (share_pct > 0 AND share_pct <= 100))`; `CHECK (share_area_m2 IS NULL OR share_area_m2 > 0)`.

Tổng phần nhận không đặt được thành `CHECK` vì là ràng buộc giữa nhiều dòng, nên kiểm bằng hai trigger: `trg_heir_share_total` chạy ở mức câu lệnh sau mỗi lần thêm hoặc sửa bên tham gia của hồ sơ đã gửi, và `trg_case_submit_requirements` chạy đúng lúc hồ sơ chuyển từ `draft` sang `submitted`. Trigger thứ hai cũng kiểm cặp vai bắt buộc theo `case_type` và kiểm bảng chi tiết tương ứng đã có.

### 6.4 `case_document` — Giấy tờ kèm theo hồ sơ

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `document_type_code` | `text` FK → `document_type.code` | có | — | sàn | |
| `version_no` | `integer` | có | `1` | sàn | Phiên bản tài liệu nghiệp vụ (v1, v2). Khác với cột `version` khoá lạc quan. |
| `supersedes_id` | `uuid` FK → `case_document.id` | không | — | sàn | Bản ghi bị thay thế bởi phiên bản này. |
| `file_name` | `text` | có | — | sàn | Tên tệp gốc, ví dụ `GCN_BT456789.pdf`. |
| `storage_key` | `text` | có | — | sàn | Khoá đối tượng trên MinIO. Không bao giờ trả về client; client dùng presigned URL. |
| `mime_type` | `text` | có | — | sàn | |
| `size_bytes` | `bigint` | có | — | sàn | |
| `sha256` | `bytea` | có | — | sàn | Băm nội dung tệp, dùng để chống trùng và để chứng minh toàn vẹn. |
| `signature_status` | `document_signature_status` | có | `not_applicable` | sàn | `valid` hợp lệ, `invalid` không hợp lệ, `expired` chứng thư hết hạn, `not_applicable` tệp không có chữ ký số. |
| `signature_info` | `jsonb` | có | `'{}'` | sàn | Chủ thể chứng thư, tổ chức cấp, hiệu lực, thời điểm ký, kết quả kiểm CRL hoặc OCSP. |
| `ocr_confidence` | `numeric(5,2)` | không | — | sàn | **Giai đoạn sau.** Độ tin cậy bóc tách văn bản. Giai đoạn 1 luôn rỗng: khối xác thực hồ sơ tự động đã ngoài phạm vi giai đoạn 1, xem [tổng quan](00-tong-quan.md) mục 2.2. |
| `ocr_extracted` | `jsonb` | không | — | sàn | **Giai đoạn sau.** Trường đã bóc tách. Giai đoạn 1 luôn rỗng; không được dùng làm căn cứ cho quyết định của cán bộ. |
| `review_status` | `document_review_status` | có | `pending` | sàn | `pending`, `accepted`, `rejected`, `resubmit_required`. |
| `review_note` | `text` | không | — | sàn | |
| `reviewed_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `reviewed_at` | `timestamptz` | không | — | sàn | |
| `supplement_request_id` | `uuid` FK → `supplement_request.id` | không | — | sàn | Nếu tệp nộp theo một yêu cầu bổ sung. |
| `uploaded_by_citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | |
| `uploaded_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Khi cán bộ nhập hộ tại quầy. |
| `uploaded_at` | `timestamptz` | có | `now()` | sàn | |
| `withdrawn_at` | `timestamptz` | không | — | sàn | Thời điểm công dân rút giấy tờ (`DELETE /cases/{id}/documents/{doc_id}`). Dòng và tệp giữ lại; thêm ở task T2.C2, đề xuất của tài liệu. |
| `withdrawn_by_citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | Công dân rút. Có khi và chỉ khi có `withdrawn_at`. |
| `destroyed_at` | `timestamptz` | không | — | sàn | Thời điểm tệp bị tiêu huỷ theo quyết định ở `retention_due_item` (mục 10.15). Dòng giữ lại làm dấu vết, tệp đã xoá khỏi kho đối tượng; đường tải trả `410 DOCUMENT_DESTROYED` ([đặc tả API](04-api.md) `QT-RT11`). Thêm ở task T4.C1 (`document` V007), đề xuất của tài liệu. |
| `destroyed_by_due_item_id` | `uuid` FK → `retention_due_item.id` | không | — | sàn | Mục đến hạn mang quyết định tiêu huỷ. Có khi và chỉ khi có `destroyed_at`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (case_id, document_type_code, version_no)`, `CHECK (size_bytes > 0)`, `chk_doc_withdrawn` (`withdrawn_at` và `withdrawn_by_citizen_id` cùng có hoặc cùng rỗng), `chk_doc_destroyed` (`destroyed_at` và `destroyed_by_due_item_id` cùng có hoặc cùng rỗng). Trigger `trg_case_document_withdrawn` chặn bỏ rút và đổi người rút; `trg_case_document_destroyed` chặn bỏ hoặc đổi dấu tiêu huỷ (T4.C1).

Đầu chuỗi phiên bản (task T2.C2, sửa lỗi): chính sách hàng cho công dân chỉ mở tệp chính người đó tải, nên bên thứ hai của cùng hồ sơ không thấy phiên bản của bên kia và tính sai `version_no`. Hàm `document.case_document_version_head(case_id, document_type_code)` (`SECURITY DEFINER`, chủ `gddd_integrity`, chỉ `svc_document` gọi được, phiên phải có ngữ cảnh) trả `latest_id`, `latest_version_no`, `next_version_no` của mọi phiên bản, kể cả bản đã rút, không trả cột nội dung nào. `document-service` dùng hàm này để đặt `version_no` và `supersedes_id`. Lý do chọn hàm thay vì mở chính sách đọc cho mọi bên: `db/document/migrations/V003__version_head_withdraw.sql`.

`[CẦN CHỐT]` `CC-151`: thêm `admin_unit_code` (chép từ hồ sơ khi tạo) để lọc theo địa bàn ở tầng cơ sở dữ liệu, hay giữ lọc địa bàn ở lớp 1 (`CẦN CHỐT: T1.C1-DOC-SCOPE`).

### 6.4a `officer_signature_verification` — Lần kiểm chữ ký số cá nhân của cán bộ

Thêm ở task T2.C8 (`../db/document/migrations/V004__officer_signature_verification.sql`, schema `document`), **đề xuất của tài liệu**, từ báo cáo T2.5d (`CẦN CHỐT: T2.5d-JCS-STORAGE`). Chỗ lưu chuỗi JCS của đối tượng được ký mà [bảo mật](09-bao-mat.md) mục 9.4a (cột "Lưu") và mục 9.3 nguyên tắc 2 yêu cầu. Chọn bảng trong cơ sở dữ liệu thay cho kho đối tượng vì bản ghi nhỏ, phải tra theo `signature_id`, người ký và đối tượng, và giữ được bất biến cùng chính sách hàng ở tầng cơ sở dữ liệu. Không ghi chuỗi JCS vào `audit_log.details` vì thân yêu cầu có thể chứa dữ liệu cá nhân.

`document-service` ghi **mọi** lần `DocumentService.VerifySignature` có `signed_object` và đi tới kết luận, hợp lệ và không hợp lệ (kể cả `digest_mismatch`): lần không hợp lệ là dấu vết của chữ ký giả hoặc client tính sai. Không ghi lần sai đầu vào (`INVALID_ARGUMENT`), lần không có kết luận (`UNAVAILABLE`) và lần không có `signed_object`. Ghi trước khi trả phản hồi; không ghi được thì trả `UNAVAILABLE`, bên gọi không thực hiện thao tác.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `signature_id` | `text` | có | — | CA | Mã chữ ký của luồng ký từ xa ([tích hợp](05-tich-hop.md) mục 5.16). |
| `certificate_serial` | `text` | có | — | CA | Số sê-ri chứng thư bên gọi khai. |
| `officer_id` | `uuid` | không (từ T2.C10) | — | sàn | Cán bộ ký theo token. Tham chiếu `identity.officer(id)`, khác schema, không khoá ngoại. |
| `citizen_id` | `uuid` | không | — | sàn | Công dân ký khi nộp hồ sơ ([API](04-api.md) `QT-C18a`). Thêm ở task T2.C10 (`../db/document/migrations/V005__citizen_signature_verification.sql`), đề xuất. Đúng một trong `officer_id`, `citizen_id` có giá trị (`chk_osv_signer`). Tên bảng giữ nguyên dù nay lưu cả chữ ký của công dân. |
| `action_code`, `target_type`, `target_id` | `text` | có | — | sàn | Ba khoá của đối tượng được ký. |
| `target_version` | `text` | không | — | sàn | Số thập phân dạng ngắn nhất (mục 9.4a); rỗng khi thao tác không dùng khoá lạc quan. |
| `signed_digest` | `bytea` | có | — | sàn | SHA-256 bên gọi gửi, 32 byte. |
| `canonical_json` | `bytea` | có | — | sàn | Chuỗi byte JCS (RFC 8785) của đối tượng được ký. Có thể chứa dữ liệu cá nhân. |
| `canonical_sha256` | `bytea` | có | — | sàn | SHA-256 của `canonical_json`, ràng buộc tính lại được (`chk_osv_canonical_hash`). |
| `canonicalization_version` | `text` | có | `jcs-v1` | sàn | Cách tuần tự hoá. |
| `is_valid` | `boolean` | có | — | sàn | Kết quả kiểm. Hợp lệ thì `canonical_sha256 = signed_digest` và không có `failure_reason`. |
| `failure_reason` | `text` | không | — | sàn | Lý do khi không hợp lệ, như `VerifySignatureResponse.failure_reason`. |
| `evidence` | `jsonb` | có | `'{}'` | sàn | Bằng chứng kiểm: chuỗi chứng thư, phản hồi OCSP hoặc CRL. |
| `signed_at` | `timestamptz` | không | — | CA | Thời điểm ký. |
| `checked_at` | `timestamptz` | có | `now()` | sàn | |

Bất biến (`trg_osv_immutable`, `forbid_update_delete`); `svc_document` chỉ `SELECT`, `INSERT`. Chính sách hàng: ghi được dưới phiên `system`, phiên của chính cán bộ ký (`officer_id` là người gọi), hoặc từ task T2.C10 phiên của chính công dân ký (`citizen_id` là người gọi); đọc được dưới phiên `system` hoặc cán bộ được xem nội dung hồ sơ, quản trị hệ thống không đọc (ràng buộc 9). Thời hạn lưu: `[CẦN CHỐT]` `CC-188`; tới khi chốt không tiêu huỷ tự động.

### 6.4b `signer_certificate_binding` — Gắn chứng thư cá nhân với tài khoản cán bộ

Thêm ở task T2.C11 (`../db/document/migrations/V006__remote_signing.sql`, schema `document`), **đề xuất của tài liệu**, từ báo cáo V2 lần 2 lỗi L4 (`CẦN CHỐT: T2.5b-SIGNER-BINDING`). `[CẦN CHỐT]` `CC-176` vẫn mở; bảng này là đề xuất mặc định đang áp. Quản trị hệ thống khai một chứng thư cá nhân của cán bộ ở nhà cung cấp ký từ xa ([tích hợp](05-tich-hop.md) mục 5.16); `document-service` lấy chứng thư từ nhà cung cấp theo `provider_signer_ref`, kiểm chuỗi, hiệu lực, thu hồi rồi mới ghi, nên số sê-ri, tổ chức cấp, chủ thể và hiệu lực **không** do người khai gõ tay. Khi kiểm chữ ký của cán bộ, chứng thư trong bản ghi chữ ký phải trùng (`certificate_issuer`, `certificate_serial`) của một dòng `active` của chính cán bộ đó ([API](04-api.md) `QT-SIG6`). Thay hai cách gắn của task T2.5b (UID trong chủ thể chứng thư bằng `officer.id`, cấu hình `Signatures:SignerBindings`): cách thứ nhất không có ở chứng thư thật, cách thứ hai không để lại dấu vết ai gắn và không dùng được trên Compose (báo cáo V2 lần 2, L4).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `officer_id` | `uuid` | có | — | sàn | Cán bộ dùng chứng thư. Tham chiếu `identity.officer(id)`, khác schema, không khoá ngoại. |
| `provider_code` | `text` | có | — | sàn | Mã nhà cung cấp ký từ xa, dạng `^[a-z][a-z0-9_]*$` (máy phát triển: `ca_mock`). |
| `provider_signer_ref` | `text` | có | — | CA | Định danh người ký ở nhà cung cấp (tài khoản ký từ xa; giả lập `infra/mocks/ca`: `key_id`). Không phải bí mật. |
| `certificate_serial` | `text` | có | — | CA | Số sê-ri dạng chuẩn: chữ thường hệ 16, không dấu `:`, không số 0 đứng đầu (`chk_scb_serial`). |
| `certificate_issuer`, `certificate_subject` | `text` | có | — | CA | Tên phân biệt của tổ chức cấp và của chủ thể, dạng lưu chuẩn RFC 4514 (xem "Dạng lưu và cách so tên phân biệt" dưới bảng). |
| `certificate_valid_from`, `certificate_valid_to` | `timestamptz` | có | — | CA | Hiệu lực chứng thư; `valid_to > valid_from`. |
| `status` | `text` | có | `active` | sàn | `active` hoặc `revoked` (`chk_scb_status`). |
| `declared_by` | `uuid` | có | — | sàn | Quản trị hệ thống khai; khác `officer_id` (`chk_scb_not_self_declared`). |
| `declared_at` | `timestamptz` | có | `now()` | sàn | |
| `declare_reason` | `text` | có | — | sàn | Căn cứ khai (ví dụ số văn bản cấp chứng thư). |
| `revoked_by`, `revoked_at`, `revoke_reason` | `uuid`, `timestamptz`, `text` | không | — | sàn | Cả ba có giá trị đúng khi `status = revoked` (`chk_scb_revocation`). |
| `version` | `integer` | có | `1` | sàn | |

Một chứng thư (`certificate_issuer`, `certificate_serial`) và một tài khoản ký (`provider_code`, `provider_signer_ref`) chỉ gắn với một cán bộ đang `active` (`uq_scb_active_certificate`, `uq_scb_active_provider_ref`); một cán bộ có thể có nhiều dòng `active` khi đang thay chứng thư. Chỉ một chuyển trạng thái `active` → `revoked`, chỉ sửa ba cột thu hồi và `version` tăng đúng 1 (`trg_scb_update`); không xoá (`trg_scb_no_delete`). Chính sách hàng: đọc được dưới phiên `system`, phiên cán bộ đọc dòng của chính mình, phiên có vai trò `system_admin` đọc mọi dòng (dữ liệu tài khoản cán bộ, không phải hồ sơ nghiệp vụ); khai chỉ dưới phiên `system_admin` với `declared_by` là người gọi; thu hồi dưới phiên `system_admin` (`revoked_by` là người gọi) hoặc `system`. Mỗi lần khai, thu hồi ghi `audit_log` (`signer_binding.declare`, `signer_binding.revoke`, [bảo mật](09-bao-mat.md) mục 9.5). Hai cột `identity.officer.signing_certificate_serial`, `signing_certificate_valid_to` (mục 5) **không** dùng để kiểm chữ ký từ T2.C11; giữ hay bỏ, hay đồng bộ từ bảng này: `[CẦN CHỐT]` `CC-191`.

**Dạng lưu và cách so tên phân biệt** (đề xuất của tài liệu, task T2.C12, ghi lại cách làm của `document-service` ở task T2.5g và bổ sung chuẩn hoá Unicode). Cùng một tổ chức cấp có thể được in thành nhiều chuỗi khác nhau (thư viện Go in `CN=a,O=b`, .NET in `CN=a, O=b` và đặt giá trị có ký tự đặc biệt trong nháy kép; tiếng Việt có thể ở dạng dựng sẵn hay tổ hợp), nên:

- **Dạng lưu** của `certificate_issuer`, `certificate_subject`: RFC 4514, RDN cụ thể nhất trước, các RDN nối bằng `,` **không có khoảng trắng** sau dấu phẩy, RDN nhiều thuộc tính nối bằng `+`; tên ngắn chỉ dùng cho `CN`, `SERIALNUMBER`, `C`, `L`, `ST`, `STREET`, `O`, `OU`, `POSTALCODE`, thuộc tính khác ghi bằng OID dạng chấm (ví dụ `0.9.2342.19200300.100.1.1=CCCD:...`); giá trị thoát theo RFC 4514 mục 2.4 và **chuẩn hoá Unicode NFC** trước khi thoát. `document-service` dựng dạng này từ chứng thư (không lấy chuỗi do người khai gõ, không lấy chuỗi nhà cung cấp trả); dev seed và giả lập `infra/mocks/ca` ghi cùng dạng.
- **Cách so**: không so chuỗi. Hai tên bằng nhau khi dãy (OID, giá trị) theo thứ tự RDN bằng nhau, giá trị đã bỏ thoát, chuẩn hoá NFC, gộp khoảng trắng thừa, so không phân biệt hoa thường (`caseIgnoreMatch`, RFC 4517, 4518). Áp khi kiểm chữ ký (`QT-SIG6`: tổ chức cấp của chứng thư trong bản ghi chữ ký so với `certificate_issuer`) và khi khai (`QT-SB4`: chứng thư đã gắn).
- **Chống trùng**: `uq_scb_active_certificate` so chuỗi, nên chỉ chặn được trùng khi hai dòng cùng dạng lưu; dạng lưu duy nhất ở trên làm chỉ mục này đủ cho mọi dòng do `document-service` ghi. Trước khi ghi, `document-service` vẫn kiểm trùng theo số sê-ri và tên đã chuẩn hoá (`409 CONFLICT_DUPLICATE`). Không thêm ràng buộc dạng hay chỉ mục theo tên chuẩn hoá ở CSDL: so `caseIgnoreMatch` và bỏ thoát RFC 4514 không viết được đúng bằng biểu thức `CHECK`, còn một cột tên đã chuẩn hoá thứ hai thì lặp dữ liệu mà không chặn thêm được trường hợp nào service chưa chặn.

### 6.4c `signing_request` — Yêu cầu ký từ xa

Thêm ở task T2.C11 (cùng migration), **đề xuất của tài liệu**, từ báo cáo V2 lần 2 lỗi L5. `[CẦN CHỐT]` `CC-169` vẫn mở; đây là đường lấy `signature_id` của đề xuất mặc định "ký từ xa qua nhà cung cấp" ([API](04-api.md) mục 3.6a). Một dòng là một lời mời ký gửi xuống thiết bị của người ký qua nhà cung cấp.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `officer_id`, `citizen_id` | `uuid` | đúng một | — | sàn | Người ký (`chk_sr_signer`), khác schema, không khoá ngoại. |
| `binding_id` | `uuid` | khi là cán bộ | — | sàn | Dòng `signer_certificate_binding` dùng để gửi lời mời; có đúng khi `officer_id` có (`chk_sr_binding`). |
| `provider_code` | `text` | có | — | sàn | Như mục 6.4b. |
| `provider_request_ref` | `text` | có | — | CA | Mã yêu cầu ở nhà cung cấp; duy nhất theo nhà cung cấp (`uq_sr_provider_request`). |
| `action_code`, `target_type`, `target_id`, `target_version` | `text` | ba khoá đầu có | — | client | Đầu đối tượng được ký ([bảo mật](09-bao-mat.md) mục 9.4a); `target_version` dạng số thập phân ngắn nhất hoặc rỗng. |
| `canonical_json` | `bytea` | có | — | sàn | Chuỗi JCS của đối tượng được ký. Có thể chứa dữ liệu cá nhân của thân yêu cầu. |
| `signed_digest` | `bytea` | có | — | sàn | SHA-256 của `canonical_json`, 32 byte (`chk_sr_digest`); là thứ gửi cho nhà cung cấp. |
| `canonicalization_version` | `text` | có | `jcs-v1` | sàn | |
| `display_text` | `text` | không | — | client | Câu ngắn hiện trên thiết bị người ký, 1–200 ký tự, không chứa dữ liệu cá nhân. |
| `status` | `text` | có | `pending` | sàn | `pending`, `signed`, `rejected` (người ký từ chối trên thiết bị hoặc nhà cung cấp từ chối), `expired` (`chk_sr_status`). Không liên quan tới `case_state` `rejected` của hồ sơ. |
| `status_reason` | `text` | khi `rejected`, `expired` | — | sàn | Mã lý do dạng `^[a-z][a-z0-9_]*$`; danh mục ở [API](04-api.md) `QT-SR10` (task T2.C12): `declined_by_signer`, `provider_rejected`, `provider_mismatch`, `signer_identity_unverifiable` (thêm ở task T2.C13, đề xuất), `expired_unconfirmed`, `cancelled_by_relying_party`. |
| `signature_id`, `certificate_serial`, `signed_at` | `text`, `text`, `timestamptz` | khi `signed` | — | CA | Kết quả nhà cung cấp trả; `signature_id`, `certificate_serial` là hai trường của khối `Signature` client gửi kèm thao tác nghiệp vụ. |
| `expires_at` | `timestamptz` | có | — | sàn | Hạn xác nhận; `> created_at`. |
| `created_at`, `completed_at` | `timestamptz` | `created_at` có | `now()` | sàn | `completed_at` có đúng khi trạng thái cuối. |
| `version` | `integer` | có | `1` | sàn | |

Một người ký chỉ có một yêu cầu `pending` cho cùng `signed_digest` (`uq_sr_pending_digest`): gửi lại trả yêu cầu đang chờ, không đẩy hai lời mời xuống thiết bị. Chỉ một chuyển `pending` → `signed`, `rejected` hoặc `expired`, chỉ sửa cột kết quả, `version` tăng đúng 1 (`trg_sr_update`); bất biến sau đó và không xoá (`trg_sr_no_delete`). Chính sách hàng: đọc, tạo, cập nhật dưới phiên `system` hoặc của chính người ký (cán bộ hay công dân); quản trị hệ thống không đọc yêu cầu của người khác (ràng buộc 9). Một yêu cầu `signed` **không** thay bước kiểm chữ ký: thao tác nghiệp vụ vẫn gọi `DocumentService.VerifySignature` (`QT-SIG1`). Thời hạn lưu: như `CC-188`.

### 6.5 `case_state_history` — Lịch sử trạng thái và quyết định

Bảng này là bản ghi gốc của mọi quyết định trên hồ sơ. Không xoá, không sửa.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `from_state` | `case_state` | không | — | sàn | Rỗng với bản ghi đầu tiên. |
| `to_state` | `case_state` | có | — | sàn | |
| `action_code` | `text` | có | — | sàn | `submit`, `receive`, `assign`, `approve`, `reject`, `request_supplement`, `fulfil_supplement`, `suspend`, `resume`, `return`, `cancel`, `publish`, `deposit`, `notarize`, `register`, `complete`, `leader_approve`, `data_edit`, `note` (ghi chú của cán bộ, thêm ở task T2.C3, đề xuất của tài liệu; không đổi trạng thái). |
| `actor_kind` | `text` | có | — | sàn | `citizen`, `officer`, `system`. |
| `actor_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Người quyết định, bắt buộc khi `actor_kind = 'officer'`. |
| `actor_citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | |
| `actor_role_code` | `text` FK → `role.code` | không | — | sàn | Vai trò lúc quyết định, chốt lại để về sau đổi vai trò không làm mất ngữ cảnh. |
| `reject_reason_code` | `text` FK → `reject_reason.code` | không | — | sàn | Bắt buộc khi `action_code = 'reject'`. |
| `reason_text` | `text` | không | — | sàn | Diễn giải thêm của cán bộ, lý do rút của công dân, hoặc nội dung ghi chú (`note`). **Phải rỗng khi `action_code = 'reject'`** (`chk_csh_reject_no_free_text`, task T2.C3): từ chối chỉ theo mẫu `reject_reason_code` kèm căn cứ pháp lý ([CLAUDE.md](../CLAUDE.md) ràng buộc 7). |
| `legal_basis_snapshot` | `text` | không | — | sàn | Căn cứ pháp lý chốt tại thời điểm quyết định, sao từ `reject_reason.legal_basis`. |
| `signature_id` | `text` | không | — | sàn | Mã bản ghi chữ ký số trên phiếu quyết định. Bắt buộc với `approve`, `reject`, `data_edit` trên dữ liệu pháp lý. |
| `signed_document_key` | `text` | không | — | sàn | Khoá tệp phiếu quyết định đã ký số. |
| `changed_fields` | `jsonb` | không | — | sàn | Với `action_code = 'data_edit'`: mảng `{field, old_value, new_value}`, như hiển thị `Diện tích 310,0 → 312,4 m²`. |
| `is_internal_note` | `boolean` | có | `false` | sàn | `true` là ghi chú nội bộ, không hiển thị cho công dân. |
| `visible_to_citizen` | `boolean` | có | `true` | sàn | |
| `client_ip` | `inet` | không | — | sàn | |
| `occurred_at` | `timestamptz` | có | `now()` | sàn | Thời điểm hiển thị. Không dùng để suy ra dòng mới nhất (mục 2.8). |
| `created_at` | `timestamptz` | có | `now()` | sàn | |
| `seq` | `bigint` identity, `UNIQUE` | có | CSDL cấp | sàn | Thứ tự ghi (task T4.C4, đề xuất; mục 2.8). Dòng mới nhất của hồ sơ là `seq` lớn nhất. |

Ràng buộc: `CHECK (action_code <> 'reject' OR reject_reason_code IS NOT NULL)`, `CHECK (action_code NOT IN ('approve','reject') OR signature_id IS NOT NULL)`, `CHECK (actor_kind <> 'officer' OR actor_officer_id IS NOT NULL)`. Thêm ở task T2.C3 (`../db/transaction/migrations/V005__reject_template_checks.sql`, đề xuất của tài liệu): `chk_csh_action_code` thay `chk_csh_action` (thêm giá trị `note`); `chk_csh_reject_no_free_text CHECK (action_code <> 'reject' OR reason_text IS NULL)`; `chk_csh_note` buộc dòng `note` có `from_state = to_state`, `reason_text` không rỗng, và ghi chú nội bộ (`is_internal_note = true`) không được `visible_to_citizen = true`. Thêm ở task T2.C12 (`../db/transaction/migrations/V007__reject_reason_not_return.sql`, báo cáo V2 lần 3 lỗi L10; đề xuất của tài liệu thực thi luật phân biệt `rejected`/`returned`): `chk_csh_reject_to_rejected` (`action_code = 'reject'` chỉ tới `rejected`), `chk_csh_return_to_returned` (`return` chỉ tới `returned`), `chk_csh_returned_not_reject` (dòng chuyển vào `returned` chỉ có `action_code = 'return'` và không có `reject_reason_code`), ba ràng buộc `NOT VALID` nên lịch sử đã ghi không bị kiểm lại; trigger `trg_csh_reject_reason_active` chặn dòng `reject` mới có mẫu lý do không còn `is_active` (mục 3.10).

Không có `UPDATE` và `DELETE` trên bảng này: cấp quyền ở mức cơ sở dữ liệu chỉ `INSERT` và `SELECT` cho tài khoản ứng dụng, và có trigger `trg_case_state_history_immutable` chặn `UPDATE`, `DELETE`.

### 6.6 `case_assignment` — Phân công cán bộ

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `officer_id` | `uuid` FK → `officer.id` | có | — | sàn | Cán bộ được phân công. |
| `role_code` | `text` FK → `role.code` | có | — | sàn | Phân công với vai trò nào. |
| `assignment_reason` | `text` | có | `auto_by_area` | sàn | `auto_by_area` tự phân công theo địa bàn, `auto_rebalance` tự cân đối tải, `manual` cán bộ phân công, `reassign` chuyển cán bộ khác. |
| `assigned_by` | `uuid` FK → `officer.id` | không | — | sàn | Rỗng khi hệ thống tự phân công. |
| `assigned_at` | `timestamptz` | có | `now()` | sàn | |
| `released_at` | `timestamptz` | không | — | sàn | Thời điểm thôi phụ trách. Rỗng nghĩa là đang phụ trách. |
| `note` | `text` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |
| `seq` | `bigint` identity, `UNIQUE` | có | CSDL cấp | sàn | Thứ tự ghi (task T4.C4, đề xuất; mục 2.8). Phân công mới nhất của `(case_id, role_code)` là `seq` lớn nhất, không phải `assigned_at` lớn nhất. |

Ràng buộc: chỉ mục duy nhất một phần `UNIQUE (case_id, role_code) WHERE released_at IS NULL` — một hồ sơ chỉ có một cán bộ đang phụ trách cho mỗi vai trò.

Quy tắc tự cân đối tải: khi một cán bộ vượt `system_setting.officer_case_load_limit` (mặc định 120 hồ sơ đang xử lý), job `case_rebalance` chuyển hồ sơ mới sang cán bộ ít việc hơn trong cùng chi nhánh, ghi `assignment_reason = 'auto_rebalance'`.

### 6.7 `verification_check` — Kiểm 4 điều kiện Điều 55

Mỗi điều kiện một dòng. Bốn điều kiện theo Điều 55 Luật Kinh doanh bất động sản 2023.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `condition_code` | `verification_condition_code` | có | — | sàn | `has_certificate` khoản 1, `no_dispute` khoản 2, `no_seizure` khoản 3, `within_term` khoản 4. |
| `legal_clause` | `text` | có | — | sàn | Căn cứ, ví dụ `Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023`. |
| `result` | `verification_result` | có | `pending` | sàn | `pass` đạt, `fail` không đạt, `pending` chờ, `manual_check` cần kiểm thủ công. |
| `is_preliminary` | `boolean` | có | `true` | sàn | `true` là tiền kiểm tự động lúc công dân khai, `false` là kết quả chính thức do cán bộ xác thực ghi. |
| `data_source` | `verification_data_source` | có | — | sàn | `ilis`, `national_population_db`, `ward_committee`, `enforcement_agency`, `court`, `planning_db`, `officer_manual`. |
| `source_reference` | `text` | không | — | sàn | Căn cứ cụ thể, ví dụ `GCN CT 024781`, `UBND phường Tân An xác nhận 19/11`. |
| `source_snapshot` | `jsonb` | không | — | sàn | Ảnh dữ liệu đọc trực tiếp tại thời điểm kiểm, lưu để về sau chứng minh cán bộ quyết định trên dữ liệu nào. |
| `evidence_note` | `text` | không | — | sàn | Diễn giải, ví dụ `Chờ kết quả tra cứu quy hoạch — thửa giáp ranh khu vực quy hoạch mở rộng đường Trần Hưng Đạo`. |
| `related_restriction_id` | `uuid` FK → `parcel_restriction.id` | không | — | sàn | Văn bản ngăn chặn làm điều kiện này không đạt. |
| `checked_by` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ xác nhận. Rỗng với tiền kiểm tự động. |
| `checked_at` | `timestamptz` | không | — | sàn | Thời điểm đối chiếu, hiển thị `đối chiếu khớp VNPT iLIS lúc 18/11 14:42`. |
| `superseded_at` | `timestamptz` | không | — | sàn | Thêm ở task T2.C3. Thời điểm bản ghi bị một lần kiểm mới thay. Rỗng là bản hiện hành. |
| `superseded_by` | `uuid` FK → `verification_check.id` | không | — | sàn | Thêm ở task T2.C3. Bản ghi thay thế; có cùng lúc với `superseded_at`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (is_preliminary = true OR checked_by IS NOT NULL)`. Task T2.C3 (đề xuất của tài liệu, theo `BR-015` "lưu kết quả cũ, không ghi đè", báo cáo T2.6) thay `UNIQUE (case_id, condition_code, is_preliminary)` bằng chỉ mục duy nhất một phần `uq_verification_check_current` trên cùng ba cột `WHERE superseded_at IS NULL`: mỗi điều kiện một bản hiện hành, các lần kiểm cũ giữ nguyên. Trigger `trg_verification_check_append_only` chặn `DELETE`, chặn sửa dòng đã bị thay, và chỉ cho `UPDATE` đặt `superseded_at`, `superseded_by`; mọi cột kết quả không sửa được. Lần kiểm mới là một giao dịch: đặt `superseded_*` cho bản cũ rồi thêm bản mới (khoá ngoại tự tham chiếu `DEFERRABLE INITIALLY DEFERRED`). Thay đổi phá tương thích với mã đang `UPDATE` kết quả tại chỗ, ghi ở `../db/README.md`.

Quy tắc: hồ sơ không được chuyển sang `published` khi còn dòng `is_preliminary = false` có `result <> 'pass'` cho bất kỳ điều kiện nào đang bật trong `system_setting.article55_enabled_conditions`.

### 6.7a `supplementary_check` — Kiểm bổ sung thứ năm, ngoài Điều 55

Thêm ở task T2.C3 (`../db/transaction/migrations/V005__reject_template_checks.sql`), đề xuất của tài liệu theo [đặc tả API](04-api.md) mục 3.7 (`QT-V55-1` đến `QT-V55-3`). Điều 55 đúng bốn khoản; "không bị hạn chế quyền" là kiểm bổ sung thứ năm theo Luật Đất đai 2024, lưu riêng để không lẫn vào `verification_check` và không cộng vào số điều kiện Điều 55 đã đạt. Kiểm này chặn hay chỉ cảnh báo: `[CẦN CHỐT]` `CC-167`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `check_code` | `supplementary_check_code` | có | — | sàn | Giai đoạn 1 chỉ `no_right_restriction`. |
| `legal_clause` | `text` | có | — | sàn | Căn cứ theo Luật Đất đai 2024. `chk_supplementary_not_article55` cấm viện dẫn một khoản của Điều 55. |
| `result` | `verification_result` | có | `pending` | sàn | |
| `is_preliminary` | `boolean` | có | `true` | sàn | Như `verification_check`. |
| `data_source` | `verification_data_source` | có | — | sàn | |
| `source_reference`, `source_snapshot`, `evidence_note` | | không | — | sàn | Như `verification_check`. |
| `related_restriction_id` | `uuid` | không | — | sàn | Văn bản hạn chế quyền liên quan; tham chiếu `parcel_restriction.id`, không khoá ngoại (khác schema). |
| `checked_by`, `checked_at` | | không | — | sàn | Bắt buộc `checked_by` khi `is_preliminary = false`. |
| `superseded_at`, `superseded_by` | | không | — | sàn | Chỉ thêm, không ghi đè, như `verification_check`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `uq_supplementary_check_current (case_id, check_code, is_preliminary) WHERE superseded_at IS NULL`; trigger chỉ thêm giống `verification_check`; chính sách hàng `p_supplementary_check_case` theo phạm vi của hồ sơ.

### 6.8 `supplement_request` — Yêu cầu bổ sung hồ sơ

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `requested_by` | `uuid` FK → `officer.id` | có | — | sàn | Cán bộ yêu cầu. |
| `requested_document_types` | `text[]` | có | — | sàn | Mảng `document_type.code` cần nộp. |
| `reason_text` | `text` | có | — | sàn | Nêu rõ thiếu gì, ví dụ `Giấy xác nhận tình trạng hôn nhân hết hạn chứng thư số, đề nghị nộp lại`. |
| `requested_at` | `timestamptz` | có | `now()` | sàn | |
| `due_at` | `timestamptz` | có | — | sàn | `requested_at` cộng 15 ngày. |
| `status` | `supplement_status` | có | `open` | sàn | `open` đang chờ, `fulfilled` đã nộp đủ, `expired` quá hạn, `cancelled` cán bộ thu hồi yêu cầu. |
| `fulfilled_at` | `timestamptz` | không | — | sàn | |
| `reminder_sent_count` | `smallint` | có | `0` | sàn | Số lần đã nhắc công dân. |
| `last_reminder_at` | `timestamptz` | không | — | sàn | |
| `sla_pause_started_at` | `timestamptz` | không | — | sàn | Mốc bắt đầu dừng đếm thời hạn xử lý. |
| `sla_pause_seconds` | `bigint` | không | — | sàn | Số giây đã dừng, cộng vào `transaction_case.sla_paused_seconds` khi đóng yêu cầu. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (due_at > requested_at)`, `CHECK (array_length(requested_document_types, 1) >= 1)`.

Quá hạn 15 ngày không phản hồi thì job `case_supplement_expiry` đặt `status = 'expired'` và chuyển hồ sơ sang `returned`.

### 6.9 `case_risk_flag` — Cờ rủi ro

Sinh tự động theo ngưỡng kiểm soát trong `system_setting`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `flag_code` | `risk_flag_code` | có | — | sàn | `low_price` khai giá thấp hơn bảng giá quá ngưỡng, `quick_resale` cùng thửa giao dịch lại trong thời gian ngắn, `land_accumulation` một cá nhân nhận chuyển nhượng vượt số thửa cho phép trong 12 tháng, `high_value` vượt ngưỡng duyệt hai cấp, `owner_mismatch` lệch chủ sử dụng, `area_mismatch` lệch diện tích. |
| `severity` | `text` | có | `warning` | sàn | `info`, `warning`, `critical`. |
| `detected_value` | `jsonb` | có | `'{}'` | sàn | Giá trị đo được, ví dụ `{"deviation_pct": -38.0}`, `{"parcels_12m": 4}`, `{"months_since_last": 3}`. |
| `threshold_value` | `jsonb` | có | `'{}'` | sàn | Ngưỡng đang áp dụng lúc phát hiện, chốt lại để sau này đổi cấu hình không làm lệch lịch sử. |
| `message` | `text` | có | — | sàn | Câu hiển thị cho cán bộ, ví dụ `Đã nhận chuyển nhượng 4 thửa trong 6 tháng — cần rà soát`. |
| `status` | `risk_flag_status` | có | `open` | sàn | `open` chưa xử lý, `reviewed` cán bộ đã rà và ghi kết luận, `dismissed` đã bỏ qua có lý do. |
| `reviewed_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `reviewed_at` | `timestamptz` | không | — | sàn | |
| `review_note` | `text` | không | — | sàn | Bắt buộc khi `status = 'dismissed'`. |
| `detected_at` | `timestamptz` | có | `now()` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (case_id, flag_code)`, `CHECK (status <> 'dismissed' OR review_note IS NOT NULL)`.

Ngưỡng mặc định: khai giá thấp hơn bảng giá quá 10%; cùng thửa giao dịch lại dưới 6 tháng; một cá nhân nhận chuyển nhượng quá 5 thửa trong 12 tháng; giá trị vượt ngưỡng `two_level_approval_vnd` (không có giá trị khởi tạo trong lược đồ, cấu hình của bản triển khai — task T4.C6).

### 6.10 `case_code_sequence` — Bộ đếm sinh mã hồ sơ

Bảng kỹ thuật phục vụ quy tắc đánh mã ở mục 2.2. Lấy số bằng `UPDATE ... RETURNING` trong cùng giao dịch với việc tạo hồ sơ để không nhảy số khi giao dịch bị hoàn tác.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `admin_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Phần khoá chính kép. Phường, xã nơi có đất. |
| `map_sheet_no` | `text` | có | — | sàn | Phần khoá chính kép. Nhóm thứ 3 **đã chuẩn hoá** của mã hồ sơ (đúng 3 chữ số, mục 2.2), không phải nguyên văn số tờ của iLIS. `chk_case_seq_sheet_group` (`map_sheet_no ~ '^[0-9]{3}$'`, `NOT VALID`, task T2.C10, `../db/transaction/migrations/V006__case_code_sheet_group.sql`). |
| `next_value` | `integer` | có | `1` | sàn | Số thứ tự tiếp theo của nhóm thứ tư trong mã hồ sơ. |
| `updated_at` | `timestamptz` | có | `now()` | sàn | |

### 6.10a `business_code_sequence` — Bộ đếm mã nghiệp vụ toàn thành phố

Đề xuất của tài liệu (task T3.C1, `transaction` V008), chờ `CC-200`. Bộ đếm theo năm cho mã nghiệp vụ không gắn địa bàn, hiện chỉ có `order_code` dạng `DN-<năm>-<6 chữ số>` (mục 2.2). Lấy số bằng một câu `INSERT ... ON CONFLICT (code_kind, code_year) DO UPDATE SET last_value = last_value + 1 RETURNING last_value` trong cùng giao dịch tạo đơn nộp. Không chính sách hàng, như `case_code_sequence`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code_kind` | `text` | có | — | sàn | Phần khoá chính kép. Loại mã, `chk_bcs_kind`: `payment_order`; `complaint` (task T4.C2, `transaction` V012, đề xuất) là một bộ đếm dùng chung cho mã văn bản `PA-`/`KN-`/`TC-yyyy-nnnnn` và số giấy biên nhận `BN-yyyy-nnnnn` cùng số thứ tự (mục 9.1, `BR-070` còn `[CẦN CHỐT]`). |
| `code_year` | `integer` | có | — | sàn | Phần khoá chính kép. Năm theo giờ Việt Nam. |
| `last_value` | `bigint` | có | `1` | sàn | Số đã cấp gần nhất. Với `complaint`, task T4.C3 (`transaction` V013, đề xuất) đặt giá trị từng năm bằng số thứ tự lớn nhất đã có trong `complaint.complaint_code`, `complaint.receipt_no` (văn bản cấp trước khi chuyển sang bộ đếm), không lùi giá trị đang có. |
| `updated_at` | `timestamptz` | có | `now()` | sàn | |

### 6.11 `case_mortgage_detail` — Điều khoản thế chấp

Một dòng cho một hồ sơ `case_type = 'mortgage'`.

**Vì sao bảng riêng thay vì thêm cột vào `transaction_case`.** Các cột này chỉ có nghĩa với một hình thức trong năm hình thức. Nếu để chung thì chúng rỗng trên phần lớn số dòng, không đặt được `NOT NULL` ở đâu cả, và mọi truy vấn hồ sơ phải mang theo những cột không dùng. Ba bảng chi tiết (`case_mortgage_detail`, `case_lease_detail`, `case_inheritance_detail`) giữ được `NOT NULL` ở đúng chỗ, và trigger ở mục 6.14 kiểm hồ sơ phải có bảng chi tiết tương ứng trước khi gửi. Ngoại lệ duy nhất là ba cột `is_partial`, `partial_area_m2`, `partial_description`: chúng ở `transaction_case` vì trigger kiểm tương thích phải đọc được chúng mà không join sang hai bảng khác nhau theo hình thức.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | `UNIQUE`: một hồ sơ một dòng. |
| `mortgagee_party_id` | `uuid` FK → `case_party.id` | có | — | sàn | Bên nhận thế chấp, trỏ tới dòng `case_party` vai `mortgagee`. Không lưu trùng tên và định danh tổ chức ở bảng này. |
| `credit_institution_name` | `text` | có | — | sàn | Tên tổ chức tín dụng, chốt tại thời điểm nộp hồ sơ, không đổi khi tổ chức đổi tên về sau. |
| `credit_institution_code` | `text` | không | — | sàn | Mã tổ chức tín dụng. `[CẦN CHỐT]` dùng danh mục mã nào (mã do Ngân hàng Nhà nước cấp, hay mã số thuế) — Văn phòng Đăng ký đất đai và Ngân hàng Nhà nước chi nhánh khu vực trả lời (`CC-85`). |
| `credit_institution_branch` | `text` | không | — | sàn | Chi nhánh, phòng giao dịch nơi ký hợp đồng thế chấp (artboard `SubmitMortgage`). Thêm ở task T3.C2, đề xuất. |
| `loan_purpose` | `text` | không | — | sàn | Mục đích vay, thông tin thống kê: `business`, `housing`, `consumption`, `other` (`chk_mortgage_loan_purpose`). Thêm ở task T3.C2, đề xuất. |
| `secured_amount_vnd` | `numeric(18,0)` | có | — | sàn | Số tiền của nghĩa vụ được bảo đảm, đồng. |
| `term_from` | `date` | có | — | sàn | Ngày bắt đầu thời hạn thế chấp. |
| `term_to` | `date` | không | — | sàn | Ngày kết thúc. Rỗng khi hợp đồng ghi thời hạn theo nghĩa vụ được bảo đảm; khi đó ghi rõ ở `term_note`. |
| `term_note` | `text` | không | — | sàn | Diễn giải thời hạn khi không phải một ngày cụ thể. |
| `registration_no` | `text` | không | — | sàn | Số đăng ký thế chấp do cơ quan đăng ký đất đai cấp ở bước 7. |
| `registered_at` | `timestamptz` | không | — | sàn | |
| `release_document_no` | `text` | không | — | sàn | Số văn bản giải chấp, khi có. |
| `released_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (case_id)`, `CHECK (secured_amount_vnd > 0)`, `CHECK (term_to IS NULL OR term_to > term_from)`, `chk_mortgage_registration_no` (đã có `registered_at` thì `registration_no` không rỗng; thêm ở task T3.C2, `transaction` V009, `NOT VALID`, đề xuất; cán bộ ghi số này khi hoàn tất đăng ký, [API](04-api.md) `QT-F15`).

Khi hồ sơ thế chấp hoàn tất, hệ thống sinh một `parcel_restriction` loại `mortgage` đang hiệu lực trên thửa đất; từ đó hồ sơ `transfer` và `gift` bị chặn cho tới khi có văn bản giải chấp (`BR-085`). Hai cột `release_document_no` và `released_at` ở đây chỉ để tra cứu nhanh từ hồ sơ; bản ghi có hiệu lực pháp lý về việc gỡ chặn là `parcel_restriction`.

`[CẦN CHỐT]` Xoá đăng ký thế chấp (giải chấp) là một hình thức hồ sơ riêng trên sàn, hay chỉ là một thao tác của cán bộ trên `parcel_restriction` kèm văn bản của tổ chức tín dụng. Nếu là hình thức hồ sơ riêng thì `case_type` phải thêm một giá trị và ma trận tương thích phải thành 6×6. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

### 6.12 `case_lease_detail` — Điều khoản cho thuê

Một dòng cho một hồ sơ `case_type = 'lease'`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | `UNIQUE`. |
| `lessee_party_id` | `uuid` FK → `case_party.id` | có | — | sàn | Bên thuê, trỏ tới dòng `case_party` vai `lessee`. |
| `lease_from` | `date` | có | — | sàn | Ngày bắt đầu thuê. |
| `lease_to` | `date` | có | — | sàn | Ngày kết thúc thuê. Không được vượt `land_parcel.term_end_date` khi thửa đất có thời hạn (`BR-082`). |
| `rent_amount_vnd` | `numeric(18,0)` | có | — | sàn | Giá thuê, đồng, theo kỳ ở `rent_cycle`. |
| `rent_cycle` | `lease_rent_cycle` | có | — | sàn | `monthly`, `quarterly`, `semiannual` (sáu tháng, thêm ở task T3.C2, `transaction` V009, đề xuất), `yearly`, `lump_sum` (trả một lần cho cả thời hạn). |
| `land_use_purpose` | `text` | không | — | sàn | Mục đích sử dụng đất trong thời gian thuê (artboard `SubmitLease`). Thêm ở task T3.C2, đề xuất. |
| `rent_note` | `text` | không | — | sàn | Diễn giải cách tính giá thuê khi không phải một số cố định theo kỳ. |
| `sublease_allowed` | `boolean` | có | `false` | sàn | Hợp đồng có cho cho thuê lại hay không. Ghi nhận để cán bộ xét, sàn không suy diễn hệ quả. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (case_id)`, `CHECK (lease_to > lease_from)`, `CHECK (rent_amount_vnd > 0)`. Ràng buộc thời hạn thuê nằm trong thời hạn sử dụng đất phải đọc bảng `land_parcel` nên không đặt được thành `CHECK`; hiện thực bằng trigger `trg_lease_within_parcel_term`.

Phần cho thuê là một phần thửa đất thì ghi ở `transaction_case.is_partial`, `partial_area_m2`, `partial_description` (mục 6.2), không ghi ở bảng này, vì trigger kiểm tương thích cần đọc trực tiếp.

### 6.13 `case_inheritance_detail` — Căn cứ thừa kế

Một dòng cho một hồ sơ `case_type = 'inheritance'`. Người nhận và phần nhận của từng người nằm ở `case_party` (nhiều dòng vai `heir`), không nằm ở bảng này.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | `UNIQUE`. |
| `decedent_party_id` | `uuid` FK → `case_party.id` | có | — | sàn | Người để lại di sản, trỏ tới dòng `case_party` vai `decedent`. |
| `basis` | `inheritance_basis` | có | — | sàn | `will` theo di chúc, `law` theo pháp luật. |
| `will_document_no` | `text` | không | — | sàn | Số di chúc. Bắt buộc khi `basis = 'will'`. |
| `will_notary_organization` | `text` | không | — | sàn | Tổ chức công chứng di chúc. |
| `declaration_document_no` | `text` | không | — | sàn | Số văn bản khai nhận hoặc văn bản phân chia di sản. |
| `declaration_notarized_at` | `timestamptz` | không | — | sàn | |
| `decedent_died_on` | `date` | không | — | sàn | Ngày mất của người để lại di sản. Công dân khai theo giấy chứng tử, cán bộ đối chiếu ở bước 3 (`CC-207`); khi có đầu nối Cơ sở dữ liệu quốc gia về dân cư thì hệ thống điền. Thêm ở task T3.C2, đề xuất. |
| `decedent_last_residence_text` | `text` | không | — | sàn | Nơi thường trú cuối cùng, như trên giấy chứng tử. Cùng nguồn và cùng task. |
| `share_mode` | `text` | có | `percentage` | sàn | `percentage` chia theo tỷ lệ, dùng `case_party.share_pct`; `area` chia theo diện tích, dùng `case_party.share_area_m2`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (case_id)`, `CHECK (basis <> 'will' OR will_document_no IS NOT NULL)`, `CHECK (share_mode IN ('percentage','area'))`.

### 6.14 Thực thi ma trận tương thích ở mức cơ sở dữ liệu

Quy tắc nghiệp vụ ở [chương nghiệp vụ](01-nghiep-vu.md) mục 3.4. Ở đây là cách thực thi, và lý do chọn cách này.

Định nghĩa dùng chung: **hồ sơ mở** là hồ sơ có `state NOT IN ('draft','completed','rejected','returned','cancelled')`. Hồ sơ nháp không chặn thửa đất, nếu không một bản nháp bỏ quên sẽ khoá thửa vô thời hạn.

Ba lớp thực thi:

| Lớp | Hiện thực | Bảo đảm được gì |
|---|---|---|
| 1. Chỉ mục duy nhất một phần | `CREATE UNIQUE INDEX uq_case_exclusive_open ON transaction_case (parcel_id) WHERE case_type IN ('transfer','gift','inheritance','mortgage') AND state NOT IN ('draft','completed','rejected','returned','cancelled')` | Nhiều nhất một hồ sơ mở thuộc nhóm bốn hình thức loại trừ lẫn nhau, trên mỗi thửa đất. Bảo đảm cứng, tranh chấp đồng thời không phá được. |
| 2. Trigger đọc bảng tra | `trg_case_type_compatibility` gọi `check_case_type_compatibility()`, chạy `BEFORE INSERT OR UPDATE OF state, case_type, parcel_id, is_partial, partial_area_m2` | Đúng với mọi cấu hình của `transaction_type_compatibility`, kể cả sau khi cơ quan sửa ma trận. Chặn cả cặp chưa nạp trong bảng tra, để ô bỏ sót không thành cho phép ngầm. Kiểm thêm điều kiện hai hồ sơ phải là hồ sơ một phần khi ô có `requires_disjoint_area`. |
| 3. Kiểm tổng diện tích | Trong cùng trigger: tổng `partial_area_m2` của các hồ sơ mở một phần cộng phần của hồ sơ đang ghi không vượt `land_parcel.area_m2` | `BR-084`. |

**Vì sao không dùng `EXCLUDE` constraint.** `EXCLUDE` so sánh các dòng của cùng một bảng bằng một toán tử. Điều kiện ở đây không phải một toán tử: nó là một bảng tra do cơ quan duyệt, có thể thay đổi bằng cấu hình chứ không bằng di trú lược đồ. Không có cách biểu diễn một phép tra bảng trong `EXCLUDE`.

**Vì sao vẫn giữ chỉ mục ở lớp 1 khi đã có trigger.** Trigger chạy ở mức dòng và đọc dữ liệu rồi mới kết luận, nên về nguyên tắc vẫn cần khoá để đúng dưới tranh chấp đồng thời; chỉ mục duy nhất là bảo đảm do chính cơ sở dữ liệu giữ, không phụ thuộc mã trigger. Giá phải trả: ma trận của bốn hình thức trong nhóm loại trừ bị mã hoá hai nơi, nên **nếu cơ quan duyệt cho một cặp trong nhóm đó được mở đồng thời thì phải di trú lại chỉ mục, không chỉ sửa dữ liệu bảng tra**. Đây là điểm bảo trì đã biết và được chấp nhận, vì một ô trong nhóm đó mở ra đồng nghĩa với thay đổi nghiệp vụ lớn chứ không phải một tinh chỉnh cấu hình.

**Khoá để tuần tự hoá.** Trigger mở đầu bằng `SELECT area_m2 FROM land_parcel WHERE id = NEW.parcel_id FOR UPDATE`, nên hai hồ sơ trên cùng một thửa nộp đồng thời bị tuần tự hoá. Khoá trên dòng thửa đất, không trên bảng, nên không ảnh hưởng hồ sơ của thửa khác.

Ba trigger liên quan khác trên nhóm này:

| Trigger | Bảng | Kiểm gì |
|---|---|---|
| `trg_lease_within_parcel_term` | `case_lease_detail` | `lease_to` không vượt `land_parcel.term_end_date` khi thửa có thời hạn (`BR-082`). |
| `trg_heir_share_total` | `case_party`, mức câu lệnh | Tổng phần nhận của các dòng vai `heir` bằng 100 phần trăm, hoặc bằng diện tích thửa khi chia theo diện tích (`BR-081`). Bỏ qua hồ sơ còn ở `draft` vì lúc đang khai thì tổng chưa đủ. |
| `trg_case_submit_requirements` | `transaction_case`, khi `draft` sang `submitted` | Cặp vai bắt buộc theo `case_type`, bảng chi tiết tương ứng đã có, và tổng phần nhận của thừa kế đã đủ. Đây là chỗ kiểm tính đủ của hồ sơ, vì trigger trên `case_party` không chạy khi hồ sơ chỉ đổi trạng thái. |

Mã lỗi: cả bốn trigger dùng `ERRCODE = 'integrity_constraint_violation'` kèm thông điệp nêu rõ hồ sơ nào và vì sao. Tầng API phải bắt lỗi này và trả về mã lỗi nghiệp vụ riêng cho từng trường hợp (không tương thích hình thức, thiếu bên tham gia, vượt diện tích phần), kèm nguyên văn cột `reason` của ô ma trận để công dân hiểu vì sao bị chặn. Mã lỗi cụ thể do [đặc tả API](04-api.md) quy định.

---

## 7. Nhóm tin rao bán

### 7.1 `listing` — Tin rao bán

Tin chỉ sinh ra từ hồ sơ giao dịch ở bước công bố, không tạo độc lập.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | `UNIQUE`: một hồ sơ nhiều nhất một tin. |
| `parcel_id` | `uuid` FK → `land_parcel.id` | có | — | sàn | |
| `admin_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Để lọc theo phường, xã mà không phải join. |
| `land_type_code` | `text` FK → `land_type.code` | có | — | sàn | |
| `title` | `text` | có | — | sàn | Tiêu đề tin, ví dụ `Đất ở đô thị mặt tiền Trần Hưng Đạo`. Sinh tự động, cán bộ có thể sửa. |
| `description` | `text` | không | — | sàn | |
| `address_display` | `text` | có | — | sàn | Địa chỉ hiển thị công khai, ví dụ `Số 15 Trần Hưng Đạo, Phường Tân An`. |
| `area_m2` | `numeric(14,2)` | có | — | sàn | Sao từ `land_parcel` lúc công bố. |
| `price_vnd` | `numeric(18,0)` | có | — | sàn | Giá rao. |
| `price_per_m2` | `numeric(18,0)` | có | — | sàn | Đơn giá rao. |
| `status` | `listing_status` | có | `pending_verification` | sàn | `pending_verification` đang chờ xác thực, `published` đang công bố, `deposited` đã đặt cọc, `completed` đã hoàn tất, `delisted` đã gỡ, `expired` hết hạn, `restricted` bị hạn chế quyền sử dụng. |
| `article55_passed_count` | `smallint` | có | `0` | sàn | Số điều kiện Điều 55 đã đạt, hiển thị `Đủ 4/4 điều kiện`. |
| `verified_by_agency` | `text` | không | — | sàn | Cơ quan xác thực, ví dụ `Sở Nông nghiệp và Môi trường`. |
| `verified_at` | `timestamptz` | không | — | sàn | |
| `show_contact_phone` | `boolean` | có | `false` | sàn | |
| `contact_phone_masked` | `text` | không | — | sàn | |
| `view_count` | `integer` | có | `0` | sàn | Tổng lượt xem, cập nhật bằng job gom từ `listing_view` để không ghi nóng. |
| `saved_count` | `integer` | có | `0` | sàn | |
| `published_at` | `timestamptz` | không | — | sàn | |
| `expires_at` | `timestamptz` | không | — | sàn | `[CẦN CHỐT]` thời hạn hiệu lực của tin rao bán là bao nhiêu ngày? Chưa có trong danh mục thời hạn đã chốt. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ. |
| `delisted_at` | `timestamptz` | không | — | sàn | |
| `delist_reason` | `text` | không | — | sàn | |
| `deleted_at` | `timestamptz` | không | — | sàn | Soft delete. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (price_vnd > 0)`, `CHECK (article55_passed_count BETWEEN 0 AND 4)`.

### 7.2 `listing_media` — Ảnh và tài liệu kèm tin

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `listing_id` | `uuid` FK → `listing.id` | có | — | sàn | |
| `media_type` | `listing_media_type` | có | `image` | sàn | `image`, `document`, `floor_plan`. |
| `storage_key` | `text` | có | — | sàn | |
| `thumbnail_key` | `text` | không | — | sàn | |
| `caption` | `text` | không | — | sàn | |
| `sort_order` | `integer` | có | `0` | sàn | |
| `is_cover` | `boolean` | có | `false` | sàn | Ảnh đại diện. |
| `size_bytes` | `bigint` | có | — | sàn | |
| `mime_type` | `text` | có | — | sàn | |
| `deleted_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `UNIQUE (listing_id) WHERE is_cover = true AND deleted_at IS NULL`.

Ảnh tin rao bán **không được** chứa ảnh Giấy chứng nhận hay giấy tờ nhân thân. Quy tắc này kiểm ở tầng ứng dụng khi tải lên.

### 7.3 `listing_view` — Lượt xem tin

Bảng ghi thô, phân vùng theo tháng, dùng cho thống kê quan tâm theo khu vực.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` | có | `gen_random_uuid()` | sàn | Khoá chính kép cùng `viewed_at` do yêu cầu phân vùng. |
| `listing_id` | `uuid` FK → `listing.id` | có | — | sàn | |
| `citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | Rỗng với người xem không đăng nhập. |
| `session_hash` | `bytea` | không | — | sàn | Băm của định danh phiên khách, dùng để lọc trùng mà không lưu dấu vết nhận dạng. |
| `source` | `text` | không | — | sàn | `search`, `map`, `direct`, `saved`. |
| `viewed_at` | `timestamptz` | có | `now()` | sàn | Khoá phân vùng. |

Phân vùng `PARTITION BY RANGE (viewed_at)`, mỗi tháng một phân vùng, giữ 24 tháng rồi gỡ. Không lưu địa chỉ IP của người xem không đăng nhập.

### 7.4 `saved_listing` — Tin đã lưu

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `citizen_id` | `uuid` FK → `citizen.id` | có | — | sàn | Phần khoá chính kép. |
| `listing_id` | `uuid` FK → `listing.id` | có | — | sàn | Phần khoá chính kép. |
| `notify_price_change` | `boolean` | có | `true` | sàn | Báo khi giá thay đổi. |
| `notify_delisted` | `boolean` | có | `true` | sàn | Báo khi tin bị gỡ. |
| `price_at_save_vnd` | `numeric(18,0)` | không | — | sàn | Giá lúc lưu, để tính mức thay đổi (`giảm 100 tr`). |
| `note` | `text` | không | — | sàn | |
| `deleted_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at` | | có | | sàn | |

---

## 8. Nhóm tài chính

Nguyên tắc NT-3: sàn không giữ tiền. Mọi bảng trong nhóm này là bản ghi **trạng thái nghĩa vụ và biến động đã xảy ra** ở Kho bạc Nhà nước, không phải sổ quỹ của sàn.

### 8.1 `fee_item` — Khoản phải nộp

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `fee_type` | `fee_type` | có | — | sàn | `personal_income_tax` thuế thu nhập cá nhân, `registration_fee` lệ phí trước bạ, `appraisal_fee` phí thẩm định hồ sơ, `change_registration_fee` phí đăng ký biến động, `notary_fee` phí công chứng, `other`, `mortgage_registration_fee` phí đăng ký thế chấp (thêm ở task T3.C2, `transaction` V009, đề xuất; đặt sau `other` để số thứ tự `.proto` không đổi). |
| `name` | `text` | có | — | sàn | Tên khoản in trên đơn nộp. |
| `rate_desc` | `text` | không | — | sàn | Diễn giải mức, ví dụ `2% trên giá chuyển nhượng`, `0,5%`, `Theo mức phí của Hội đồng nhân dân thành phố`. |
| `budget_sub_item` | `text` | không | — | thuế | Tiểu mục mục lục ngân sách, ví dụ `1012`. Cần để Kho bạc hạch toán đúng. |
| `amount_vnd` | `numeric(18,0)` | có | — | thuế | Số tiền, đồng. Do Chi cục Thuế xác định với thuế và lệ phí; theo biểu phí với phí. |
| `payer_role` | `fee_payer_role` | có | — | sàn | Vai của bên nộp, **trùng `case_party.role` của `payer_party_id`** (`trg_fee_item_payer_role_ins`, `_upd`): chuyển nhượng `transferor`, `transferee`; tặng cho `donor`, `donee`; thừa kế `heir`; thế chấp `mortgagor`, `mortgagee`; cho thuê `lessor`, `lessee`. Bảy giá trị sau thêm ở task T3.C2 (`transaction` V009, đề xuất); trước đó hiện thực T3.4 ghi `transferor`/`transferee` cho mọi hình thức. Ai nộp khoản nào của bốn hình thức ngoài chuyển nhượng: `CC-210`. |
| `payer_party_id` | `uuid` FK → `case_party.id` | có | — | sàn | Bên cụ thể phải nộp. |
| `status` | `fee_status` | có | `unpaid` | sàn | `unpaid` chưa thu, `pending_settlement` đã nộp đang chờ đối soát, `paid` đã thu và đã đối soát, `waived` được miễn, `cancelled` đã huỷ. |
| `determined_by` | `text` | không | — | sàn | `tax_office` do Chi cục Thuế xác định, `platform_schedule` theo biểu phí, `officer_manual`. |
| `determined_at` | `timestamptz` | không | — | thuế | Ngày cơ quan thuế xác định, hiển thị `do Chi cục Thuế xác định ngày 06/12/2026`. |
| `tax_notice_no` | `text` | không | — | thuế | Số thông báo nghĩa vụ tài chính. |
| `due_at` | `timestamptz` | không | — | sàn | Hạn nộp. Quá hạn tính tiền chậm nộp theo quy định về quản lý thuế. |
| `payment_order_id` | `uuid` FK → `payment_order.id` | không | — | sàn | Đơn nộp tiền đang gom khoản này. |
| `paid_at` | `timestamptz` | không | — | sàn | |
| `waive_reason` | `text` | không | — | sàn | Bắt buộc khi `status = 'waived'`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `UNIQUE (case_id, fee_type, payer_role)`, `CHECK (amount_vnd >= 0)`, `CHECK (status <> 'waived' OR waive_reason IS NOT NULL)`, trigger `trg_fee_item_payer_role_ins`, `trg_fee_item_payer_role_upd` (vai người nộp trùng vai bên nộp).

Sàn **không tự tính lại** số tiền do Chi cục Thuế xác định. Công dân không đồng ý thì gửi kiến nghị qua `complaint`.

### 8.2 `payment_order` — Đơn nộp tiền

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `order_code` | `text` | có | — | sàn | `UNIQUE`, dạng `DN-2026-004871`. |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | |
| `payer_party_id` | `uuid` FK → `case_party.id` | có | — | sàn | |
| `payer_citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | |
| `total_amount_vnd` | `numeric(18,0)` | có | — | sàn | Tổng các `fee_item` đã gom. |
| `method` | `payment_method` | có | — | sàn | `online_gateway` qua Cổng thanh toán Dịch vụ công quốc gia, `bank_transfer` chuyển khoản theo mã hồ sơ, `counter` nộp tại quầy. |
| `status` | `payment_order_status` | có | `created` | sàn | `created`, `pending`, `partially_paid`, `paid`, `expired`, `cancelled`. |
| `transfer_memo` | `text` | không | — | sàn | Nội dung chuyển khoản phải ghi, dạng `<case_code> <số định danh che một phần>`. Sai nội dung là nguyên nhân chính của lệch đối soát. |
| `beneficiary_name` | `text` | có | — | sàn | Đơn vị thụ hưởng, `Kho bạc Nhà nước TP Cần Thơ`. |
| `beneficiary_account` | `text` | có | — | kho bạc | Số tài khoản thu ngân sách. |
| `order_kind` | `text` | có | `fee` | sàn | `fee` đơn nộp nghĩa vụ tài chính (gom `fee_item`), `escrow_deposit` đơn nộp tiền cọc vào tài khoản tạm giữ tại Kho bạc (chỉ chuyển nhượng, `BR-089`). `chk_order_kind`. Thêm ở task T3.C2 (`transaction` V009, đề xuất); trước đó phân biệt bằng tài khoản thụ hưởng. |
| `idempotency_key` | `text` | có | — | sàn | `UNIQUE`. Khoá chống tạo trùng, xem `ADR-008`. |
| `expires_at` | `timestamptz` | không | — | sàn | Hết hạn đơn nộp trực tuyến. |
| `paid_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (total_amount_vnd > 0)`, `chk_order_kind`. Chỉ mục `idx_order_case_kind (case_id, order_kind, status)`.

### 8.3 `payment_transaction` — Lần nộp tiền

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `payment_order_id` | `uuid` FK → `payment_order.id` | có | — | sàn | |
| `receipt_no` | `text` | không | — | kho bạc | Số biên lai điện tử, `UNIQUE` khi không rỗng, dạng `BL-2026-04871`. Lần nộp qua Cổng thanh toán giữ số biên lai cổng báo. **Lần nộp chuyển khoản hoặc tại quầy** (đề xuất của tài liệu, task T4.C0, theo hiện thực T3.14, báo cáo V3 lần 2 G-15): sao kê Kho bạc hiện không có trường số biên lai điện tử riêng, nên khi đối soát khớp, `receipt_no` lấy **mã giao dịch Kho bạc** của bút toán khớp (`treasury_reconciliation.treasury_ref`, ví dụ `KBGL0000000002`), không theo dạng `BL-<năm>-<số>` và sàn không tự sinh số. `[CẦN CHỐT]` `CC-221`: Kho bạc có cấp số biên lai điện tử cho khoản chuyển khoản, nộp quầy không, trả qua trường nào của sao kê; nếu có thì `receipt_no` lấy số đó và mã giao dịch chỉ dùng để đối soát. |
| `amount_vnd` | `numeric(18,0)` | có | — | sàn | Số tiền của lần nộp này. |
| `method` | `payment_method` | có | — | sàn | |
| `channel_name` | `text` | không | — | sàn | Kênh cụ thể: `atm_card`, `internet_banking`, `qr_code`, `e_wallet`, `bank_counter`, `treasury_counter`. |
| `status` | `payment_txn_status` | có | `created` | sàn | Chỉ chuyển một chiều `created → pending → succeeded \| failed \| expired`. `succeeded` là trạng thái cuối. |
| `provider_code` | `text` | không | — | sàn | Mã nhà cung cấp dịch vụ thanh toán. |
| `provider_txn_ref` | `text` | không | — | sàn | Mã giao dịch của cổng thanh toán. `UNIQUE` khi không rỗng, để chống xử lý webhook trùng. |
| `idempotency_key` | `text` | có | — | sàn | `UNIQUE`. |
| `raw_callback` | `jsonb` | không | — | sàn | Toàn bộ nội dung webhook nhận được, kể cả lần đến trùng. Lưu để truy vết, không dùng làm căn cứ nghiệp vụ lần thứ hai. |
| `callback_signature_valid` | `boolean` | không | — | sàn | Kết quả xác minh chữ ký webhook. |
| `receipt_document_key` | `text` | không | — | sàn | Khoá tệp biên lai điện tử PDF trên MinIO. Lưu vĩnh viễn. |
| `initiated_at` | `timestamptz` | có | `now()` | sàn | |
| `settled_at` | `timestamptz` | không | — | sàn | Thời điểm tiền vào tài khoản Kho bạc theo đối soát. |
| `failure_code` | `text` | không | — | sàn | |
| `failure_message` | `text` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (amount_vnd > 0)`, `CHECK (status <> 'succeeded' OR settled_at IS NOT NULL OR method = 'online_gateway')`.

### 8.4 `escrow_deposit` — Tiền đặt cọc

Tiền giữ tại tài khoản Kho bạc Nhà nước. Sàn không có quyền rút tiền.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | `UNIQUE`: một hồ sơ nhiều nhất một khoản cọc. |
| `depositor_party_id` | `uuid` FK → `case_party.id` | có | — | sàn | Bên đặt cọc, thường là bên nhận chuyển nhượng. |
| `amount_vnd` | `numeric(18,0)` | có | — | sàn | Số tiền cọc. |
| `treasury_account` | `text` | có | — | kho bạc | Tài khoản tạm giữ, hiển thị che một phần `•••• 4417`. |
| `treasury_account_masked` | `text` | có | — | sàn | Dạng che để hiển thị. |
| `status` | `escrow_status` | có | `holding` | sàn | `holding` đang giữ, `released` đã giải ngân cho bên bán, `refunded` đã hoàn trả bên đặt cọc, `overdue` quá hạn giữ, `disputed` tranh chấp, giữ nguyên tại Kho bạc. |
| `deposited_at` | `timestamptz` | không | — | sàn | Ngày nộp cọc. |
| `hold_until` | `timestamptz` | không | — | sàn | `deposited_at` cộng 30 ngày. |
| `released_at` | `timestamptz` | không | — | sàn | |
| `refunded_at` | `timestamptz` | không | — | sàn | |
| `dispute_opened_at` | `timestamptz` | không | — | sàn | |
| `dispute_note` | `text` | không | — | sàn | |
| `resolution_basis` | `text` | không | — | sàn | Căn cứ kết thúc tranh chấp: thoả thuận hai bên hoặc phán quyết của toà. Sàn **không** phán quyết. |
| `dispute_closed_at` | `timestamptz` | không | — | sàn | Lần đóng tranh chấp gần nhất. Thêm ở task T3.C1 (`transaction` V008), đề xuất. |
| `dispute_resolution_kind` | `text` | không | — | sàn | `parties_agreement_notarized` hoặc `court_judgment` (`BR-045`). |
| `dispute_resolution_document_no` | `text` | không | — | sàn | Số văn bản thoả thuận hoặc bản án, quyết định. |
| `dispute_resolution_document_date` | `date` | không | — | sàn | Ngày văn bản. |
| `dispute_resolution_document_sha256` | `bytea` | không | — | sàn | SHA-256 tệp văn bản, 32 byte. Cách lưu tệp: `CC-202`. `chk_escrow_dispute_closed`: có `dispute_closed_at` thì đủ bốn cột căn cứ và `resolution_basis`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (amount_vnd > 0)`, `CHECK (status <> 'disputed' OR dispute_opened_at IS NOT NULL)`.

Quy tắc xử lý tiền cọc:

| Tình huống | Hành động |
|---|---|
| Hợp đồng công chứng xong | Giải ngân cho bên bán trong 2 ngày làm việc. `status = 'released'`. |
| Quá 30 ngày chưa ký hợp đồng | `status = 'overdue'`, hệ thống cảnh báo, cán bộ liên hệ hai bên trước khi xử lý. Không tự hoàn trả. |
| Hồ sơ chuyển `suspended` (văn bản ngăn chặn, tranh chấp đang thụ lý, lệch dữ liệu với iLIS) | Tiền giữ nguyên tại Kho bạc, `status` không đổi; hệ thống không tự sinh `escrow_movement` loại `refund_out` (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`). Xử lý tiền cọc sau tạm dừng theo `CC-121`, `CC-30` `[CẦN CHỐT]`. Khi có lệnh hoàn trả thì hoàn trả nguyên vẹn, `status = 'refunded'`. |
| Hai bên không thống nhất về tiền cọc | `status = 'disputed'`, tiền giữ nguyên tại Kho bạc đến khi có thoả thuận hoặc phán quyết của toà. |

### 8.5 `escrow_movement` — Biến động tiền cọc

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `escrow_deposit_id` | `uuid` FK → `escrow_deposit.id` | có | — | sàn | |
| `movement_type` | `escrow_movement_type` | có | — | sàn | `deposit_in` tiền vào, `release_out` giải ngân, `refund_out` hoàn trả, `adjustment` điều chỉnh. |
| `amount_vnd` | `numeric(18,0)` | có | — | sàn | Số tiền. Luôn dương; chiều do `movement_type` quyết định. |
| `treasury_ref` | `text` | có | — | kho bạc | Mã giao dịch của Kho bạc. Bắt buộc: không có mã Kho bạc thì không được ghi biến động. |
| `occurred_at` | `timestamptz` | có | — | kho bạc | Thời điểm biến động xảy ra ở Kho bạc. |
| `ordered_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ đề nghị, với `release_out` và `refund_out`. |
| `legal_basis` | `text` | không | — | sàn | Căn cứ, ví dụ hợp đồng công chứng số, quyết định tạm dừng hồ sơ. |
| `reconciliation_id` | `uuid` FK → `treasury_reconciliation.id` | không | — | sàn | Bản ghi đối soát xác nhận biến động này. |
| `note` | `text` | không | — | sàn | |
| `created_at` | `timestamptz` | có | `now()` | sàn | |

Ràng buộc: `UNIQUE (treasury_ref)`, `CHECK (amount_vnd > 0)`, `CHECK (movement_type NOT IN ('release_out','refund_out') OR ordered_by_officer_id IS NOT NULL)`.

Bảng này chỉ `INSERT`, không `UPDATE`, không `DELETE`.

### 8.6 `treasury_reconciliation` — Đối soát Kho bạc

Chạy 06:00 và 18:00 hằng ngày.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `sync_job_id` | `uuid` FK → `sync_job.id` | không | — | sàn | Phiên đối soát đã sinh bản ghi này. |
| `reconciled_at` | `timestamptz` | có | `now()` | sàn | Thời điểm đối soát. |
| `treasury_ref` | `text` | không | — | kho bạc | Mã giao dịch trên sao kê Kho bạc. |
| `treasury_amount_vnd` | `numeric(18,0)` | không | — | kho bạc | Số tiền theo Kho bạc. |
| `treasury_memo` | `text` | không | — | kho bạc | Nội dung chuyển khoản người nộp ghi. |
| `treasury_value_date` | `date` | không | — | kho bạc | Ngày giá trị. |
| `payment_transaction_id` | `uuid` FK → `payment_transaction.id` | không | — | sàn | Giao dịch trên sàn đã khớp. |
| `case_id` | `uuid` FK → `transaction_case.id` | không | — | sàn | Hồ sơ đã khớp. |
| `platform_amount_vnd` | `numeric(18,0)` | không | — | sàn | Số tiền theo sàn. |
| `status` | `reconciliation_status` | có | — | sàn | `matched` khớp, `unmatched_reference` không khớp được mã hồ sơ do ghi sai nội dung chuyển khoản, `amount_mismatch` lệch số tiền, `missing_in_treasury` sàn có mà Kho bạc không có, `missing_in_platform` Kho bạc có mà sàn không có, `resolved` cán bộ đã xử lý. |
| `difference_vnd` | `numeric(18,0)` | không | — | sàn | `treasury_amount_vnd` trừ `platform_amount_vnd`. |
| `resolved_by` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ gán thủ công. |
| `resolved_at` | `timestamptz` | không | — | sàn | |
| `resolution_note` | `text` | không | — | sàn | Bắt buộc khi `status = 'resolved'`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (status <> 'resolved' OR (resolved_by IS NOT NULL AND resolution_note IS NOT NULL))`.

Khi lệch, hệ thống **không tự sửa số tiền**; tạo bản ghi `sync_error_queue` mã `e_treasury_ref` cho cán bộ xử lý. Sàn không có thẩm quyền điều chỉnh số thu ngân sách.

---

## 9. Nhóm phản ánh, kiến nghị, khiếu nại

### 9.1 `complaint` — Phản ánh, kiến nghị, khiếu nại, tố cáo

Ba loại với thời hạn trả lời khác nhau: phản ánh và kiến nghị 15 ngày, khiếu nại 30 ngày, tố cáo 30 ngày.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `complaint_code` | `text` | có | — | sàn | `UNIQUE`, dạng `PA-2026-00847`, `KN-2026-00112`, `TC-2026-00009`. |
| `complaint_type` | `complaint_type` | có | — | sàn | `feedback` phản ánh và kiến nghị, `appeal` khiếu nại, `denunciation` tố cáo. |
| `case_id` | `uuid` FK → `transaction_case.id` | không | — | sàn | Hồ sơ liên quan. Rỗng khi không liên quan hồ sơ cụ thể. |
| `reporter_citizen_id` | `uuid` FK → `citizen.id` | có | — | sàn | Người gửi. |
| `reporter_phone_enc` | `bytea` | không | — | sàn | Số liên hệ, mã hoá. |
| `is_identity_protected` | `boolean` | có | `false` | sàn | `true` với `denunciation`: danh tính người tố cáo được bảo vệ, chỉ người có quyền `complaint.view_protected` xem được. |
| `title` | `text` | có | — | sàn | |
| `content` | `text` | có | — | sàn | |
| `declaration_confirmed` | `boolean` | có | `false` | sàn | Công dân đã cam đoan nội dung đúng sự thật. Bắt buộc `true` khi gửi. |
| `status` | `complaint_status` | có | `draft` | sàn | `draft`, `submitted`, `processing`, `answered`, `closed`, `rejected`. |
| `submitted_at` | `timestamptz` | không | — | sàn | |
| `due_at` | `timestamptz` | không | — | sàn | Hạn trả lời: `submitted_at` cộng 15 ngày với `feedback`, cộng 30 ngày với `appeal` và `denunciation`. |
| `assigned_unit` | `text` | không | — | sàn | Đơn vị được chuyển giải trình, ví dụ `Chi nhánh Văn phòng Đăng ký đất đai khu vực I`. |
| `assigned_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `receipt_no` | `text` | không | — | sàn | Số giấy biên nhận cấp ngay khi gửi, có mã tra cứu. |
| `appeal_round` | `smallint` | có | `1` | sàn | `1` khiếu nại lần đầu, `2` khiếu nại lần hai. |
| `related_decision_state_history_id` | `uuid` FK → `case_state_history.id` | không | — | sàn | Quyết định hành chính bị khiếu nại, thường là bản ghi `reject`. |
| `appeal_deadline_at` | `timestamptz` | không | — | sàn | Hạn 30 ngày kể từ ngày nhận quyết định (thời hiệu `[CẦN CHỐT]` `CC-232`). Quá hạn **vẫn nhận** theo `BR-074` (sửa ở task T4.C2; bản trước ghi "quá hạn thì không nhận", trái chương 01): API trả `filed_after_deadline = true` suy từ `submitted_at > appeal_deadline_at`, không thêm cột. |
| `answered_at` | `timestamptz` | không | — | sàn | |
| `closed_at` | `timestamptz` | không | — | sàn | |
| `attachment_keys` | `text[]` | có | `'{}'` | sàn | Khoá tệp kèm theo, mỗi tệp tối đa 10 MB. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (status = 'draft' OR declaration_confirmed = true)`, `CHECK (complaint_type <> 'denunciation' OR is_identity_protected = true)`, `CHECK (appeal_round IN (1,2))`.

### 9.2 `complaint_response` — Văn bản trả lời

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `complaint_id` | `uuid` FK → `complaint.id` | có | — | sàn | |
| `response_no` | `text` | không | — | sàn | Số văn bản trả lời. |
| `content` | `text` | có | — | sàn | Nội dung trả lời, phải nêu rõ căn cứ pháp lý. |
| `legal_basis` | `text` | có | — | sàn | Căn cứ pháp lý của câu trả lời. Bắt buộc. |
| `conclusion` | `text` | có | — | sàn | `upheld` giữ nguyên, `partially_accepted` chấp nhận một phần, `accepted` chấp nhận, `transferred` chuyển cơ quan khác, `not_eligible` không thuộc thẩm quyền. |
| `document_key` | `text` | không | — | sàn | Khoá tệp văn bản trả lời đã ký số. |
| `responded_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `responded_by_unit` | `text` | có | — | sàn | Đơn vị trả lời, ví dụ `Chi cục Thuế`. |
| `signature_id` | `text` | không | — | sàn | |
| `responded_at` | `timestamptz` | có | `now()` | sàn | |
| `is_final` | `boolean` | có | `true` | sàn | `false` khi còn chờ trả lời tiếp. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |
| `seq` | `bigint` identity, `UNIQUE` | có | CSDL cấp | sàn | Thứ tự ghi (task T4.C4, đề xuất; mục 2.8). Văn bản trả lời sau cùng là `seq` lớn nhất. |

Ràng buộc: `CHECK (length(btrim(legal_basis)) > 0)`.

Công dân không đồng ý kết quả thì được khiếu nại lần hai (`complaint.appeal_round = 2`) hoặc khởi kiện hành chính ra toà. Hệ thống chỉ ghi nhận, không phán quyết.

---

## 10. Nhóm hệ thống

### 10.1 `audit_log` — Nhật ký kiểm toán

Bảng bất biến, phân vùng theo tháng, nằm ở schema `blockchain`, **chỉ `blockchain-service` ghi**. Mọi thao tác duyệt, từ chối, sửa dữ liệu pháp lý, kết xuất, thay đổi phân quyền, thay đổi cấu hình đều có một dòng ở đây.

Đường ghi (quyết định ngày 10/12/2026 của người chịu trách nhiệm dự án, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2):

1. Service thực hiện hành động ghi một dòng `outbox_event` có `event_name = 'audit.entry_recorded'` vào schema của chính nó, **trong cùng giao dịch cơ sở dữ liệu** với hành động. Hành động không cam kết thì bản ghi kiểm toán cũng không có; hành động đã cam kết thì bản ghi kiểm toán chắc chắn nằm chờ phát.
2. Job outbox của service phát sự kiện lên Kafka, topic `gddd.domain.audit` ([đặc tả API](04-api.md) mục 4.2).
3. `blockchain-service` tiêu thụ, ghi dòng `audit_log` với `id` bằng `aggregate_id` của sự kiện và `source_event_id` bằng `event_id`; nếu sự kiện mang `ledger_record` (loại bắt buộc ghi mốc) thì nối `transaction_hash_chain` trong cùng giao dịch đó.

Không cấp quyền ghi chéo schema, không mỗi service một `audit_log`. Kafka hay `blockchain-service` ngừng thì bản ghi kiểm toán nằm chờ trong `outbox_event` của service gốc, nghiệp vụ vẫn chạy; không có cờ hay nhánh nào bỏ được bước phát. Bản ghi kiểm toán của chính `blockchain-service` (ví dụ tra cứu mã xác minh) ghi thẳng vào bảng này.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` | có | `gen_random_uuid()` | sàn | Khoá chính kép cùng `occurred_at`. |
| `occurred_at` | `timestamptz` | có | `now()` | sàn | Khoá phân vùng. |
| `category` | `audit_action_category` | có | — | sàn | `auth` đăng nhập, `case_decision` quyết định trên hồ sơ, `data_edit` sửa dữ liệu, `export` kết xuất, `config_change` đổi cấu hình, `permission_change` đổi phân quyền, `integration` xử lý tích hợp, `data_access` truy cập dữ liệu cá nhân. |
| `action_code` | `text` | có | — | sàn | Mã hành động cụ thể, ví dụ `case.approve`, `login.failed`, `report.export`, `permission.update`, `restriction.create`. |
| `action_label` | `text` | có | — | sàn | Nhãn tiếng Việt hiển thị trên màn hình Nhật ký kiểm toán, ví dụ `Duyệt hồ sơ`, `Đăng nhập (sai mật khẩu ×5)`. |
| `actor_kind` | `text` | có | — | sàn | `officer`, `citizen`, `system`, `unknown`. |
| `actor_officer_id` | `uuid` | không | — | sàn | Không đặt khoá ngoài để bảng vẫn ghi được khi tài khoản không tồn tại (`unknown`). |
| `actor_citizen_id` | `uuid` | không | — | sàn | |
| `actor_label` | `text` | có | — | sàn | Tên hoặc tên tài khoản hiển thị, ví dụ `Trần Hải`, `tk: nvbinh`, `unknown`. |
| `actor_role_code` | `text` | không | — | sàn | Vai trò lúc thao tác. |
| `target_type` | `text` | không | — | sàn | Loại đối tượng: `transaction_case`, `land_parcel`, `officer`, `system_setting`, `report_export_request`. |
| `target_id` | `uuid` | không | — | sàn | |
| `target_label` | `text` | không | — | sàn | Nhãn hiển thị, ví dụ `CT-NK-025-148`, `BC-T12-2026`, `user: vttam`. |
| `result` | `audit_result` | có | `success` | sàn | `success`, `failure`, `needs_review`. |
| `admin_unit_code` | `text` | không | — | sàn | Địa bàn liên quan, để lọc nhật ký theo phạm vi dữ liệu. |
| `client_ip` | `inet` | không | — | sàn | |
| `user_agent` | `text` | không | — | sàn | |
| `session_id` | `text` | không | — | sàn | |
| `request_id` | `text` | không | — | sàn | Mã truy vết yêu cầu, khớp với nhật ký kỹ thuật. |
| `source_service` | `text` | có | `blockchain-service` | sàn | Service đã thực hiện hành động và phát sự kiện. |
| `source_event_id` | `uuid` | không | — | sàn | `event_id` của sự kiện `audit.entry_recorded`. `UNIQUE (source_event_id, occurred_at)` nên Kafka giao lại cùng sự kiện không sinh dòng thứ hai (`QT-E1`). Rỗng với bản ghi `blockchain-service` tự ghi. |
| `details` | `jsonb` | có | `'{}'` | sàn | Chi tiết, với `data_edit` chứa `{field, old_value, new_value}`. Dữ liệu cá nhân trong đây lưu dạng che một phần. |
| `is_sensitive` | `boolean` | có | `false` | sàn | Thao tác nhạy cảm. Màn hình Nhật ký kiểm toán đếm riêng chỉ số này. |
| `anchor_mode` | `anchor_mode` | có | `batch` | sàn | `batch` gom lô, `immediate` anchor ngay. |
| `anchor_id` | `uuid` | không | — | sàn | Trỏ tới `blockchain_anchor.id`. Không đặt khoá ngoài để không chặn ghi khi ghi mốc chưa xong. **Chỉ đặt được tại thời điểm `INSERT`** vì bảng này bất biến, nên chỉ dùng với `anchor_mode = 'immediate'`, khi bản ghi `blockchain_anchor` đã tạo trước ở trạng thái `pending`. |
| `merkle_proof` | `jsonb` | không | — | sàn | Đường dẫn Merkle chứng minh bản ghi thuộc lô đã ghi mốc. Cùng giới hạn như `anchor_id`: chỉ đặt được lúc `INSERT`. |
| `record_hash` | `bytea` | có | — | sàn | `sha256` của nội dung bản ghi, là lá của cây Merkle. |
| `ledger_record_type` | `ledger_record_type` | không | — | sàn | `ledger_record.record_type` của sự kiện `audit.entry_recorded`; rỗng khi hành động không thuộc loại bắt buộc ghi mốc. Thêm ở task T2.C2, đề xuất của tài liệu. |
| `ledger_record_id` | `uuid` | không | — | sàn | `ledger_record.record_id`. Cùng `ledger_record_type` trỏ tới `transaction_hash_chain (record_type, record_id)`. `chk_audit_ledger_record`: hai cột cùng có hoặc cùng rỗng. |

Phân vùng `PARTITION BY RANGE (occurred_at)`, mỗi tháng một phân vùng, tạo trước 3 tháng bằng job, cộng phân vùng `DEFAULT` để không mất bản ghi khi job chưa chạy (mục 13). Giữ tối thiểu `[CẦN CHỐT]` thời hạn lưu nhật ký kiểm toán theo quy định lưu trữ của thành phố — Sở Nông nghiệp và Môi trường và cơ quan lưu trữ trả lời. Không gỡ phân vùng khi chưa có quyết định này.

Trigger `trg_audit_log_immutable` chặn `UPDATE` và `DELETE`. Chỉ tài khoản cơ sở dữ liệu của `blockchain-service` có quyền `INSERT`; tài khoản đọc nhật ký chỉ có `SELECT`.

Hệ quả phải biết khi lập trình: vì bảng bất biến, hai cột `anchor_id` và `merkle_proof` **không thể điền sau khi bản ghi đã chèn**, còn ghi mốc là tác vụ bất đồng bộ chạy sau khi giao dịch cơ sở dữ liệu đã cam kết ([bảo mật](09-bao-mat.md) mục 9.6). Thêm vào đó, từ giai đoạn 2a một bản ghi được ghi mốc lên **hai lớp** cùng lúc, nên một cột vô hướng không biểu diễn được. Vì vậy **nguồn chuẩn cho liên kết giữa bản ghi và lô ghi mốc là `anchor_record_link`** (mục 10.2a), không phải hai cột trên.

### 10.1a `transaction_hash_chain` — Chuỗi băm nội bộ, lớp 1 của sổ cái

Đây là **lớp 1 trong ba lớp sổ cái** theo lộ trình hybrid đã chốt ([bảo mật](09-bao-mat.md) mục 9.6): chuỗi băm nội bộ trong PostgreSQL. Lớp này là **sổ cái primary của giai đoạn 1 và giai đoạn 2a**, rồi thành **backup từ giai đoạn 2b** khi mạng Hyperledger Besu riêng cấp tỉnh lên primary. Bảng bất biến, chỉ `INSERT`.

Khác với `audit_log`: `audit_log` ghi mọi hành vi để tra cứu và giám sát; bảng này chỉ ghi những bản ghi thuộc danh sách bắt buộc ghi mốc, kèm chữ ký số PKI và dấu thời gian RFC 3161, và là chuỗi liên tục dùng làm chứng cứ.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | Khoá chính. |
| `seq` | `bigint` | có | `GENERATED ALWAYS AS IDENTITY` | sàn | Thứ tự tuyệt đối trong chuỗi, `UNIQUE`. Là mốc neo để đối chiếu ba lớp. Trigger `trg_thc_chain_link` cấp lại giá trị bằng `nextval()` **sau** khi lấy khoá khuyến nghị (task T2.C2, sửa lỗi), nên thứ tự `seq` trùng thứ tự nối chuỗi; `seq` có thể có khoảng trống. |
| `record_type` | `ledger_record_type` | có | — | sàn | Loại bản ghi được ghi lên sổ cái. Danh sách đóng, đúng bằng danh sách hành vi bắt buộc ghi mốc. |
| `record_id` | `uuid` | có | — | sàn | Bản ghi nguồn. Không đặt khoá ngoài vì trỏ tới nhiều bảng. |
| `source_table` | `text` | có | — | sàn | Tên bảng chứa bản ghi nguồn, để truy ngược. |
| `record_hash` | `bytea` | có | — | sàn | `sha256` của bản tuần tự hoá chuẩn của bản ghi nguồn. Là **lá** của cây Merkle khi gom lô. Đúng 32 byte. |
| `prev_chain_hash` | `bytea` | có | — | sàn | **Băm của bản ghi trước**: `chain_hash` của bản ghi liền trước. Bản ghi đầu chuỗi dùng 32 byte `0x00`. `UNIQUE` để chặn chuỗi phân nhánh. |
| `chain_hash` | `bytea` | có | — | sàn | **Băm của bản ghi này ở mức chuỗi**: `sha256(prev_chain_hash || record_hash || int8send(seq))`. `UNIQUE`. |
| `canonicalization_version` | `smallint` | có | `1` | sàn | Phiên bản cách tuần tự hoá. Cách tuần tự hoá không được đổi; nếu buộc phải đổi thì tăng giá trị này, không sửa bản ghi cũ. |
| `decided_by_ref` | `text` | không | — | sàn | Mã người quyết định dạng không nhận dạng được từ bên ngoài: băm của `officer.id` kèm muối hệ thống. **Không lưu định danh thật.** |
| `occurred_at` | `timestamptz` | có | — | sàn | Thời điểm quyết định. |
| `pki_signature` | `bytea` | không | — | sàn | Chữ ký số trên `record_hash`, bằng chứng thư của CA được công nhận (Nghị định 130/2018/NĐ-CP). |
| `pki_signature_info` | `jsonb` | không | — | sàn | Thông tin chứng thư: tổ chức cấp, số serial, thuật toán, hiệu lực lúc ký. |
| `tsa_token` | `bytea` | không | — | sàn | `TimeStampToken` theo **RFC 3161**. |
| `tsa_authority` | `text` | không | — | sàn | Tổ chức cấp dấu thời gian. |
| `tsa_timestamp` | `timestamptz` | không | — | sàn | Thời điểm trên dấu thời gian. |
| `created_at` | `timestamptz` | có | `now()` | sàn | |

Ràng buộc chống sửa, bốn thứ dùng đồng thời:

1. Trigger `trg_thc_immutable` chặn `UPDATE` và `DELETE`. Tài khoản ứng dụng chỉ có quyền `INSERT` và `SELECT`.
2. Trigger `trg_thc_chain_link` (`BEFORE INSERT`) lấy khoá khuyến nghị `761001`, cấp `seq`, rồi **tự tính** `prev_chain_hash` và `chain_hash` từ bản ghi cuối chuỗi. Ứng dụng không đặt được hai giá trị này, nên không tự dựng được một chuỗi giả.
3. `UNIQUE (prev_chain_hash)` chặn chuỗi phân nhánh: không có hai bản ghi cùng nhận một bản ghi trước.
4. WAL của PostgreSQL, cộng tác vụ cron kiểm toàn vẹn chạy lại toàn chuỗi theo chu kỳ.

Ràng buộc khác: `octet_length` của `record_hash`, `prev_chain_hash`, `chain_hash` đều đúng 32 byte; `chk_thc_tsa` buộc có `tsa_authority` và `tsa_timestamp` khi có `tsa_token`.

Kết quả kiểm toàn vẹn của cron **không ghi lại vào bảng này** — bảng bất biến nên không có cột `last_checked_at` — mà ghi vào nhật ký giám sát, xem [phi chức năng](10-phi-chuc-nang.md).

### 10.2 `blockchain_anchor` — Lô ghi mốc trên một lớp sổ cái

Một bản ghi là **một lô ghi mốc trên một lớp**. Ba lớp theo lộ trình hybrid: `local_hash_chain` (lớp 1, mục 10.1a), `besu` (lớp 2, mạng Hyperledger Besu riêng cấp tỉnh, 4 validator, IBFT 2.0), `ndachain` (lớp 3, blockchain quốc gia).

Cùng một lô logic ghi lên nhiều lớp thì có **nhiều bản ghi cùng `anchor_group_id`**, khác `network`, khác `anchor_role`. Đó là cách biểu diễn **ghi kép (dual-write) của giai đoạn 2a**: lớp 1 là primary, Besu là secondary, đối chiếu bằng `cross_check_status`. **Cutover ở giai đoạn 2b chỉ là đổi `anchor_role` và khoá cấu hình `ledger_primary_network`, không phải sửa lược đồ.**

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `anchor_group_id` | `uuid` | có | `gen_random_uuid()` | sàn | Mã lô logic. Các bản ghi của cùng một lô trên các lớp khác nhau dùng chung giá trị này. |
| `anchor_mode` | `anchor_mode` | có | — | sàn | `batch` hoặc `immediate`. |
| `network` | `anchor_network` | có | `local_hash_chain` | sàn | Lớp ghi mốc: `local_hash_chain`, `besu`, `ndachain`. Mặc định là lớp primary của pha hiện tại. |
| `anchor_role` | `anchor_role` | có | `primary` | sàn | `primary` là sổ cái đối chiếu của pha hiện tại; `secondary` là lớp ghi kép; `archive` là lớp giữ lịch sử sau khi đã chuyển pha (Besu làm archive node từ giai đoạn 3). |
| `merkle_root` | `bytea` | có | — | sàn | Gốc cây Merkle của lô. Với `immediate` là băm của một bản ghi. Các lớp của cùng một lô phải có `merkle_root` bằng nhau — đó là điều kiện đối chiếu. |
| `event_count` | `integer` | có | — | sàn | Số sự kiện trong lô. |
| `window_from` | `timestamptz` | không | — | sàn | Khoảng thời gian lô bao phủ. |
| `window_to` | `timestamptz` | không | — | sàn | |
| `chain_id` | `text` | không | — | sàn | Chain ID của mạng EVM. Chỉ có với `besu` và `ndachain`. Giai đoạn 3 migrate Besu sang NDAChain thì tầng ứng dụng **chỉ đổi RPC endpoint và chain ID**, nên giá trị này ghi trên từng lô để bản ghi tự nói nó thuộc mạng nào. |
| `tx_hash` | `text` | không | — | sàn | Mã giao dịch trên lớp đó. `UNIQUE (network, tx_hash)` khi không rỗng — mã giao dịch chỉ duy nhất trong phạm vi một lớp. |
| `block_number` | `bigint` | không | — | sàn | Số khối. Chỉ có với `besu` và `ndachain`. |
| `status` | `anchor_status` | có | `pending` | sàn | `pending` chờ gửi, `submitted` đã gửi chờ xác nhận, `confirmed` đã xác nhận, `failed` lỗi. |
| `cross_check_status` | `anchor_cross_check_status` | có | `not_applicable` | sàn | Kết quả đối chiếu với lớp primary cùng lô: `not_applicable`, `pending`, `matched`, `mismatched`. Chỉ bản ghi `secondary` mới có giá trị khác `not_applicable`. |
| `cross_checked_at` | `timestamptz` | không | — | sàn | Bắt buộc khi `cross_check_status` là `matched` hoặc `mismatched`. |
| `cross_check_note` | `text` | không | — | sàn | Diễn giải khi lệch. `mismatched` là sự cố toàn vẹn, phải điều tra, không tự hoà giải. |
| `submitted_at` | `timestamptz` | không | — | sàn | |
| `confirmed_at` | `timestamptz` | không | — | sàn | |
| `retry_count` | `smallint` | có | `0` | sàn | |
| `last_error` | `text` | không | — | sàn | |
| `tsa_token` | `bytea` | không | — | sàn | `TimeStampToken` RFC 3161 trên `merkle_root` của lô. Thêm ở task T2.C2, đề xuất của tài liệu. |
| `tsa_authority` | `text` | không | — | sàn | Tổ chức cấp dấu thời gian của lô. |
| `tsa_timestamp` | `timestamptz` | không | — | sàn | Thời điểm trên dấu thời gian của lô. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc:

| Tên | Nội dung |
|---|---|
| `chk_anchor_event_count` | `event_count > 0`. |
| `chk_anchor_tsa` | Có `tsa_token` thì phải có `tsa_authority` và `tsa_timestamp` (như `chk_thc_tsa`). |
| `chk_anchor_local_no_block` | Lớp `local_hash_chain` không có `block_number` và không có `chain_id`: hai cột đó chỉ thuộc hai lớp EVM. |
| `chk_anchor_cross_check` | Chỉ `anchor_role = 'secondary'` được có `cross_check_status` khác `not_applicable`. |
| `chk_anchor_cross_checked_at` | `matched` và `mismatched` buộc có `cross_checked_at`. |
| `uq_anchor_group_network` | Một lô logic có nhiều nhất một bản ghi trên mỗi lớp. |
| `uq_anchor_group_primary` | Một lô logic có **đúng một** lớp primary. Đây là ràng buộc giữ cho mã xác minh của công dân luôn giải được về một lớp duy nhất ở pha hiện tại. |
| `uq_anchor_tx_hash` | `UNIQUE (network, tx_hash)` khi `tx_hash` không rỗng. |

Hành động nghiệp vụ **không chờ** ghi mốc thành công. Lớp nào gián đoạn thì bản ghi của lớp đó ở `pending` và màn hình Tích hợp hệ thống báo tồn; trạng thái này không ảnh hưởng trạng thái nghiệp vụ của hồ sơ. Xem `ADR-005` và [bảo mật](09-bao-mat.md) mục 9.6.

`[CẦN CHỐT]` Giao diện kỹ thuật của NDAChain (giao thức, cách xác thực, cách lấy `tx_hash` và `block_number`, chain ID được cấp) và hạn mức giao dịch mỗi ngày. Ai trả lời: đơn vị quản lý NDAChain, qua Sở Nông nghiệp và Môi trường. Với lớp `besu` thì các giá trị này do bản triển khai tự quyết vì mạng là của thành phố.

### 10.2a `anchor_record_link` — Bản ghi nguồn thuộc lô ghi mốc nào

Bảng bất biến, chỉ `INSERT`. Trả lời một câu hỏi: **bản ghi X đã ghi mốc ở lô nào, trên lớp nào.**

Cần một bảng riêng vì hai lý do, cả hai đều là ràng buộc thật, không phải lựa chọn thẩm mỹ:

1. `audit_log` bất biến, nên `audit_log.anchor_id` chỉ đặt được lúc `INSERT`, còn ghi mốc là tác vụ bất đồng bộ chạy sau khi giao dịch đã cam kết.
2. Từ giai đoạn 2a một bản ghi được ghi mốc lên **hai lớp** cùng lúc, nên một cột vô hướng không biểu diễn được.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `anchor_id` | `uuid` FK → `blockchain_anchor.id` | có | — | sàn | Lô ghi mốc trên một lớp cụ thể. |
| `record_type` | `ledger_record_type` | có | — | sàn | |
| `record_id` | `uuid` | có | — | sàn | Bản ghi nguồn. Không đặt khoá ngoài vì trỏ tới nhiều bảng. |
| `record_hash` | `bytea` | có | — | sàn | Lá của cây Merkle, đúng 32 byte. Phải bằng `transaction_hash_chain.record_hash` của cùng bản ghi. |
| `hash_chain_seq` | `bigint` FK → `transaction_hash_chain.seq` | không | — | sàn | Vị trí trong chuỗi băm nội bộ, để đối chiếu được ba lớp với nhau. |
| `leaf_index` | `integer` | không | — | sàn | Vị trí lá trong cây Merkle của lô. |
| `merkle_proof` | `jsonb` | không | — | sàn | Đường dẫn Merkle chứng minh bản ghi thuộc lô. |
| `created_at` | `timestamptz` | có | `now()` | sàn | |

Ràng buộc: `UNIQUE (anchor_id, record_type, record_id)`; `octet_length(record_hash) = 32`; `leaf_index >= 0`.

**Cách giải mã xác minh của công dân** — đây là điểm dễ làm sai nhất, vì pha đổi thì nguồn đối chiếu đổi. Không được viết cứng một lớp nào:

```sql
SELECT ba.network, ba.tx_hash, ba.status
  FROM anchor_record_link arl
  JOIN blockchain_anchor g  ON g.id = arl.anchor_id
  JOIN blockchain_anchor ba ON ba.anchor_group_id = g.anchor_group_id
                           AND ba.anchor_role = 'primary'
 WHERE arl.record_type = $1 AND arl.record_id = $2;
```

Truy vấn này luôn trả về lớp primary của pha hiện tại, kể cả sau cutover, vì `uq_anchor_group_primary` bảo đảm mỗi lô có đúng một lớp primary.

### 10.2b `security_alert_review` — Ghi nhận đã xem cảnh báo bảo mật

Thêm ở task T2.C3 (`../db/blockchain/migrations/V004__security_alert_review.sql`), đề xuất của tài liệu cho [màn hình](07-man-hinh.md) A-10, A-16. Cảnh báo bảo mật là dòng `audit_log` do `blockchain-service` ghi khi nhận `security.alert_raised` (`action_code = security.alert.<alert_code>`, danh mục ở [bảo mật](09-bao-mat.md) mục 9.5 (danh mục mã cảnh báo)). `audit_log` bất biến nên việc ghi nhận nằm ở bảng riêng; bảng này cũng bất biến (trigger chặn `UPDATE`, `DELETE`). Ghi nhận không xoá, không ẩn cảnh báo.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `audit_log_id`, `audit_occurred_at` | `uuid`, `timestamptz` | có | — | sàn | Khoá ngoài kép tới `audit_log (id, occurred_at)`. `UNIQUE (audit_log_id)`: mỗi cảnh báo một ghi nhận. |
| `reviewed_by` | `uuid` | có | — | sàn | Cán bộ ghi nhận; tham chiếu `officer.id`, không khoá ngoại (khác schema). |
| `reviewed_at` | `timestamptz` | có | `now()` | sàn | |
| `outcome` | `text` | có | — | sàn | `false_positive` không phải sự cố, `handled` đã xử lý, `escalated` chuyển bộ phận an toàn thông tin. |
| `note` | `text` | có | — | sàn | Không rỗng. |
| `created_at` | `timestamptz` | có | `now()` | sàn | |

### 10.2c `verification_code` — Mã xác minh của công dân

Thêm ở task T2.C10 (`../db/blockchain/migrations/V005__verification_code.sql`), **đề xuất mặc định của tài liệu** từ báo cáo V2 lỗi L1; `CC-103` (nguồn của mã xác minh) **vẫn mở**. Mã xác minh là khoá tra cứu cho công dân, khác mã giao dịch trên sổ cái ([bảo mật](09-bao-mat.md) mục 9.6 "Mã xác minh và mã giao dịch"; [API](04-api.md) `QT-VC3`, `QT-VC9`, `QT-VC10`). Bảng bất biến, chỉ `INSERT`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `code` | `text` | có | — | sàn | 16 byte ngẫu nhiên an toàn, base64url không đệm, đúng 22 ký tự. `UNIQUE` (`uq_vc_code`), `chk_vc_code_format` (`^[A-Za-z0-9_-]{21}[AQgw]$`). |
| `record_type` | `ledger_record_type` | có | — | sàn | Bản ghi được ghi mốc. `UNIQUE (record_type, record_id)` (`uq_vc_record`): mỗi bản ghi nhiều nhất một mã. |
| `record_id` | `uuid` | có | — | sàn | |
| `anchor_id` | `uuid` FK → `blockchain_anchor.id` | có | — | sàn | Lô primary `confirmed` tại lúc gán. Tra cứu vẫn tính trên lớp đang là primary của lô (mục 10.2a), không trên cột này. |
| `assigned_at` | `timestamptz` | có | `now()` | sàn | |

Trigger `trg_vc_guard` chặn gán mã khi (`record_type`, `record_id`) chưa thuộc `anchor_record_link` của chính `anchor_id`, hoặc lô đó không phải `anchor_role = 'primary'` ở `status = 'confirmed'`: không bao giờ có mã khi chưa ghi mốc (CLAUDE.md ràng buộc 6). `trg_vc_immutable` (`forbid_update_delete`) chặn sửa, xoá; `svc_blockchain` chỉ `SELECT`, `INSERT`. Schema `blockchain` không bật chính sách hàng; bảng chỉ đọc qua `blockchain-service`, và trang tra cứu công khai không trả cột nào ngoài bốn trường của `QT-VC8`. Phép thử: `specs/kiem-thu-rang-buoc.sql` T59.

### 10.3 `integration_endpoint` — Đầu nối hệ thống ngoài

Tám đầu nối, trong đó Toà án nhân dân và Cơ sở dữ liệu quốc gia về doanh nghiệp chưa kết nối.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | `ilis`, `vneid`, `payment_gateway`, `treasury`, `tax`, `notary`, `court`, `business_registry`. |
| `name` | `text` | có | — | sàn | Tên hiển thị, ví dụ `VNPT iLIS`. |
| `owner_agency` | `text` | có | — | sàn | Cơ quan chủ quản, ví dụ `Bộ Công an`, `Văn phòng Chính phủ`. |
| `purpose` | `text` | có | — | sàn | Mục đích, ví dụ `Hệ thống đăng ký đất đai`, `Xác định nghĩa vụ tài chính`. |
| `status` | `integration_status` | có | `not_connected` | sàn | `healthy` ổn định, `degraded` chậm, `down` không gọi được, `not_connected` chưa kết nối. |
| `base_url` | `text` | không | — | sàn | Địa chỉ dịch vụ. Không chứa thông tin xác thực. |
| `auth_method` | `text` | không | — | sàn | `mtls`, `oauth2_client_credentials`, `api_key_signed`, `manual_entry`. |
| `sync_mode` | `text` | có | `manual_entry` | sàn | `realtime`, `scheduled`, `manual_entry`. |
| `sync_schedule_cron` | `text` | không | — | sàn | Lịch đồng bộ dạng cron, ví dụ `0 2 * * *` cho iLIS toàn bộ, `0 */2 * * *` cho iLIS thay đổi, `0 6,18 * * *` cho đối soát Kho bạc, `0 22 * * 5` cho lớp quy hoạch. |
| `avg_latency_ms` | `integer` | không | — | sàn | Độ trễ trung bình đo được. |
| `latency_warning_ms` | `integer` | có | `1000` | sàn | Ngưỡng cảnh báo độ trễ. |
| `last_sync_at` | `timestamptz` | không | — | sàn | |
| `last_success_at` | `timestamptz` | không | — | sàn | |
| `pending_error_count` | `integer` | có | `0` | sàn | Số bản ghi lỗi chờ cán bộ xử lý. |
| `call_count_24h` | `integer` | có | `0` | sàn | |
| `success_rate_24h` | `numeric(5,2)` | không | — | sàn | Tỷ lệ thành công phần trăm. |
| `circuit_state` | `text` | có | `closed` | sàn | Trạng thái bộ ngắt mạch: `closed`, `open`, `half_open`. |
| `risk_note` | `text` | không | — | sàn | Ghi chú rủi ro, ví dụ với `court`: văn bản ngăn chặn và bản án đang nhập tay, quyết định áp dụng biện pháp khẩn cấp có thể đến sau khi hồ sơ đã sang bước công chứng. |
| `is_active` | `boolean` | có | `true` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 10.4 `sync_job` — Phiên đồng bộ

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `endpoint_code` | `text` FK → `integration_endpoint.code` | có | — | sàn | |
| `job_type` | `sync_job_type` | có | — | sàn | `ilis_full`, `ilis_delta`, `treasury_reconcile`, `planning_layer`, `tax_obligation`, `notary_contract`, `population_check`. |
| `trigger_kind` | `text` | có | `schedule` | sàn | `schedule` theo lịch, `manual` cán bộ chạy thủ công, `event` theo sự kiện. |
| `triggered_by` | `uuid` FK → `officer.id` | không | — | sàn | Bắt buộc khi `trigger_kind = 'manual'`. |
| `status` | `sync_job_status` | có | `queued` | sàn | `queued`, `running`, `succeeded`, `failed`, `partial`. |
| `started_at` | `timestamptz` | không | — | sàn | |
| `finished_at` | `timestamptz` | không | — | sàn | |
| `records_read` | `integer` | có | `0` | sàn | |
| `records_matched` | `integer` | có | `0` | sàn | |
| `records_updated` | `integer` | có | `0` | sàn | |
| `records_error` | `integer` | có | `0` | sàn | |
| `cursor_from` | `text` | không | — | sàn | Mốc đọc thay đổi lần trước, để đồng bộ gia tăng. |
| `cursor_to` | `text` | không | — | sàn | |
| `error_summary` | `text` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (trigger_kind <> 'manual' OR triggered_by IS NOT NULL)`.

Phạm vi đọc (đề xuất của tài liệu, task T2.C6, `[CẦN CHỐT]` `CC-184`): `sync_job` là phiên kỹ thuật của một đầu nối trên toàn thành phố, không có cột phường, xã, không có chính sách hàng và không chứa hồ sơ nghiệp vụ hay dữ liệu cá nhân (chỉ số đếm, mốc đọc, `error_summary`). Ràng buộc 10 (phạm vi dữ liệu theo đơn vị hành chính) áp cho hồ sơ nghiệp vụ, nên lịch sử phiên đồng bộ đọc toàn thành phố cho mọi vai trò có `integration.log.read` ([API](04-api.md) mục 3.14). Hệ quả: `error_summary` **không được** chứa tên, số định danh hay nội dung hồ sơ; chi tiết từng bản ghi lệch nằm ở `sync_error_queue` (bảng có chính sách hàng).

### 10.5 `sync_error_queue` — Hàng đợi lỗi đồng bộ

Bản ghi không tự đồng bộ được, cần cán bộ địa chính quyết định cách xử lý. Hệ thống **không tự ghi đè dữ liệu gốc**.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `endpoint_code` | `text` FK → `integration_endpoint.code` | có | — | sàn | |
| `sync_job_id` | `uuid` FK → `sync_job.id` | không | — | sàn | Phiên đồng bộ phát hiện lỗi. |
| `error_code` | `sync_error_code` | có | — | sàn | `e_mismatch_owner` tên chủ sử dụng trên sàn khác hồ sơ địa chính, `e_area_diff` diện tích lệch quá 0,5% giữa trích lục bản đồ và Giấy chứng nhận, `e_addr_unresolved` địa chỉ cũ tách vào nhiều đơn vị hành chính mới, `e_treasury_ref` giao dịch nộp tiền không khớp mã hồ sơ, `e_cert_not_found` không tìm thấy Giấy chứng nhận, `e_other`. |
| `error_message` | `text` | có | — | sàn | Diễn giải tiếng Việt cho cán bộ. |
| `parcel_id` | `uuid` FK → `land_parcel.id` | không | — | sàn | Thửa đất liên quan. |
| `case_id` | `uuid` FK → `transaction_case.id` | không | — | sàn | Hồ sơ liên quan. |
| `payment_transaction_id` | `uuid` FK → `payment_transaction.id` | không | — | sàn | Giao dịch thanh toán liên quan. |
| `ilis_parcel_id` | `text` | không | — | iLIS | Mã thửa phía iLIS (đầu nối `ilis`). Thêm ở task T1.C5: phân biệt lỗi của các thửa chưa có bản sao trên sàn (`parcel_id` rỗng). `integration-gateway` ghi cho mọi lỗi của đầu nối `ilis` khi biết mã. Không rỗng nếu có. |
| `platform_value` | `jsonb` | không | — | sàn | Giá trị theo sàn. Với dòng có `reconcile_request_id`: nội dung công dân khai trong yêu cầu đối chiếu, dạng `{"source": "citizen_reconcile_request", "certificate_no", "map_sheet_no"?, "parcel_no"?, "admin_unit_code"?, "note"?}`; khoá tuỳ chọn vắng mặt khi công dân không khai, không ghi chuỗi rỗng; không có khoá nào khác. Dòng do đồng bộ phát hiện không được mang `source = citizen_reconcile_request` (`chk_seq_reconcile_value`, `NOT VALID` cho dòng cũ). Giao diện A-11 ghi nhãn cột này là "Công dân khai" với dòng có `reconcile_request_id`. Quy ước thêm ở task T2.C7 (`land_parcel` V011), đề xuất. |
| `external_value` | `jsonb` | không | — | sàn | Giá trị theo hệ thống ngoài. Rỗng với dòng có `reconcile_request_id`: `IlisService.QueueReconcileRequest` không gọi iLIS (task T2.C7, `chk_seq_reconcile_value`). |
| `occurrence_count` | `integer` | có | `1` | sàn | Số lần lặp cùng loại lỗi trên cùng đối tượng. |
| `first_seen_at` | `timestamptz` | có | `now()` | sàn | Lần đầu phát hiện, hiển thị `lần đầu 02/12/2026`. |
| `last_seen_at` | `timestamptz` | có | `now()` | sàn | |
| `status` | `sync_error_status` | có | `open` | sàn | `open` chờ xử lý, `investigating` đang xác minh, `resolved` đã xử lý, `ignored` bỏ qua có lý do. |
| `resolution_action` | `text` | không | — | sàn | `confirm_external` lấy theo hệ thống ngoài, `confirm_platform` giữ theo sàn và đề nghị sửa ở nguồn, `select_admin_unit` chọn đơn vị hành chính, `manual_assign` gán thủ công, `no_action`. |
| `resolved_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `resolved_at` | `timestamptz` | không | — | sàn | |
| `resolution_note` | `text` | không | — | sàn | Bắt buộc khi `status` là `resolved` hoặc `ignored`. |
| `locked_parcel` | `boolean` | có | `false` | sàn | Lỗi này đã làm `land_parcel.trade_status = 'locked'`. |
| `admin_unit_code` | `text` | không | — | sàn | Phường, xã nơi có thửa (`AC-001`). Rỗng khi chưa biết (thửa chưa có trên sàn): chỉ cán bộ có phạm vi toàn thành phố thấy. Thêm ở task T2.C2, đề xuất của tài liệu. |
| `admin_unit_candidate_codes` | `text[]` | có | `'{}'` | sàn | Đơn vị ứng viên khi địa chỉ cũ chưa giải được (`e_addr_unresolved`): cán bộ của mọi đơn vị ứng viên đều thấy (`AC-002`). Thêm ở task T2.C2. |
| `reconcile_request_id` | `uuid` | không | — | sàn | `request_id` của yêu cầu đối chiếu do công dân gửi (`POST /me/parcels/reconcile-request`, [API](04-api.md) QT-P5). Thêm ở task T2.C5 (`land_parcel` V009), đề xuất. Chỉ mục duy nhất một phần `uq_sync_error_reconcile_request`. |
| `requested_by_citizen_id` | `uuid` | không | — | sàn | Công dân gửi yêu cầu đối chiếu. Tham chiếu `identity.citizen(id)`, không khoá ngoại. Thêm ở task T2.C5. |
| `request_payload_sha256` | `bytea` | không | — | sàn | SHA-256 (32 byte) thân yêu cầu dạng chuẩn; cùng `request_id` khác băm thì từ chối. Ba cột cùng có hoặc cùng rỗng, và khi có thì `error_code = 'e_cert_not_found'` (`chk_seq_reconcile_request`). Thêm ở task T2.C5. |
| `treasury_reconciliation_id` | `uuid` | không | — | sàn | Dòng đối soát Kho bạc của mục `e_treasury_ref` (`BR-046`), ghi qua `TreasuryService.QueueTreasuryRefMismatch`. Chỉ có ở dòng `error_code = 'e_treasury_ref'` (`chk_seq_treasury_recon`); chỉ mục duy nhất `uq_sync_error_treasury_recon`, và là biểu thức thứ bảy của `uq_sync_error_target`. Thêm ở task T3.C1 (`land_parcel` V013), đề xuất. |
| `resolution_audit_log_id` | `uuid` | không | — | sàn | Id dòng nhật ký kiểm toán của quyết định xử lý (`aggregate_id` của `audit.entry_recorded`, tức `blockchain.audit_log.id`), cũng là `ledger_record.record_id` của `sync_error_resolution` ([bảo mật](09-bao-mat.md) mục 9.6 "Khoá ghi mốc", [API](04-api.md) QT-I9). Ghi cùng câu lệnh với phán quyết. Dòng đã đóng (`resolved`, `ignored`) phải có, chỉ có khi có `resolution_action` (`chk_seq_resolution_audit`, `NOT VALID` cho dòng cũ); không trùng giữa hai dòng (`uq_sync_error_resolution_audit`). Thêm ở task T2.C6 (`land_parcel` V010), đề xuất. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Chính sách hàng (task T2.C2, `land_parcel/migrations/V008__sync_error_scope.sql`): bảng chứa tên chủ sử dụng theo sàn và theo iLIS nên lọc phạm vi ở tầng cơ sở dữ liệu. `p_sync_error_scope` theo `common.app_case_unit_in_scope(admin_unit_code, cardinality(admin_unit_candidate_codes) > 0, admin_unit_candidate_codes)` (loại phiên mang `system_admin`, ràng buộc 9); `p_sync_error_system` cho tiến trình nền (`app.actor_kind = system`) của `integration-gateway` và `land-parcel-service`.

Ràng buộc: `UNIQUE (endpoint_code, error_code, parcel_id, payment_transaction_id, ilis_parcel_id, reconcile_request_id) WHERE status IN ('open','investigating')` dưới dạng chỉ mục duy nhất **một phần** `uq_sync_error_target` với `COALESCE` để gom lỗi lặp **trong lúc bản ghi còn mở** (thêm `ilis_parcel_id` ở T1.C5: trước đó mọi lỗi cùng loại của các thửa chưa có trên sàn gộp thành một bản ghi; thêm `reconcile_request_id` ở T2.C5 để mỗi yêu cầu đối chiếu của công dân là một bản ghi; thành chỉ mục một phần ở T2.C7, `land_parcel` V011). Mệnh đề `ON CONFLICT` của bộ đồng bộ phải liệt kê đủ sáu biểu thức **kèm vị từ** `WHERE status IN ('open', 'investigating')`; câu ghi yêu cầu đối chiếu của công dân dùng đích `ON CONFLICT (reconcile_request_id) WHERE reconcile_request_id IS NOT NULL` (`uq_sync_error_reconcile_request` không phụ thuộc trạng thái: một `request_id` một dòng trong cả vòng đời). `CHECK (status NOT IN ('resolved','ignored') OR resolution_note IS NOT NULL)`; `chk_seq_reconcile_value` (hình dạng `platform_value`, `external_value` của dòng yêu cầu đối chiếu, xem hai dòng trên).

**Lệch tái phát** (đề xuất của tài liệu, task T2.C7, `[CẦN CHỐT]` `CC-186`). Trước T2.C7 chỉ mục duy nhất không phân biệt trạng thái, nên khi bản ghi của một đối tượng đã `resolved` hoặc `ignored` thì mọi lần lệch sau của cùng đối tượng va vào dòng đã đóng và bị bỏ qua lặng lẽ: lệch mới không vào hàng đợi, thửa không bị khoá, trái ràng buộc 3. Quy tắc từ T2.C7, `integration-gateway` thực hiện khi bộ đồng bộ phát hiện lệch:

1. Có dòng mở (`open`, `investigating`) cùng khoá: gom vào dòng đó như trước (`occurrence_count + 1`, `last_seen_at`, cập nhật `platform_value`, `external_value`, `sync_job_id`). Không phát lại sync.error_queued.
2. Không có dòng mở: tra dòng đã đóng gần nhất cùng khoá năm biểu thức đầu (`idx_sync_error_target_closed`, theo `resolved_at`), **chỉ trong các dòng `reconcile_request_id IS NULL`** (task T2.C8, báo cáo T2.10e, đề xuất): dòng yêu cầu đối chiếu của công dân không bao giờ là "quyết định đóng gần nhất" của một lệch do đồng bộ phát hiện, kể cả khi trùng `endpoint_code`, `error_code` (`e_cert_not_found`) và cùng `parcel_id`, `ilis_parcel_id` rỗng; `idx_sync_error_target_closed` không chứa cột `reconcile_request_id` nên vị từ này phải có trong câu tra. Nếu dòng đó có `resolution_action = 'confirm_platform'` hoặc `status = 'ignored'`, **và** `platform_value`, `external_value` của lần lệch này bằng đúng (so sánh `jsonb`) giá trị lưu trên dòng đó, thì **không mở dòng mới**: cán bộ đã quyết đúng sự lệch ấy và nguồn chưa sửa. Chỉ cập nhật `occurrence_count + 1`, `last_seen_at`, `updated_at` và `version + 1` của dòng đã đóng (task T2.C8, đề xuất: bước này vẫn là một lần sửa dòng nên tăng `version` như mọi câu `UPDATE` khác, để khoá lạc quan của `POST /admin/sync-errors/{id}/resolve` và màn A-11 thấy dòng đã đổi); **không** sửa `status`, `resolution_*`, `resolved_*`, `resolution_audit_log_id`, `platform_value`, `external_value`, `locked_parcel`, không phát sự kiện. Vì vậy `platform_value` và `external_value` của lỗi đồng bộ không được chứa trường thay đổi mỗi lượt (thời điểm đọc, mã phiên).
3. Mọi trường hợp còn lại (chưa từng có dòng, hoặc quyết định gần nhất là `confirm_external`, `select_admin_unit`, `manual_assign`, hoặc giá trị một trong hai bên đã đổi): mở **dòng mới** `open`, phát sync.error_queued và `audit.entry_recorded` như lần đầu; `land-parcel-service` khoá thửa theo [tích hợp](05-tich-hop.md) mục 5.11 nguyên tắc 2. Quyết định cũ giữ nguyên trên dòng cũ làm lịch sử.

Không phương án nào là tự hoà giải: sàn không ghi về iLIS, không sửa bản sao thửa; mở lại hay không chỉ quyết định có đưa lệch vào hàng đợi lần nữa hay không. Yêu cầu đối chiếu của công dân không đi theo quy tắc này (mỗi `request_id` một dòng, [API](04-api.md) `QT-P5`).

### 10.6 `system_setting` — Cấu hình hệ thống

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `key` | `text` PK | có | — | sàn | Khoá cấu hình. |
| `value` | `jsonb` | có | — | sàn | Giá trị. Dùng `jsonb` để chứa cả số, chuỗi, mảng, đối tượng. JSON `null` chỉ được dùng cho `two_level_approval_vnd` khi chưa đặt ngưỡng (`chk_setting_value_matches_type`, `transaction` V015, task T4.C6); cột vẫn `NOT NULL`. |
| `value_type` | `text` | có | — | sàn | `integer`, `decimal`, `boolean`, `string`, `array`, `object`, `enum`. Giá trị `enum` dùng cho khoá mà miền giá trị là một enum của lược đồ, ví dụ `ledger_primary_network` (`QT-S2a` ở [API](04-api.md)); miền giá trị kiểm bằng ràng buộc `CHECK` riêng, không kiểm bằng `min_value` và `max_value`. |
| `group_code` | `text` | có | — | sàn | `sla`, `control_threshold`, `automation`, `admin_catalog`, `land_price`, `template`, `notification`, `security`. |
| `name` | `text` | có | — | sàn | Tên tiếng Việt hiển thị trên màn hình Cài đặt. |
| `description` | `text` | không | — | sàn | Diễn giải cho cán bộ. |
| `unit` | `text` | không | — | sàn | Đơn vị, ví dụ `ngày làm việc`, `ngày`, `tỷ đồng`, `%`, `tháng`, `thửa`, `bản ghi`. |
| `min_value` | `numeric` | không | — | sàn | Giới hạn dưới, kiểm khi lưu. |
| `max_value` | `numeric` | không | — | sàn | Giới hạn trên. |
| `requires_leader_approval` | `boolean` | có | `false` | sàn | Thay đổi khoá này cần lãnh đạo đơn vị phê duyệt. |
| `is_editable` | `boolean` | có | `true` | sàn | `false` với khoá không cho sửa qua API, ví dụ `case_code_province_prefix`. Ở tầng cơ sở dữ liệu, dòng đã `false` không chuyển lại được thành `true` (trigger `trg_system_setting_guard_upd`). Khoá **chọn lớp** sổ cái (`ledger_primary_network`, `ledger_secondary_network`) có `is_editable = true` vì chuyển pha là việc hợp lệ. **Không có khoá nào bật tắt việc ghi mốc**: ghi mốc thao tác duyệt, từ chối và sửa dữ liệu pháp lý là hành vi cố định của mã, không phải cấu hình (CLAUDE.md ràng buộc 6). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Các khoá bắt buộc có khi khởi tạo hệ thống:

| Khoá | Nhóm | Giá trị mặc định | Đơn vị | Nghĩa |
|---|---|---|---|---|
| `sla_step2_receive_days` | `sla` | `1` | ngày làm việc | Thời hạn tiếp nhận hồ sơ. |
| `sla_step3_verify_days` | `sla` | `3` | ngày làm việc | Thời hạn xác thực pháp lý. |
| `sla_step4_publish_days` | `sla` | `1` | ngày làm việc | Thời hạn công bố trên sàn. |
| `sla_step7_register_days` | `sla` | `10` | ngày làm việc | Thời hạn đăng bộ, sang tên. |
| `supplement_response_days` | `sla` | `15` | ngày | Thời hạn công dân bổ sung hồ sơ. |
| `escrow_hold_days` | `sla` | `30` | ngày | Thời hạn giữ tiền đặt cọc. |
| `escrow_release_due_working_days` | `sla` | `2` | ngày làm việc | Hạn đề nghị Kho bạc giải ngân sau khi công chứng xong (`BR-041`). Thêm ở task T3.C1 (`transaction` V008), đề xuất. |
| `complaint_feedback_days` | `sla` | `15` | ngày | Thời hạn trả lời phản ánh, kiến nghị. |
| `complaint_appeal_days` | `sla` | `30` | ngày | Thời hạn trả lời khiếu nại. |
| `complaint_denunciation_days` | `sla` | `30` | ngày | Thời hạn trả lời tố cáo. |
| `appeal_window_days` | `sla` | `30` | ngày | Thời hạn công dân khiếu nại kể từ ngày nhận quyết định. |
| `privacy_request_reminder_hours` | `sla` | `12` | giờ | Mốc nhắc trước hạn trả lời yêu cầu của chủ thể dữ liệu. **Đây là tham số duy nhất của nhóm thời hạn 72 giờ**; mốc nhắc không làm thay đổi `due_at`. Thời hạn 72 giờ là thời hạn luật định và **không có khoá cấu hình nào đặt được**, xem mục 10.11. |
| `two_level_approval_vnd` | `control_threshold` | `null` (JSON null — chưa đặt) | đồng | Giá trị cần duyệt hai cấp. **Không có giá trị khởi tạo** (`transaction` V015, task T4.C6, G-03, NB-04; `docs/02` QT-09): bản triển khai đặt qua Cài đặt; còn JSON null thì duyệt trả `503 INTEGRATION_NOT_CONNECTED`, cờ `high_value` không đánh giá và service cảnh báo lúc khởi động. Giá trị của từng bản triển khai là dữ liệu cấu hình (`docs/10` mục 10.8.1 điểm 5), không đặt trong mã nguồn hay giá trị mặc định. |
| `price_underreport_pct` | `control_threshold` | `10` | % | Khai giá thấp hơn bảng giá quá tỷ lệ này thì gắn cờ rủi ro. |
| `quick_resale_months` | `control_threshold` | `6` | tháng | Cùng thửa giao dịch lại trong thời gian ngắn hơn mốc này thì cảnh báo. |
| `land_accumulation_parcels_12m` | `control_threshold` | `5` | thửa | Một cá nhân nhận chuyển nhượng vượt số thửa này trong 12 tháng thì cảnh báo. |
| `export_approval_records` | `control_threshold` | `500` | bản ghi | Kết xuất vượt số bản ghi này cần lãnh đạo phê duyệt. |
| `officer_case_load_limit` | `control_threshold` | `120` | hồ sơ | Vượt mốc này thì tự cân đối tải sang cán bộ khác. |
| `article55_enabled_conditions` | `automation` | `["has_certificate","no_dispute","no_seizure","within_term"]` | — | Điều kiện Điều 55 đang bật khi tự kiểm. |
| `block_submit_when_article55_failed` | `automation` | `true` | — | Chặn hồ sơ không đủ điều kiện ngay từ bước nộp. |
| `auto_suspend_on_restriction` | `automation` | `true` | — | Tự tạm dừng hồ sơ khi thửa đất bị ngăn chặn. |
| `auto_assign_by_area` | `automation` | `true` | — | Tự phân công cán bộ theo địa bàn. |
| `auto_rebalance_load` | `automation` | `true` | — | Tự cân đối tải giữa cán bộ cùng khu vực. |
| `ledger_primary_network` | `automation` | `"local_hash_chain"` | — | Lớp sổ cái **primary** của pha hiện tại. Nhận đúng ba giá trị của enum `anchor_network`, kiểm bằng `chk_setting_ledger_primary` ở tầng cơ sở dữ liệu. **Mã xác minh hiển thị cho công dân là mã trên lớp này**, nên đổi khoá này là đổi nguồn đối chiếu của trang tra cứu mã xác minh. `is_editable = true`, `requires_leader_approval = true`. |
| `ledger_secondary_network` | `automation` | `"none"` | — | Lớp sổ cái **secondary** khi ghi kép. `"none"` là không ghi kép. Giai đoạn 2a đặt `"besu"` để ghi kép: lớp 1 primary, Besu secondary. `is_editable = true`, `requires_leader_approval = true`. |
| `anchor_batch_interval_seconds` | `automation` | `600` | giây | Chu kỳ gom lô ghi mốc. |
| `anchor_immediate` | `automation` | `["case_approval","case_rejection","legal_data_change","restriction_add","restriction_remove"]` (từ task T2.C2) | — | Loại bản ghi ghi mốc ngay, không chờ lô (`ADR-005`, lớp tức thời). Phần tử phải thuộc enum `ledger_record_type`. Được thêm loại, không được bớt tập tối thiểu: trigger `trg_system_setting_guard_ins`, `trg_system_setting_guard_upd` chặn ở tầng cơ sở dữ liệu mọi giá trị không phải mảng chứa đủ `case_approval`, `case_rejection`, `legal_data_change`, `restriction_add`, và chặn đổi `is_editable` của khoá này. `restriction_add` vào tập tối thiểu ở task T2.C2 (`transaction` V004) vì `QT-R5` đòi ghi nhận văn bản ngăn chặn ghi mốc ngay; `restriction_remove` có trong giá trị mặc định nhưng chưa vào tập tối thiểu, là đề xuất của tài liệu: `[CẦN CHỐT]` `CC-160`. `requires_leader_approval = true`. |
| `admin_catalog_version` | `admin_catalog` | `"NQ-1668-2025-07-01"` | — | Phiên bản danh mục hành chính đang áp dụng. |
| `fee_schedule_hdnd` | `admin_catalog` | `{"resolution_no": null, "issued_date": null, "change_registration_fee_vnd": null, "appraisal_fee_vnd": null, "mortgage_registration_fee_vnd": null}` | đồng | Mức phí theo nghị quyết của Hội đồng nhân dân thành phố. Khoá `mortgage_registration_fee_vnd` (phí đăng ký thế chấp) thêm ở task T3.C2 (`transaction` V009), đề xuất. Mọi mức để trống chờ `CC-51`; gặp trống thì không sinh khoản đó, không tự đặt số. Sửa cần lãnh đạo duyệt. Thêm ở task T3.C1 (`transaction` V008), đề xuất. |
| `province_code` | `admin_catalog` | `"92"` | — | Mã địa bàn triển khai. **Tham số của bản triển khai**, đổi khi nhân bản sang tỉnh khác. |
| `province_name` | `admin_catalog` | `"Thành phố Cần Thơ"` | — | Tên địa bàn triển khai, dùng trong tiêu đề, biểu mẫu và tệp kết xuất. **Tham số của bản triển khai.** |
| `case_code_province_prefix` | `admin_catalog` | `"CT"` | — | Hai chữ cái đầu của mã hồ sơ. **Tham số của bản triển khai**, `is_editable = false` vì đổi giữa vòng đời sẽ làm mã hồ sơ cũ và mới không cùng dạng. |
| `working_calendar` | `sla` | `{"weekend":[6,7],"holidays":[]}` | — | Lịch ngày làm việc. `[CẦN CHỐT]` danh sách ngày nghỉ lễ hằng năm nạp từ đâu — Sở Nông nghiệp và Môi trường trả lời. |
| `officer_ip_allowlist` | `security` | `[]` | — | Dải IP mạng cơ quan được đăng nhập cổng quản trị. `[CẦN CHỐT]` dải IP cụ thể — đơn vị quản trị hạ tầng trả lời. |
| `officer_session_idle_minutes` | `security` | `30` | phút | Thời gian không hoạt động thì hết phiên. |
| `access_review_months` | `security` | `6` | tháng | Kỳ rà soát quyền định kỳ. `identity-service` không đọc schema `transaction`: đọc qua gRPC `gddd.transaction.v1.SettingService.GetSettings`, giữ đệm và làm mới khi nhận `setting.changed` (task T2.C5, đề xuất của tài liệu). |

Không có khoá cấu hình nào bật tắt việc ghi mốc lên sổ cái. Tầng cơ sở dữ liệu bảo đảm, không phụ thuộc API, bằng hàm `guard_system_setting`, các trigger `trg_system_setting_guard_ins`, `_upd`, `_del`, `trg_system_setting_no_truncate` và các ràng buộc `CHECK` nêu dưới:

- không xoá dòng nào (`DELETE`, `TRUNCATE`), đúng chính sách "không xoá" ở mục 2.4; không đổi `key` của dòng đã có;
- dòng `is_editable = false` không chuyển lại thành `true`; giá trị của dòng đó vẫn đổi được ở tầng cơ sở dữ liệu vì ba khoá địa bàn phải nạp lại khi nhân bản sang tỉnh khác (mục 15), còn API chặn sửa theo `QT-S2`;
- `anchor_immediate` luôn là mảng chứa đủ ba loại quyết định pháp lý, `restriction_add` (từ task T2.C2) và `privacy_request_decision` (từ task T4.C1, đề xuất, `transaction` V011), không đổi được `is_editable`; năm loại này là **tập bắt buộc ghi mốc tức thời**, nguồn duy nhất ở [bảo mật](09-bao-mat.md) mục 9.6, kiểm khớp với mã nguồn bằng `kiem-tra-ghi-moc-tuc-thoi.py` (task T2.C10) <!-- kiem-tra:ghi-moc-tuc-thoi=case_approval,case_rejection,legal_data_change,restriction_add,privacy_request_decision -->;
- `value_type` phải khớp kiểu thật của `value` ở mọi dòng (`chk_setting_value_matches_type`): `boolean` ↔ boolean JSON, `integer` ↔ số nguyên, `decimal` ↔ số, `string` và `enum` ↔ chuỗi, `array` ↔ mảng, `object` ↔ đối tượng; không khai một nhãn rồi chứa giá trị kiểu khác. Ngoại lệ duy nhất (task T4.C6, `transaction` V015): `key = 'two_level_approval_vnd'` được mang JSON `null` (chưa đặt ngưỡng); khoá khác đặt JSON `null` vẫn bị chặn;
- tên khoá là định danh snake_case ASCII (`chk_setting_key_format`, `key ~ '^[a-z][a-z0-9_]*$'`, mọi dòng; task T1.C1, ghi nhận G1 của V0 lần 3): chặn khoá giả dạng bằng chữ Kirin, chữ toàn khổ, ký tự vô hình, dấu cách chen giữa, vốn trông y hệt một khoá sổ cái mà lọt qua danh sách cho phép bên dưới;
- **danh sách cho phép** cho nhóm sổ cái (`chk_setting_ledger_keys_allowlist`): khoá có tên khớp `anchor`, `ledger`, `blockchain`, `chain`, `besu`, `ndachain`, `merkle`, `notar`, `tsa`, `timestamp` (không phân biệt hoa thường; `tsa`, `timestamp` thêm ở task T1.C1 theo ghi nhận G2 vì lớp một của sổ cái gồm cả dấu thời gian TSA; không thêm `sign` vì trùng khoá nạp sẵn `auto_assign_by_area`) chỉ được là một trong bốn khoá nạp sẵn `anchor_batch_interval_seconds` (`integer`), `anchor_immediate` (`array`), `ledger_primary_network`, `ledger_secondary_network` (`enum`). Thêm khoá mới thuộc nhóm này phải sửa migration qua duyệt hợp đồng, không `INSERT` được lúc chạy;
- `anchor_batch_interval_seconds` phải dương (`chk_setting_anchor_interval`). Tài liệu chưa ghi khoảng: `min_value` 60 và `max_value` 3600 của dòng nạp sẵn chỉ kiểm ở API (`QT-S1`). `[CẦN CHỐT]` (`T0.8-ANCHOR-INTERVAL-MAX`) cận trên ở tầng cơ sở dữ liệu, gắn với D-06. Ai trả lời: chủ đầu tư.

Danh sách cho phép không bắt được mọi tên có thể đặt cho một công tắc (ví dụ một khoá tên chung chung kiểu `boolean`); điều bảo đảm chính vẫn là mã ghi mốc không đọc khoá nào để quyết định có ghi hay không (ràng buộc 6). Giới hạn của cách chặn này: các ràng buộc và trigger trên chặn mọi câu lệnh ghi thông thường, kể cả câu SQL thuần không qua API, nhưng **không** chặn được người có quyền siêu người dùng hoặc quyền sở hữu bảng: người đó đặt `session_replication_role = replica` là bỏ qua được trigger, hoặc gỡ ràng buộc bằng `ALTER TABLE`. Cách giải là mỗi service một tài khoản cơ sở dữ liệu riêng, không phải chủ bảng, không có quyền siêu người dùng (`ADR-001` hệ quả 1) — đã làm ở task T1.C1 (mục 2.7): tài khoản `svc_transaction` không đặt được `session_replication_role`, không `ALTER TABLE`, không gỡ ràng buộc (phép thử T32). Còn lại người giữ quyền siêu người dùng hoặc vai trò `gddd_owner` của cụm; việc đó thuộc kiểm soát vận hành (tách người giữ khoá quản trị cụm, nhật ký của PostgreSQL), không thuộc lược đồ.

Phép thử: `specs/kiem-thu-rang-buoc.sql` T22–T25, T32, T33.

### 10.7 `system_setting_history` — Lịch sử thay đổi cấu hình

Mọi thay đổi cấu hình đều ghi vào nhật ký kiểm toán kèm người thực hiện; bảng này lưu giá trị trước và sau để tra nhanh trên màn hình Cài đặt.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `setting_key` | `text` FK → `system_setting.key` | có | — | sàn | |
| `old_value` | `jsonb` | không | — | sàn | Rỗng với lần khởi tạo. |
| `new_value` | `jsonb` | có | — | sàn | |
| `change_note` | `text` | không | — | sàn | Diễn giải, ví dụ `Nâng ngưỡng duyệt hai cấp từ 8 lên 10 tỷ đồng`. |
| `changed_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Rỗng khi hệ thống tự cập nhật, ví dụ cập nhật danh mục hành chính theo Nghị quyết 1668. |
| `changed_by_label` | `text` | có | — | sàn | `Phạm An`, `Hệ thống`. |
| `approved_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Lãnh đạo phê duyệt, khi `requires_leader_approval = true`. Bắt buộc với `change_kind = 'approved'`. |
| `effective_from` | `timestamptz` | có | `now()` | sàn | Với `proposed` và `rejected` là thời điểm ghi dòng, không mang nghĩa áp dụng (API trả `null`). |
| `audit_log_id` | `uuid` | không | — | sàn | Bản ghi nhật ký kiểm toán tương ứng. |
| `created_at` | `timestamptz` | có | `now()` | sàn | |
| `change_kind` | `text` | có | `'applied'` | sàn | Thêm ở task T4.C2 (`transaction` V012, đề xuất). `chk_ssh_change_kind`: `applied` (có hiệu lực ngay), `proposed` (đề nghị chờ lãnh đạo duyệt, giá trị chưa đổi), `approved`, `rejected` (quyết định của lãnh đạo về một đề nghị). |
| `proposal_id` | `uuid` FK → `system_setting_history.id` | không | — | sàn | Đề nghị mà dòng `approved`, `rejected` quyết định; bắt buộc với hai loại đó, rỗng với hai loại còn lại (`chk_ssh_proposal_link`). Mỗi đề nghị nhiều nhất một quyết định (`uq_ssh_decision`). |
| `rejected_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Lãnh đạo từ chối; chỉ có ở `rejected` (`chk_ssh_rejected`, `chk_ssh_rejected_by_only_rejected`). |
| `decision_note` | `text` | không | — | sàn | Ghi chú phê duyệt hoặc lý do từ chối; bắt buộc, không rỗng với `rejected`. |
| `seq` | `bigint` identity, `UNIQUE` | có | CSDL cấp | sàn | Thứ tự ghi (task T4.C4, đề xuất; mục 2.8). "Mới nhất", "ghi sau" trong quy tắc đề nghị đang chờ xét theo `seq`, không theo `created_at`. |

Chỉ `INSERT`, không `UPDATE`, không `DELETE`. Từ task T4.C2 (đề xuất của tài liệu, [API](04-api.md) `QT-S6`–`QT-S9`): đề nghị đang chờ của một khoá là dòng `proposed` mới nhất của khoá chưa có dòng quyết định trỏ tới và không có dòng `applied`, `approved` nào ghi sau nó (từ task T4.C4: "mới nhất", "ghi sau" theo `seq`, mục 2.8); đề nghị mới thay đề nghị cũ. Trigger `trg_ssh_decision_ins` buộc dòng quyết định trỏ tới một dòng `proposed` cùng khoá và người quyết định khác người đề nghị ([phân quyền](06-phan-quyen.md) mục 2.5). Dòng `applied`, `approved`, `rejected` được ghi mốc loại `setting_change` theo lô (mục 11, `CC-233`); dòng `proposed` không ghi mốc vì chưa là quyết định.

### 10.8 `notification` — Thông báo

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `recipient_kind` | `text` | có | — | sàn | `citizen`, `officer`. |
| `recipient_citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | |
| `recipient_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `template_code` | `text` | có | — | sàn | Mã mẫu, ví dụ `case_state_changed`, `supplement_requested`, `supplement_reminder`, `fee_due`, `case_rejected`, `sla_breach`, `restriction_applied`, `listing_price_changed`, `escrow_overdue`. Từ task T2.C2 là `notification_template.code` (mục 10.27). |
| `template_version_no` | `integer` | không | — | sàn | Phiên bản mẫu (`notification_template_version.version_no`) đã dựng `title`, `body`, để tái lập thông báo đã gửi. Rỗng với dòng trước T2.C2. Thêm ở task T2.C2, đề xuất của tài liệu. |
| `channel` | `notification_channel` | có | — | sàn | `zalo`, `sms`, `email`, `in_app`. |
| `topic` | `text` | có | — | sàn | Nhóm thông báo: `case_state`, `supplement`, `financial`, `area_news` công dân bật tắt được; `account_security` (thêm ở task T2.C3, notification V004, đề xuất) là thông báo an ninh tài khoản, như phiên bị người khác thu hồi, không tắt được; `privacy_request` và `periodic_report` (thêm ở task T4.C2, notification V005, đề xuất) là nhắc hạn, quá hạn gửi cán bộ cho yêu cầu của chủ thể dữ liệu và kỳ báo cáo định kỳ, không tắt được. |
| `title` | `text` | có | — | sàn | |
| `body` | `text` | có | — | sàn | Nội dung đã dựng từ mẫu. Không chứa dữ liệu cá nhân dạng rõ ngoài họ tên người nhận. |
| `case_id` | `uuid` FK → `transaction_case.id` | không | — | sàn | |
| `deep_link` | `text` | không | — | sàn | Đường dẫn mở trực tiếp màn hình liên quan. |
| `status` | `notification_status` | có | `queued` | sàn | `queued`, `sent`, `delivered`, `failed`, `read`. |
| `dedup_key` | `text` | có | — | sàn | Khoá chống gửi trùng, dạng `<template_code>:<đối tượng>:<mốc>`. Chỉ mục `uq_notification_dedup` là `(dedup_key, created_at)` vì khoá duy nhất của bảng phân vùng phải chứa khoá phân vùng, nên **không** chặn được trùng ở hai thời điểm; khử trùng thật nằm ở `notification_dedup_key` (mục 10.29). |
| `sent_at` | `timestamptz` | không | — | sàn | |
| `delivered_at` | `timestamptz` | không | — | sàn | |
| `read_at` | `timestamptz` | không | — | sàn | |
| `failure_message` | `text` | không | — | sàn | |
| `retry_count` | `smallint` | có | `0` | sàn | |
| `deleted_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK ((recipient_citizen_id IS NOT NULL) <> (recipient_officer_id IS NOT NULL))`, `chk_notif_template_version` (`template_version_no` rỗng hoặc từ 1).

Phân vùng `RANGE (created_at)` theo tháng, có phân vùng `DEFAULT` (mục 13).

Thông báo chủ đề `supplement` luôn được gửi, không phụ thuộc `citizen.notification_topics`, vì có thời hạn phản hồi 15 ngày.

### 10.9 `outbox_event` — Hộp thư ra cho sự kiện nội bộ

Mỗi service có một bảng `outbox_event` trong schema của mình (`identity`, `land_parcel`, `pricing`, `transaction`, `document`, `blockchain`, `notification`, `reporting`); riêng `integration-gateway` dùng `integration_outbox_event` (mục 10.9a). Service ghi vào đây trong cùng giao dịch nghiệp vụ; một job của chính service đọc và phát lên **Kafka** (`ADR-006`, bảng 13.3). Cột khớp vỏ chung `contracts/events/common/envelope.v1.schema.json`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | Là `event_id` của vỏ sự kiện; bên tiêu thụ khử trùng theo giá trị này. |
| `event_name` | `text` | có | — | sàn | Tên sự kiện, xem danh sách trong [đặc tả API](04-api.md) mục 4.2. |
| `event_version` | `smallint` | có | `1` | sàn | Phiên bản schema của `payload` (`QT-E4`). `CHECK (event_version >= 1)`. |
| `aggregate_type` | `text` | có | — | sàn | Tên bảng của bản ghi gốc, ví dụ `transaction_case`, `land_parcel`, `parcel_restriction`, `audit_log`, `integration_endpoint`. |
| `aggregate_id` | `text` | có | — | sàn | Khoá của bản ghi gốc. Kiểu `text`, xem dưới bảng. |
| `occurred_at` | `timestamptz` | có | — | sàn | Thời điểm nghiệp vụ xảy ra. |
| `actor_kind` | `text` | có | — | sàn | `officer`, `citizen`, `system`, `unknown`, cùng miền giá trị với `audit_log.actor_kind`. |
| `actor_id` | `uuid` | không | — | sàn | `officer.id` hoặc `citizen.id`; rỗng khi `actor_kind` là `system` hoặc `unknown`. |
| `actor_label` | `text` | có | — | sàn | Nhãn tác nhân; với công dân chỉ là dạng đã che một phần (`QT-E3`). |
| `request_id` | `text` | không | — | sàn | `X-Request-Id` của yêu cầu gây ra sự kiện; rỗng khi do tác vụ nền. |
| `traceparent` | `text` | không | — | sàn | Ngữ cảnh truy vết W3C (`traceparent`) của yêu cầu gốc, ghi lúc ghi dòng outbox; job phát đặt lại vào tiêu đề thông điệp Kafka để chuỗi truy vết đi xuyên service ([phi chức năng](10-phi-chuc-nang.md) mục 10.6). Rỗng khi tác vụ nền không có ngữ cảnh. Ràng buộc dạng `chk_outbox_traceparent` (`chk_ioutbox_traceparent` ở mục 10.9a): `^[0-9a-f]{2}-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}`, cho phép phần đuôi của phiên bản sau. Thêm ở task T1.C1. |
| `payload` | `jsonb` | có | — | sàn | Nội dung sự kiện. |
| `published_at` | `timestamptz` | không | — | sàn | Rỗng nghĩa là chưa phát. |
| `publish_attempts` | `smallint` | có | `0` | sàn | |
| `last_error` | `text` | không | — | sàn | |
| `created_at` | `timestamptz` | có | `now()` | sàn | |

**Vì sao `aggregate_id` là `text`** (đề xuất của tài liệu, xử lý `EV-06` ở `contracts/events/catalog.yaml`): phần lớn bản ghi gốc có khoá `uuid`, nhưng `integration_endpoint` (khoá `code`) và `system_setting` (khoá `key`) có khoá `text`. Một kiểu `text` cho mọi service thì một bảng outbox, một job phát và một vỏ sự kiện dùng chung được cho mọi loại bản ghi, không phải thêm cột thứ hai hay quy đổi khoá. `uuid` ghi ở dạng chuẩn 36 ký tự chữ thường. Đổi lại cơ sở dữ liệu không kiểm được định dạng `uuid`; job phát kiểm theo schema sự kiện trước khi phát.

Chỉ mục một phần `(created_at) WHERE published_at IS NULL` để job quét nhanh. Không có cột, cờ hay trạng thái nào cho phép bỏ qua việc phát một dòng.

### 10.9a `integration_outbox_event` — Hộp thư ra của `integration-gateway`

Cùng cột, cùng ràng buộc như `outbox_event` (mục 10.9). Đặt ở schema `land_parcel` cùng sáu bảng tích hợp vì `integration-gateway` chưa có schema riêng (`CẦN CHỐT: T0.3-INTEGRATION-SCHEMA` ở `../db/README.md`); mang tên riêng vì hai service không được dùng chung một hộp thư ra. Nếu sau này có schema `integration` thì bảng chuyển sang đó với tên `outbox_event`.

### 10.10 `report_export_request` — Yêu cầu kết xuất dữ liệu

Kết xuất quá 500 bản ghi cần lãnh đạo phê duyệt.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `export_code` | `text` | có | — | sàn | `UNIQUE`, ví dụ `BC-T12-2026`. |
| `requested_by` | `uuid` FK → `officer.id` | có | — | sàn | |
| `report_code` | `text` | có | — | sàn | Mã báo cáo: `case_volume`, `case_by_admin_unit`, `case_by_type`, `article55_pass_rate`, `revenue_by_fee_type`, `escrow_balance`, `audit_trail`, `case_list` (danh sách hồ sơ của A-02, thêm ở task T2.C5, `reporting` V003, đề xuất; tệp XLSX do `transaction-service` sinh qua RPC nội bộ `CaseExportService.ExportCaseList`, đề xuất của tài liệu), `integration_call_log` (nhật ký gọi kết nối vượt ngưỡng phê duyệt, QT-IL7), `treasury_reconciliation` (bảng đối soát Kho bạc của A-07) — hai mã sau thêm ở task T3.C1, `reporting` V004, đề xuất. |
| `filters` | `jsonb` | có | `'{}'` | sàn | Bộ lọc đã chọn: khoảng thời gian, địa bàn, khu vực đăng ký, địa bàn trước sắp xếp, loại giao dịch. |
| `format` | `text` | có | — | sàn | `xlsx`, `pdf`, `csv`. |
| `estimated_record_count` | `integer` | không | — | sàn | Số bản ghi dự kiến, tính trước để quyết định có cần phê duyệt. |
| `includes_personal_data` | `boolean` | có | `false` | sàn | Kết xuất có chứa dữ liệu cá nhân hay không. Ảnh hưởng tới quyền và tới `audit_log.is_sensitive`. |
| `status` | `export_request_status` | có | `pending_approval` | sàn | `pending_approval`, `approved`, `rejected`, `completed`, `failed`. |
| `approved_by` | `uuid` FK → `officer.id` | không | — | sàn | Lãnh đạo đơn vị. |
| `approved_at` | `timestamptz` | không | — | sàn | |
| `reject_note` | `text` | không | — | sàn | |
| `file_key` | `text` | không | — | sàn | Khoá tệp kết quả trên MinIO; với `case_list`, tệp XLSX do `transaction-service` sinh nhưng do `reporting-service` lưu vào kho kết xuất của mình. |
| `actual_record_count` | `integer` | không | — | sàn | |
| `download_count` | `smallint` | có | `0` | sàn | Mỗi lần tải ghi một bản ghi `audit_log` mã `report.download`. |
| `expires_at` | `timestamptz` | không | — | sàn | Tệp kết xuất tự hết hiệu lực để không tích tụ dữ liệu cá nhân. |
| `completed_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `CHECK (status <> 'approved' OR approved_by IS NOT NULL)`.

Mười lăm bảng từ mục 10.11 đến mục 10.25 phục vụ chín nhóm chức năng bổ sung ở [phân quyền](06-phan-quyen.md) mục 2.7 và [đặc tả API](04-api.md) mục 3.17 đến 3.25. Chúng nằm trong nhóm hệ thống vì đều là dữ liệu vận hành và quản trị nội dung, không phải dữ liệu hồ sơ giao dịch. Bảng của hai nhóm còn lại đã có sẵn: bản đồ chuyển đổi địa chỉ ở `admin_unit_mapping` (mục 3.2), bản ghi lệch dữ liệu ở `sync_error_queue` (mục 10.5).

### 10.11 `data_subject_request` — Yêu cầu của chủ thể dữ liệu

Nhóm chức năng 5. Thời hạn trả lời là **72 giờ**, là **thời hạn luật định** theo **khoản 5 Điều 16 Nghị định 13/2023/NĐ-CP** với yêu cầu xoá dữ liệu và **khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP** với yêu cầu hạn chế xử lý dữ liệu. Là **giờ liên tục, không phải ngày làm việc**: tính liên tục từ `received_at`, không trừ ngày nghỉ, không trừ ngày lễ, không trừ ngoài giờ hành chính, không dừng khi chờ phối hợp nội bộ.

**Thiết kế cột bảo đảm không ai đặt lại được thời hạn này qua cấu hình.** Bốn lớp chặn, tất cả ở cơ sở dữ liệu:

| Lớp | Cách chặn |
|---|---|
| 1 | `deadline_hours` có ràng buộc `CHECK (deadline_hours = 72)`: không nhận giá trị khác, dù câu lệnh ghi đến từ đâu. |
| 2 | `deadline_counts_calendar_hours` có ràng buộc `CHECK (... = true)`: không chuyển được sang cách đếm theo ngày làm việc. |
| 3 | `due_at` có ràng buộc `CHECK (due_at = received_at + interval '72 hours')`, và trigger `trg_dsr_set_deadline` tự tính `due_at` khi `INSERT`, nên tầng ứng dụng không truyền giá trị này vào. |
| 4 | Trigger `trg_dsr_forbid_deadline_change` chặn mọi `UPDATE` làm đổi `received_at`, `due_at`, `deadline_hours` hoặc `deadline_counts_calendar_hours`, kèm thông điệp dẫn đúng hai điều khoản. |

Không có khoá `system_setting` nào đặt được thời hạn này. Tham số duy nhất của nhóm là mốc nhắc trước hạn, ở khoá `privacy_request_reminder_hours` (mặc định 12 giờ), và mốc nhắc không làm thay đổi `due_at`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `request_code` | `text` | có | — | sàn | Mã tra cứu, dạng `YC-CTDL-2026-00418`. `UNIQUE`. |
| `citizen_id` | `uuid` FK → `citizen.id` | không | — | sàn | Chủ thể dữ liệu là cá nhân. |
| `organization_id` | `uuid` FK → `organization.id` | không | — | sàn | Chủ thể là tổ chức. Ràng buộc buộc có ít nhất một trong hai. |
| `request_type` | `data_subject_request_type` | có | — | sàn | Bảy quyền của chủ thể dữ liệu, xem mục 11. |
| `status` | `data_subject_request_status` | có | `submitted` | sàn | `overdue` do tác vụ nhắc hạn đặt để vào báo cáo vi phạm thời hạn; đặt trạng thái này **không** làm thay đổi `due_at` và **không** đóng yêu cầu. |
| `subject_scope` | `text` | có | — | sàn | Nhóm dữ liệu mà yêu cầu nhắm tới. Đề xuất của tài liệu (task T2.C5, `[CẦN CHỐT]` `CC-178`): `all` hoặc một `code` của `personal_data_field_catalog` có `shown_to_subject = true`, ví dụ `citizen_phone`; `identity-service` kiểm, không có ràng buộc ở CSDL vì danh mục là bảng. Bản trước lấy ví dụ `notification_contact`, không có trong danh mục. |
| `request_text` | `text` | có | — | sàn | Nội dung yêu cầu do chủ thể dữ liệu nhập. |
| `related_case_id` | `uuid` FK → `transaction_case.id` | không | — | sàn | Hồ sơ liên quan, nếu có. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | không | — | sàn | Để áp phạm vi dữ liệu khi lãnh đạo đơn vị xem danh sách. |
| `received_at` | `timestamptz` | có | `now()` | sàn | Mốc bắt đầu đếm 72 giờ. Không sửa được sau khi ghi. |
| `due_at` | `timestamptz` | có | — | sàn | `received_at` cộng **đúng 72 giờ liên tục**. Do trigger tính. Không có endpoint nào gia hạn. |
| `due_basis` | `data_subject_request_due_basis` | có | — | sàn | Căn cứ thời hạn của **chính bản ghi này**: `khoan_5_dieu_16_nd_13_2023` hoặc `khoan_6_dieu_9_nd_13_2023`. |
| `deadline_hours` | `smallint` | có | `72` | sàn | Luôn 72. Có ràng buộc `CHECK`. |
| `deadline_counts_calendar_hours` | `boolean` | có | `true` | sàn | Luôn `true`. Có mặt để client không tự quy đổi sang ngày làm việc. |
| `reminder_sent_at` | `timestamptz` | không | — | sàn | Lần nhắc trước hạn đã gửi. |
| `assigned_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Cán bộ được phân công xử lý. |
| `assigned_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Lãnh đạo đơn vị phân công. |
| `assigned_at` | `timestamptz` | không | — | sàn | |
| `answered_at` | `timestamptz` | không | — | sàn | Bắt buộc khi `status` là `answered` hoặc `refused`. |
| `answered_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `response_text` | `text` | không | — | sàn | Bắt buộc khi `status = 'answered'`. |
| `response_document_key` | `text` | không | — | sàn | Khoá tệp văn bản trả lời trong hệ thống lưu trữ đối tượng. |
| `refusal_legal_basis` | `text` | không | — | sàn | **Bắt buộc, không rỗng** khi `status = 'refused'`. Từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước phải nêu căn cứ pháp lý. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Rút lại đồng ý **không** làm xoá hồ sơ đã nộp: hồ sơ giao dịch là tài liệu lưu trữ nhà nước. Yêu cầu chạm vào nhóm dữ liệu đó thì trả lời bằng `status = 'refused'` kèm căn cứ, trong đúng 72 giờ. Trả lời từ chối cũng là trả lời; không trả lời mới là vi phạm.

### 10.12 `data_subject_request_action` — Các lần xử lý một yêu cầu

Bảng bất biến: chỉ `INSERT` và `SELECT`, trigger `trg_dsra_immutable` chặn `UPDATE` và `DELETE`. Mỗi lượt cán bộ xem dữ liệu cá nhân của một chủ thể ghi một dòng **ở mức bản ghi** (`AC-009`, [bảo mật](09-bao-mat.md) mục 9.11), không chỉ ghi "đã mở màn hình".

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `request_id` | `uuid` FK → `data_subject_request.id` | có | — | sàn | |
| `action_code` | `data_subject_request_action_code` | có | — | sàn | Xem mục 11. `personal_data_viewed` và `copy_generated` là hai hành vi phải ghi kèm chủ thể dữ liệu được xem. |
| `occurred_at` | `timestamptz` | có | `now()` | sàn | |
| `officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Rỗng chỉ với `received`, `reminder_sent`, `overdue_flagged` (hành vi của hệ thống). |
| `officer_label` | `text` | không | — | sàn | Nhãn hiển thị lúc thao tác. |
| `note` | `text` | không | — | sàn | |
| `audit_log_id` | `uuid` | không | — | sàn | Bản ghi nhật ký kiểm toán tương ứng. Không đặt khoá ngoài vì `audit_log` là bảng phân vùng có khoá chính kép. |

### 10.13 `personal_data_field_catalog` — Danh mục trường dữ liệu cá nhân kèm mục đích

Nhóm chức năng 5. Phục vụ màn hình "Dữ liệu của tôi" ở cổng công dân và phục vụ việc chứng minh cơ sở pháp lý của từng trường khi kiểm tra tuân thủ Nghị định 13/2023/NĐ-CP. Dữ liệu khởi tạo ở `../specs/schema.sql` mục 12.11, dẫn từ mục 2.6 của chương này và mục 9.4 của [bảo mật](09-bao-mat.md).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Mã dòng danh mục, ví dụ `citizen_national_id`. |
| `table_name` | `text` | có | — | sàn | Bảng chứa trường. `UNIQUE (table_name, column_name)`. |
| `column_name` | `text` | có | — | sàn | Cột chứa trường. |
| `display_name` | `text` | có | — | sàn | Tên tiếng Việt hiển thị cho chủ thể dữ liệu. |
| `data_category` | `personal_data_category` | có | `basic` | sàn | `basic` dữ liệu cá nhân cơ bản, `sensitive` dữ liệu cá nhân nhạy cảm theo Nghị định 13/2023/NĐ-CP. |
| `processing_basis` | `personal_data_processing_basis` | có | — | sàn | Cơ sở pháp lý của việc xử lý. Chỉ trường có `consent` mới rút lại đồng ý được. |
| `purpose_text` | `text` | có | — | sàn | Mục đích xử lý, viết bằng câu người dân đọc hiểu. Không rỗng. |
| `legal_basis` | `text` | có | — | sàn | Căn cứ pháp lý. Không rỗng. |
| `storage_form` | `personal_data_storage_form` | có | `plain` | sàn | `encrypted` theo quy ước ba cột ở mục 2.6, `not_stored` cho trường hệ thống cố ý không lưu. |
| `masking_rule` | `text` | không | — | sàn | Cách che khi hiển thị, theo bảng quy tắc che ở [bảo mật](09-bao-mat.md) mục 9.4. |
| `retention_policy_code` | `text` | không | — | sàn | Dòng danh mục thời hạn lưu trữ áp cho trường này. Không đặt khoá ngoài vì danh mục thời hạn còn `[CẦN CHỐT]` và nạp sau. |
| `shown_to_subject` | `boolean` | có | `true` | sàn | `false` với trường không hiển thị cho chủ thể, ví dụ số điện thoại người tố cáo. |
| `withdrawable` | `boolean` | có | `false` | sàn | Ràng buộc chỉ cho `true` khi `processing_basis = 'consent'`. |
| `source_system` | `text` | có | `platform` | sàn | `platform`, `vneid`, `ilis`, `tax`, `treasury`. |
| `sort_order` | `integer` | có | `0` | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 10.14 `retention_policy` — Danh mục thời hạn lưu trữ

Nhóm chức năng 6. **Căn cứ pháp lý không được để rỗng.** Sửa danh mục chỉ áp cho mục phát sinh **sau** `effective_from`; mục đang trong thời hạn giữ nguyên thời hạn đã tính (`QT-RT5`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | |
| `name` | `text` | có | — | sàn | |
| `document_group` | `text` | có | — | sàn | Nhóm tài liệu áp dụng. |
| `retention_months` | `integer` | không | — | sàn | Số tháng lưu. Bắt buộc và lớn hơn 0 khi `is_permanent = false`. `[CẦN CHỐT]` giá trị cụ thể từng nhóm tài liệu. |
| `is_permanent` | `boolean` | có | `false` | sàn | Lưu vĩnh viễn thì `retention_months` phải rỗng. |
| `start_event` | `retention_start_event` | có | `case_completed` | sàn | Mốc bắt đầu tính thời hạn. |
| `action_on_expiry` | `retention_expiry_action` | có | `review` | sàn | `archive` chuyển lưu trữ, `review` chờ xét, `destroy` tiêu huỷ. Tài liệu lưu vĩnh viễn buộc là `archive`. |
| `legal_basis` | `text` | có | — | sàn | Không rỗng. Rút ngắn một thời hạn là cách gián tiếp xoá sớm tài liệu lưu trữ nhà nước, nên phải có căn cứ. |
| `effective_from` | `date` | có | `CURRENT_DATE` | sàn | |
| `effective_to` | `date` | không | — | sàn | |
| `updated_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

`[CẦN CHỐT]` Thời hạn lưu trữ cụ thể cho từng nhóm tài liệu của sàn, theo quy định lưu trữ của ngành tài nguyên và môi trường. Vì vậy `../specs/schema.sql` **không có dữ liệu khởi tạo** cho bảng này. Ai trả lời: Sở Nông nghiệp và Môi trường, bộ phận hành chính và lưu trữ.

Thêm ở task T4.C1 (`document` V007), **đề xuất của tài liệu**: danh mục nhập qua `POST /admin/retention-policies` khi Sở trả lời, không nạp bằng migration ([đặc tả API](04-api.md) `QT-RT6a`). Dòng không xoá được (`trg_retention_policy_no_delete`), không đổi `code`, và mỗi lần sửa phải tăng `version` (`trg_retention_policy_guard_upd`); mỗi lần thêm hoặc sửa ghi một bản chụp vào `retention_policy_history` (mục 10.14a). Loại giấy tờ nối với dòng danh mục qua `document_type.retention_policy_code` (mục 3.9), gắn hoặc gỡ qua `PUT /admin/document-types/{code}/retention-policy` (`docs/04` `QT-RT6b`, task T4.C6, đề xuất của tài liệu).

### 10.14a `retention_policy_history` — Lịch sử phiên bản danh mục thời hạn

Thêm ở task T4.C1 (`document` V007), **đề xuất của tài liệu** (`QT-RT5`). Mỗi dòng là bản chụp một phiên bản của `retention_policy`, ghi bằng hai trigger `trg_retention_policy_history_ins` (sau `INSERT`) và `trg_retention_policy_history_upd` (sau `UPDATE`). Bảng chỉ thêm: `trg_rph_no_update`, `trg_rph_no_delete`. `retention_due_item.policy_version` trỏ tới phiên bản đã dùng để tính hạn, nên biết được mục nào đã tính theo căn cứ nào kể cả sau khi danh mục đổi.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `policy_code` | `text` FK → `retention_policy.code` | có | — | sàn | |
| `policy_version` | `integer` | có | — | sàn | `retention_policy.version` của bản chụp. `UNIQUE (policy_code, policy_version)`. |
| `operation` | `text` | có | — | sàn | `insert` hoặc `update`. |
| `name`, `document_group`, `retention_months`, `is_permanent`, `start_event`, `action_on_expiry`, `legal_basis`, `effective_from`, `effective_to` | như mục 10.14 | | | sàn | Giá trị của phiên bản. |
| `changed_by` | `uuid` FK → `officer.id` | không | — | sàn | `retention_policy.updated_by` lúc ghi. |
| `changed_at` | `timestamptz` | có | `now()` | sàn | |

### 10.15 `retention_due_item` — Danh sách tài liệu đã đến hạn

Nhóm chức năng 6. **Hệ thống không bao giờ tự tiêu huỷ** (`QT-RT1`): đến hạn thì đưa vào bảng này và chờ xác nhận của người có quyền `retention.destroy.confirm`. Không có tác vụ định kỳ nào xoá dữ liệu nghiệp vụ. Tiêu huỷ **không** áp cho `audit_log` và `case_state_history` (`AC-072`), nên hai bảng đó không có trong `chk_rdi_target_type`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `policy_code` | `text` FK → `retention_policy.code` | có | — | sàn | |
| `target_type` | `text` | có | — | sàn | `case_document`, `listing_media`, `complaint_document`, `export_file`, `integration_payload`, `notification`. |
| `target_id` | `uuid` | có | — | sàn | Không đặt khoá ngoài vì trỏ tới nhiều bảng. `UNIQUE (target_type, target_id, policy_code)`. |
| `target_label` | `text` | có | — | sàn | Nhãn hiển thị trên danh sách chờ xét. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | không | — | sàn | Để nhóm theo đơn vị và áp phạm vi dữ liệu. |
| `registry_branch_id` | `uuid` FK → `registry_branch.id` | không | — | sàn | |
| `retention_started_at` | `date` | có | — | sàn | Mốc bắt đầu tính, theo `retention_policy.start_event`. |
| `retention_expired_at` | `date` | có | — | sàn | Ngày đến hạn. |
| `status` | `retention_due_status` | có | `due` | sàn | `due` chờ xét, `confirmed` đã xác nhận tiêu huỷ, `destroyed` đã tiêu huỷ, `on_hold` đang giữ lại vì lý do pháp lý. |
| `legal_hold` | `boolean` | có | `false` | sàn | Cờ giữ lại vì lý do pháp lý. **Ưu tiên cao hơn mọi chính sách thời hạn** ([bảo mật](09-bao-mat.md) mục 9.11). Bật cờ buộc `status = 'on_hold'` và buộc có lý do cùng người đặt. |
| `legal_hold_reason` | `text` | không | — | sàn | Không rỗng khi `legal_hold = true`. |
| `legal_hold_set_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `legal_hold_set_at` | `timestamptz` | không | — | sàn | |
| `legal_hold_released_by` | `uuid` FK → `officer.id` | không | — | sàn | Chỉ lãnh đạo đơn vị gỡ được, kèm lý do ghi lại. |
| `legal_hold_released_at` | `timestamptz` | không | — | sàn | |
| `confirmed_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `confirmed_at` | `timestamptz` | không | — | sàn | |
| `decision_document_no` | `text` | không | — | sàn | **Bắt buộc, không rỗng** khi `status` là `confirmed` hoặc `destroyed` (`QT-RT2`). |
| `destruction_reason` | `text` | không | — | sàn | **Bắt buộc, không rỗng** khi xác nhận tiêu huỷ. |
| `destroyed_at` | `timestamptz` | không | — | sàn | Bắt buộc khi `status = 'destroyed'`. |
| `anchor_id` | `uuid` | không | — | sàn | Lô ghi mốc của quyết định tiêu huỷ (`QT-RT4`), **trên lớp primary của pha hiện tại**, không cố định một mạng. Không đặt khoá ngoài để không chặn ghi khi ghi mốc chưa xong. Bảng này không bất biến nên cột điền được sau; đầy đủ các lớp xem `anchor_record_link` (mục 10.2a). |
| `policy_version` | `integer` | không | — | sàn | Phiên bản danh mục đã dùng để tính hạn (mục 10.14a). Thêm ở task T4.C1; rỗng với mục lập trước đó. |
| `legal_hold_id` | `uuid` FK → `retention_legal_hold.id` | không | — | sàn | Cờ mức hồ sơ đang hoặc đã giữ mục này (mục 10.15a). Thêm ở task T4.C1. |
| `legal_hold_release_reason` | `text` | không | — | sàn | Lý do gỡ, chép từ cờ mức hồ sơ. Bắt buộc, không rỗng khi có `legal_hold_released_at` (`chk_rdi_hold_release`, T4.C1). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Thêm ở task T4.C1 (`document` V007), **đề xuất của tài liệu**. Mục do **tiến trình nền đề nghị**, lãnh đạo đơn vị duyệt; không có cột cán bộ đề nghị ([đặc tả API](04-api.md) `QT-RT7`). Trigger `trg_rdi_hold_blocks_destroy` chặn chuyển sang `confirmed`, `destroyed` khi hồ sơ của giấy tờ đang có cờ giữ lại (hàm `retention_case_on_hold`, `SECURITY DEFINER`, chủ `gddd_integrity`, không phụ thuộc phạm vi của phiên). Chính sách hàng (ràng buộc 10): `p_rdi_scope` theo `admin_unit_code` (`app_unit_in_scope`; mục không gắn phường, xã chỉ cán bộ toàn thành phố thấy; quản trị hệ thống không thấy dòng nào, ràng buộc 9) và `p_rdi_system` cho tiến trình nền.

### 10.15a `retention_legal_hold` — Cờ giữ lại vì lý do pháp lý

Thêm ở task T4.C1 (`document` V007), **đề xuất của tài liệu** ([bảo mật](09-bao-mat.md) mục 9.11; [màn hình](07-man-hinh.md) A-18 "cờ khoá huỷ đặt ở mức hồ sơ và lan sang toàn bộ giấy tờ đính kèm"). Mỗi hồ sơ tối đa một cờ đang hiệu lực (`uq_rlh_active_case`). Chỉ một chuyển: đang hiệu lực → đã gỡ (`trg_rlh_guard_upd`, cột lúc đặt cờ không đổi); không xoá (`trg_rlh_no_delete`). Đặt và gỡ là quyết định của lãnh đạo đơn vị, ghi `audit_log` và ghi mốc `retention_legal_hold` ([đặc tả API](04-api.md) `QT-RT9`). Chính sách hàng `p_rlh_scope` theo `admin_unit_code`, `p_rlh_system` cho tiến trình nền.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `case_id` | `uuid` FK → `transaction_case.id` | có | — | sàn | Hồ sơ bị giữ. Khác schema, không khoá ngoài. |
| `case_code` | `text` | có | — | sàn | Mã hồ sơ để hiển thị, không rỗng. |
| `admin_unit_code` | `text` FK → `admin_unit.code` | có | — | sàn | Phường, xã của hồ sơ lúc đặt cờ, lấy qua `CaseAccessService`. Dùng cho chính sách hàng. |
| `reason` | `text` | có | — | sàn | Lý do giữ, không rỗng (`chk_rlh_reason`). |
| `basis_document_no` | `text` | không | — | sàn | Số văn bản làm căn cứ (thông báo thụ lý của toà, quyết định giải quyết khiếu nại); có thì không rỗng. |
| `set_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | Lãnh đạo đặt cờ. |
| `set_at` | `timestamptz` | có | `now()` | sàn | |
| `released_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Lãnh đạo gỡ cờ. |
| `released_at` | `timestamptz` | không | — | sàn | Không sớm hơn `set_at`. |
| `release_reason` | `text` | không | — | sàn | Ba cột gỡ cờ cùng có hoặc cùng rỗng, lý do không rỗng (`chk_rlh_release`). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 10.16 `document_template` — Biểu mẫu và mẫu thông báo

Nhóm chức năng 3. Từ task T2.C2, mẫu thông báo có bảng riêng ở schema `notification` (mục 10.27, đề xuất của tài liệu, `CC-152`); bảng này giữ biểu mẫu hành chính, giá trị `notification_template` của `kind` giữ lại tới khi `CC-152` có câu trả lời. Từ task T4.C1 (đề xuất của tài liệu) biểu mẫu hành chính phục vụ ở `/admin/document-templates/**` của `document-service` ([đặc tả API](04-api.md) mục 3.19, `QT-TP9`); dòng `kind = notification_template` không trả và không tạo mới qua đường đó. Bản ghi này là đầu mục; nội dung nằm ở `document_template_version`. Danh sách biến thay thế được phép là **cố định trong mã nguồn**, không lưu ở đây ([bảo mật](09-bao-mat.md) mục 9.11), vì cho biểu mẫu truy cập tuỳ ý dữ liệu hồ sơ qua cú pháp biến là để người soạn biểu mẫu đọc được dữ liệu ngoài quyền của mình.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Mã biểu mẫu, dùng trong `notification.template_code` và trong văn bản hành chính sinh ra. |
| `name` | `text` | có | — | sàn | |
| `kind` | `document_template_kind` | có | — | sàn | `administrative_form` biểu mẫu hành chính, `notification_template` mẫu thông báo. |
| `description` | `text` | không | — | sàn | |
| `status` | `publishable_content_status` | có | `draft` | sàn | |
| `published_version_no` | `integer` | không | — | sàn | Phiên bản đang phát hành. Bắt buộc khi `status = 'published'`. |
| `published_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 10.17 `document_template_version` — Phiên bản biểu mẫu

Nhóm chức năng 3. **Người soạn không tự phát hành được.** Hai cột người soạn và người phát hành tách rời, và ràng buộc `chk_dtv_no_self_publish` chặn hai cột bằng nhau, kể cả khi tài khoản có cả hai quyền (`AC-006`, `QT-TP2`). Ràng buộc so khớp theo người soạn bản nháp, không theo vai trò, nên không có cách nào lách bằng cấp thêm quyền.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `template_code` | `text` FK → `document_template.code` | có | — | sàn | |
| `version_no` | `integer` | có | — | sàn | `UNIQUE (template_code, version_no)`. Văn bản sinh từ biểu mẫu ghi lại **cả** `template_code` và `version_no` (`QT-TP7`). |
| `body` | `text` | có | — | sàn | Nội dung biểu mẫu. Làm sạch theo danh sách thẻ được phép, không theo danh sách thẻ bị cấm. |
| `placeholders` | `text[]` | có | `'{}'` | sàn | Các biến thay thế dùng trong `body`. Phải nằm trong danh sách biến cố định của mã nguồn. |
| `sample_data` | `jsonb` | có | `'{}'` | sàn | Dữ liệu mẫu cho chức năng kết xuất thử bản nháp. |
| `status` | `publishable_content_status` | có | `draft` | sàn | |
| `change_note` | `text` | không | — | sàn | |
| `drafted_by_officer_id` | `uuid` FK → `officer.id` | **có** | — | sàn | Người soạn bản nháp. Luôn có. |
| `drafted_at` | `timestamptz` | có | `now()` | sàn | |
| `published_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Người phát hành. **Buộc khác** `drafted_by_officer_id`. Bắt buộc khi `status = 'published'`. |
| `published_at` | `timestamptz` | không | — | sàn | |
| `effective_from` | `timestamptz` | không | — | sàn | |
| `withdrawn_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `withdrawn_at` | `timestamptz` | không | — | sàn | |
| `withdraw_reason` | `text` | không | — | sàn | Bắt buộc, không rỗng khi `status = 'withdrawn'`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `UNIQUE (template_code) WHERE status = 'draft'` thực thi quy tắc mỗi biểu mẫu có tối đa **một** bản nháp đang mở (`QT-TP6`). Phiên bản đã phát hành không sửa trực tiếp: sửa nghĩa là tạo bản nháp phiên bản mới rồi phát hành lại, bản cũ giữ trong lịch sử (`AC-007`).

### 10.18 `news_article` — Tin tức và thông báo chính thức

Nhóm chức năng 8. Vùng công khai của nhóm này **không** chứa mã hồ sơ, tên công dân hay số định danh: tin tức là nội dung chính sách và hướng dẫn, không phải thông báo về một hồ sơ cụ thể (`QT-NW6`). Thông báo về một hồ sơ đi qua `notification`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `slug` | `text` | có | — | sàn | Đường dẫn công khai của tin. `UNIQUE`. |
| `category` | `news_category` | có | — | sàn | `policy`, `guide`, `announcement`, `price_notice`. |
| `status` | `publishable_content_status` | có | `draft` | sàn | |
| `current_version_no` | `integer` | không | — | sàn | Phiên bản mới nhất, kể cả bản nháp. Không đặt khoá ngoài để tránh vòng khoá ngoài giữa hai bảng. |
| `published_version_no` | `integer` | không | — | sàn | Phiên bản đang hiển thị công khai. Bắt buộc khi `status = 'published'`. |
| `published_at` | `timestamptz` | không | — | sàn | |
| `withdrawn_at` | `timestamptz` | không | — | sàn | Bắt buộc khi `status = 'withdrawn'`. |
| `is_pinned` | `boolean` | có | `false` | sàn | Ghim lên đầu chuyên trang. Từ task T4.C2 (đề xuất, [API](04-api.md) `QT-NW13`): chép từ `news_article_version.is_pinned` của phiên bản khi phát hành, không sửa từ bản nháp. Từ task T4.C3 (đề xuất, `notification` V007): trigger `trg_na_pin_follows_version_ins`, `_upd` buộc bằng ghim của phiên bản đang phát hành khi `status = published`, `false` khi `draft`, `withdrawn`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Thu hồi tin **không** xoá bản ghi (`QT-NW7`): tin chuyển sang `withdrawn`, giữ nguyên nội dung và lịch sử, vì tin đã phát hành trên cổng của cơ quan nhà nước là một văn bản đã công bố.

### 10.19 `news_article_version` — Phiên bản tin

Nhóm chức năng 8. Cùng quy tắc tách người soạn và người phát hành như biểu mẫu: `chk_nav_no_self_publish` chặn người phát hành là chính người soạn bản nháp đó (`AC-006`). Quy tắc "quản trị hệ thống soạn được nhưng không phát hành được" (`AC-008`) thực thi bằng mã quyền `news.publish`, không bằng ràng buộc bảng, vì đó là phân quyền chứ không phải tính chất của dữ liệu.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `article_id` | `uuid` FK → `news_article.id` | có | — | sàn | |
| `version_no` | `integer` | có | — | sàn | `UNIQUE (article_id, version_no)`. |
| `title` | `text` | có | — | sàn | |
| `summary` | `text` | có | — | sàn | |
| `body` | `text` | có | — | sàn | Làm sạch theo danh sách thẻ được phép. |
| `attachment_keys` | `text[]` | có | `'{}'` | sàn | Tệp kèm theo, đi qua đúng đường kiểm tra tệp tải lên như giấy tờ hồ sơ. |
| `is_pinned` | `boolean` | có | `false` | sàn | Ghim khi phiên bản được phát hành. Thêm ở task T4.C2 (`notification` V006, đề xuất, [API](04-api.md) `QT-NW13`). Phiên bản đã rời nháp không đổi giá trị (`trg_nav_pin_frozen`, `notification` V007, T4.C3). |
| `status` | `publishable_content_status` | có | `draft` | sàn | |
| `drafted_by_officer_id` | `uuid` FK → `officer.id` | **có** | — | sàn | Người soạn. Luôn có. |
| `drafted_at` | `timestamptz` | có | `now()` | sàn | |
| `published_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Người phát hành. **Buộc khác** `drafted_by_officer_id`. |
| `published_at` | `timestamptz` | không | — | sàn | |
| `withdrawn_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `withdrawn_at` | `timestamptz` | không | — | sàn | |
| `withdraw_reason` | `text` | không | — | sàn | Bắt buộc, không rỗng khi `status = 'withdrawn'`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `UNIQUE (article_id) WHERE status = 'draft'`: mỗi tin có tối đa một bản nháp đang mở.

### 10.20 `content_publication_log` — Nhật ký phát hành nội dung

Nhóm chức năng 3 và 8. Bảng bất biến: chỉ `INSERT` và `SELECT`, trigger `trg_cpl_immutable` chặn `UPDATE` và `DELETE`. Mỗi lần phát hành hoặc thu hồi ghi **cả hai người**: người soạn và người phát hành (`AC-007`, `QT-TP5`, `QT-NW5`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `content_kind` | `content_kind` | có | — | sàn | `news_article` hoặc `document_template`. Mẫu thông báo (`notification_template`) **không** ghi bảng này: phát hành, thu hồi mẫu thông báo ghi `audit_log` nhóm `config_change` tới khi chốt `CC-152` (task T2.C3, đề xuất của tài liệu). |
| `content_ref` | `text` | có | — | sàn | `news_article.slug` hoặc `document_template.code`. |
| `content_version_no` | `integer` | có | — | sàn | |
| `action` | `content_publication_action` | có | — | sàn | `draft_created`, `draft_updated`, `published`, `withdrawn`. |
| `drafted_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Bắt buộc khi `action = 'published'`. |
| `published_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Bắt buộc khi `action = 'published'`, và **buộc khác** `drafted_by_officer_id`. |
| `acted_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | Người thực hiện chính hành vi này. |
| `acted_at` | `timestamptz` | có | `now()` | sàn | |
| `reason` | `text` | không | — | sàn | Bắt buộc, không rỗng khi `action = 'withdrawn'`. Với `action = 'published'` là `publish_note` của `PublishRequest` nếu có (task T2.C3, đề xuất), cho tin tức và biểu mẫu; với mẫu thông báo `publish_note` chỉ lưu trong `audit_log.details`. Không có cột riêng. |
| `audit_log_id` | `uuid` | không | — | sàn | Không đặt khoá ngoài vì `audit_log` là bảng phân vùng có khoá chính kép. |

### 10.21 `periodic_report_schedule` — Cấu hình kỳ báo cáo định kỳ

Nhóm chức năng 9.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | |
| `name` | `text` | có | — | sàn | |
| `frequency` | `report_frequency` | có | — | sàn | `monthly`, `quarterly`, `semiannual`, `annual`. |
| `due_offset_days` | `integer` | có | — | sàn | Số ngày sau khi hết kỳ là hạn nộp. Ràng buộc 0 đến 180. |
| `reminder_before_days` | `integer` | có | `3` | sàn | Mốc nhắc trước hạn nộp. |
| `recipient_label` | `text` | có | — | sàn | Nơi nhận báo cáo. |
| `template_code` | `text` FK → `document_template.code` | không | — | sàn | Biểu mẫu của kỳ. |
| `scope_kind` | `text` | có | `city` | sàn | `city`, `branch`, `admin_unit`: kỳ lập ở cấp nào. |
| `requires_signature` | `boolean` | có | `true` | sàn | Chốt kỳ bắt buộc ký số cá nhân (`AC-031`). |
| `is_active` | `boolean` | có | `true` | sàn | |
| `legal_basis` | `text` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

`[CẦN CHỐT]` Danh sách kỳ báo cáo định kỳ phải nộp, biểu mẫu từng kỳ, nơi nhận và thời hạn nộp. Vì vậy `../specs/schema.sql` **không có dữ liệu khởi tạo** cho bảng này. Ai trả lời: Sở Nông nghiệp và Môi trường, và Văn phòng Đăng ký đất đai thành phố.

### 10.22 `periodic_report` — Kỳ báo cáo định kỳ

Nhóm chức năng 9. Khác với báo cáo tra cứu ở `report_export_request`: kỳ báo cáo có thời hạn nộp, có người lập, có người chốt. **Người lập không tự chốt kỳ**: `chk_pr_no_self_finalize` chặn hai cột bằng nhau (`QT-PP1`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `schedule_code` | `text` FK → `periodic_report_schedule.code` | có | — | sàn | |
| `period_label` | `text` | có | — | sàn | Nhãn kỳ, ví dụ `Tháng 11/2026`. |
| `period_from`, `period_to` | `date` | có | — | sàn | Khoảng của kỳ. `period_to >= period_from`. |
| `due_at` | `timestamptz` | có | — | sàn | Hạn nộp, tính từ `period_to` cộng `due_offset_days`. |
| `status` | `periodic_report_status` | có | `not_started` | sàn | `not_started`, `preparing`, `finalized`, `overdue`, `adjusted`. Quá hạn sinh cảnh báo cho lãnh đạo đơn vị; hệ thống **không** tự chốt kỳ hộ (`QT-PP7`). |
| `admin_unit_code` | `text` FK → `admin_unit.code` | không | — | sàn | |
| `registry_branch_id` | `uuid` FK → `registry_branch.id` | không | — | sàn | |
| `figures` | `jsonb` | có | `'{}'` | sàn | **Số liệu đã chốt tại thời điểm `finalize`**, lưu thành bản ghi, không tính lại mỗi lần đọc (`QT-PP4`). |
| `figures_frozen_at` | `timestamptz` | không | — | sàn | Bắt buộc khi kỳ đã chốt. |
| `prepared_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Người lập số liệu. |
| `prepared_at` | `timestamptz` | không | — | sàn | |
| `finalized_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Người chốt kỳ. **Buộc khác** `prepared_by_officer_id`. |
| `finalized_at` | `timestamptz` | không | — | sàn | |
| `signature_info` | `jsonb` | không | — | sàn | Thông tin chữ ký số cá nhân. Bắt buộc khi kỳ đã chốt (`AC-031`, `QT-PP2`). |
| `signed_document_key` | `text` | không | — | sàn | |
| `adjusts_report_id` | `uuid` FK → `periodic_report.id` | không | — | sàn | Bản điều chỉnh trỏ về kỳ đã chốt. Kỳ đã chốt **không sửa được**; sửa nghĩa là lập bản điều chỉnh, bản đã chốt giữ trong lịch sử (`QT-PP3`). |
| `adjust_reason` | `text` | không | — | sàn | Bắt buộc, không rỗng khi có `adjusts_report_id`. |
| `anchor_id` | `uuid` | không | — | sàn | Lô ghi mốc của kỳ báo cáo đã chốt (`QT-PP6`), **trên lớp primary của pha hiện tại**, không cố định một mạng. Không đặt khoá ngoài. Đầy đủ các lớp xem `anchor_record_link` (mục 10.2a). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `uq_pr_period` trên `(schedule_code, period_label, registry_branch_id, admin_unit_code)` với điều kiện `adjusts_report_id IS NULL` — một kỳ gốc cho mỗi cặp lịch và phạm vi, còn bản điều chỉnh không tính vào ràng buộc.

### 10.23 `data_quality_threshold` — Ngưỡng gắn cờ lệch dữ liệu

Nhóm chức năng 7. Bản ghi lệch nằm ở `sync_error_queue` (mục 10.5); bảng này chỉ chứa ngưỡng gắn cờ. Đổi ngưỡng **không** đánh giá lại các bản ghi lệch đã mở: ngưỡng áp cho lần đối chiếu sau, nên có `effective_from` (`QT-DQ5`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Ví dụ `area_diff_pct`. |
| `name` | `text` | có | — | sàn | |
| `value_type` | `data_quality_value_type` | có | — | sàn | `integer`, `decimal`, `percent`. |
| `value` | `numeric(14,4)` | có | — | sàn | Giá trị ngưỡng. |
| `min_value`, `max_value` | `numeric(14,4)` | không | — | sàn | Giới hạn giá trị cho phép đặt, để giao diện chặn trước. |
| `severity` | `data_quality_severity` | có | `medium` | sàn | Mức ảnh hưởng nghiệp vụ gán cho bản ghi lệch vượt ngưỡng. |
| `flag_error_code` | `sync_error_code` | có | — | sàn | Vượt ngưỡng thì sinh bản ghi `sync_error_queue` với mã lỗi này. Đây là chỗ nối hai góc nhìn của cùng một dữ liệu (`QT-DQ2`). |
| `blocks_transaction` | `boolean` | có | `true` | sàn | Thửa đất đang lệch giữ `trade_status = 'locked'` (`QT-DQ4`). |
| `is_active` | `boolean` | có | `true` | sàn | |
| `basis_note` | `text` | không | — | sàn | Căn cứ của ngưỡng. |
| `effective_from` | `timestamptz` | có | `now()` | sàn | |
| `updated_by` | `uuid` FK → `officer.id` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Dữ liệu khởi tạo ở `../specs/schema.sql` mục 12.12 chỉ có một dòng: mức lệch diện tích 0,5%, lấy từ nghĩa của `sync_error_code` `e_area_diff`. `[CẦN CHỐT]` các ngưỡng còn lại — Văn phòng Đăng ký đất đai thành phố trả lời mức lệch nào đủ để tạm khoá giao dịch thửa đất với từng loại lệch.

### 10.24 `integration_verbose_window` — Cửa sổ bật ghi nội dung thông điệp

Nhóm chức năng 2. Bật ghi nội dung là thao tác **có thời hạn**, tối đa 60 phút, luôn có `expires_at`, tự tắt khi hết hạn. **Không có cách bật vô thời hạn** (`QT-IL2`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `endpoint_code` | `text` FK → `integration_endpoint.code` | có | — | sàn | |
| `enabled_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `approved_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | Ràng buộc buộc khác người thực hiện (`QT-IL3`). |
| `reason` | `text` | có | — | sàn | Không rỗng. |
| `duration_minutes` | `smallint` | có | — | sàn | Ràng buộc 1 đến 60. |
| `started_at` | `timestamptz` | có | `now()` | sàn | |
| `expires_at` | `timestamptz` | có | — | sàn | Lớn hơn `started_at`. |
| `disabled_at` | `timestamptz` | không | — | sàn | Tắt trước thời hạn. |
| `disabled_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `payload_retention_days` | `smallint` | có | `7` | sàn | Ràng buộc `CHECK (= 7)`: nội dung đã ghi lưu tối đa 7 ngày rồi tự xoá, không đi vào luồng lưu trữ dài hạn và **không** kết xuất được (`QT-IL4`). |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất một phần `UNIQUE (endpoint_code) WHERE disabled_at IS NULL` — một đầu nối chỉ có một cửa sổ đang mở.

### 10.25 `integration_call_log` — Nhật ký từng lần gọi kết nối

Nhóm chức năng 2. Bảng **phân vùng theo tháng** như `audit_log`, vì đây là bảng tăng nhanh thứ hai của hệ thống: mỗi lần sàn gọi ra tám hệ thống ngoài sinh một dòng.

**Tuyệt đối không lưu dữ liệu cá nhân nguyên bản** ([bảo mật](09-bao-mat.md) mục 9.11). Nơi lưu nội dung của cửa sổ gỡ lỗi ("vùng lưu riêng" mà `payload_ref` trỏ tới) chưa có trong lược đồ: `[CẦN CHỐT]` `CC-124`. Thiết kế cột thể hiện điều này ở ba chỗ:

| Chỗ | Cách thể hiện |
|---|---|
| 1 | Không có cột nào chứa thân thông điệp. Nội dung chỉ tồn tại ở vùng lưu riêng của cửa sổ gỡ lỗi; bảng chỉ giữ `payload_ref` và `payload_expires_at`. |
| 2 | `request_path_masked` là đường dẫn **đã che trước khi ghi**, không ghi rồi che khi hiển thị. Nếu đường dẫn gọi ra ngoài có số định danh, số Giấy chứng nhận hay số điện thoại thì che ở tầng ghi log. |
| 3 | `masking_applied` có ràng buộc `CHECK (masking_applied = true)`: không ghi được một dòng tự nhận là chưa che. |

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` | có | `gen_random_uuid()` | sàn | Khoá chính kép cùng `occurred_at`. |
| `occurred_at` | `timestamptz` | có | `now()` | sàn | Khoá phân vùng. |
| `endpoint_code` | `text` | có | — | sàn | Trỏ tới `integration_endpoint.code`. Không đặt khoá ngoài vì bảng phân vùng ghi với lưu lượng cao. |
| `operation` | `text` | có | — | sàn | Thao tác đã gọi, ví dụ `get_parcel_by_code`. |
| `direction` | `integration_call_direction` | có | `outbound` | sàn | `outbound` sàn gọi ra, `inbound` webhook gọi vào. |
| `http_method` | `text` | không | — | sàn | |
| `request_path_masked` | `text` | có | — | sàn | **Đường dẫn đã che.** Không bao giờ chứa giá trị nhận dạng dạng rõ. |
| `http_status` | `integer` | không | — | sàn | Rỗng khi lỗi ở tầng vận chuyển. |
| `result_code` | `text` | có | — | sàn | Mã kết quả theo quy ước đầu nối. |
| `error_class` | `text` | không | — | sàn | Nhóm lỗi ở tầng đầu nối: `timeout`, `unavailable`, `auth`, `rate_limit`, `data_conflict`, `bad_request`, `other`. |
| `latency_ms` | `integer` | có | — | sàn | Không âm. |
| `retry_count` | `smallint` | có | `0` | sàn | |
| `record_count` | `integer` | không | — | sàn | Số bản ghi trả về. |
| `trace_id` | `text` | có | — | sàn | Mã tương quan để lần ra hồ sơ liên quan. Đây là cách đúng để gỡ lỗi mà không đưa dữ liệu cá nhân vào nhật ký kỹ thuật. |
| `request_id` | `text` | không | — | sàn | Khớp `audit_log.request_id`. |
| `correlated_sync_job_id` | `uuid` | không | — | sàn | Phiên đồng bộ liên quan. Không đặt khoá ngoài. |
| `masking_applied` | `boolean` | có | `true` | sàn | Ràng buộc `CHECK (= true)`. |
| `payload_capture` | `integration_payload_capture` | có | `none` | sàn | `none` mặc định, `verbose_window` chỉ khi lần gọi nằm trong một cửa sổ gỡ lỗi. |
| `verbose_window_id` | `uuid` | không | — | sàn | Trỏ tới `integration_verbose_window.id`. |
| `payload_ref` | `text` | không | — | sàn | Khoá tới vùng lưu riêng. **Nội dung không nằm trong bảng này.** |
| `payload_expires_at` | `timestamptz` | không | — | sàn | Thời điểm nội dung tự xoá, tối đa 7 ngày sau khi ghi. |
| `case_code` | `text` | không | — | sàn | Mã hồ sơ của lần gọi nếu lời gọi gắn một hồ sơ (yêu cầu thanh toán, tờ khai, hồ sơ công chứng, đề nghị chi), để lọc ở A-14. Không phải dữ liệu cá nhân. Thêm ở task T3.C1 (`land_parcel` V013), đề xuất. |

Ràng buộc `chk_icl_payload` buộc ba cột `payload_*` và `verbose_window_id` cùng rỗng khi `payload_capture = 'none'`, và cùng có giá trị khi `payload_capture = 'verbose_window'`. Nghĩa là không ghi được nội dung thông điệp ngoài một cửa sổ gỡ lỗi đã được phê duyệt.

Phân vùng `PARTITION BY RANGE (occurred_at)`, mỗi tháng một phân vùng, tạo trước 3 tháng bởi job `partition_maintenance`. Giữ 90 ngày theo [phi chức năng](10-phi-chuc-nang.md) mục 10.5, rồi gỡ phân vùng bằng `DETACH` và `DROP`; số liệu tổng hợp theo ngày giữ 24 tháng trong ClickHouse. Bảng **không** bất biến vì nội dung đã ghi trong cửa sổ gỡ lỗi phải xoá được khi hết 7 ngày.

### 10.26 `integration_webhook_receipt` — Biên nhận webhook vào

Thêm ở task T1.C5, theo [API](04-api.md) mục 4.1 QT-W2 (tham chiếu duy nhất có ràng buộc `UNIQUE`, lần đến trùng bị bỏ qua) và QT-W4 (nội dung lưu vào cột `jsonb` để truy vết). Bảng của `integration-gateway`, đặt ở schema `land_parcel` như năm bảng tích hợp khác. Chỉ lưu webhook đã xác minh (QT-W1). Nội dung **đã che trước khi ghi**, không lưu dữ liệu cá nhân nguyên bản, cùng nguyên tắc với `integration_call_log` ([bảo mật](09-bao-mat.md) mục 9.11).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `endpoint_code` | `text` FK → `integration_endpoint.code` | có | — | sàn | Đầu nối gửi webhook. |
| `webhook_ref` | `text` | có | — | hệ thống ngoài | Tham chiếu duy nhất do bên gửi cấp. iLIS chưa có tài liệu: `CC-08`. Không rỗng. |
| `received_at` | `timestamptz` | có | `now()` | sàn | |
| `payload_masked` | `jsonb` | có | — | sàn | Nội dung đã che. Thời hạn giữ `[CẦN CHỐT]` `CC-124`. |
| `masking_applied` | `boolean` | có | `true` | sàn | Ràng buộc `CHECK (= true)`, như `integration_call_log`. |
| `request_id` | `text` | không | — | sàn | Khớp `audit_log.request_id`. |
| `processed_at` | `timestamptz` | không | — | sàn | Thời điểm xử lý xong việc đã ghi vào hộp thư ra (QT-W3). |
| `process_error` | `text` | không | — | sàn | Lỗi xử lý gần nhất, không chứa dữ liệu cá nhân. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: chỉ mục duy nhất `uq_webhook_receipt_ref` trên `(endpoint_code, webhook_ref)`; `chk_iwr_ref`, `chk_iwr_masking`. Chỉ mục một phần `idx_webhook_receipt_pending` cho bản ghi chưa xử lý.

---

### 10.26a `tax_declaration_tracking` — Theo dõi tờ khai thuế

Đề xuất của tài liệu (task T3.C1, `land_parcel` V013). Tờ khai `transaction-service` đã nộp qua `TaxService.SubmitTaxDeclaration` mà chưa có kết quả; tác vụ `tax_obligation` của `integration-gateway` thăm dò dòng `processing` và phát `tax.notice_received` đúng một lần khi cơ quan thuế ra thông báo hoặc từ chối ([tích hợp](05-tich-hop.md) mục 5.6: gọi bất đồng bộ). Không chứa dữ liệu cá nhân, không chính sách hàng, như `sync_job`. Chỉ `svc_integration_gateway` đọc ghi.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | `aggregate_id` của `tax.notice_received`. |
| `declaration_ref` | `uuid` | có | — | sàn | `UNIQUE`. Khoá idempotent do `transaction-service` cấp. |
| `declaration_id` | `text` | không | — | thuế | Mã tờ khai do cơ quan thuế cấp. |
| `case_id` | `uuid` | có | — | sàn | Tham chiếu `transaction_case.id`, không khoá ngoại. |
| `case_code` | `text` | có | — | sàn | |
| `status` | `text` | có | `processing` | sàn | `processing`, `determined`, `rejected`, `abandoned` (quá số lần thăm dò tối đa, `CC-17`; không tự quyết thay cơ quan thuế). |
| `submitted_at` | `timestamptz` | có | `now()` | sàn | |
| `last_polled_at` | `timestamptz` | không | — | sàn | |
| `next_poll_at` | `timestamptz` | có | `now()` | sàn | Chỉ mục `idx_tdt_due` trên dòng `processing`. |
| `poll_count` | `integer` | có | `0` | sàn | |
| `result_at` | `timestamptz` | không | — | sàn | Bắt buộc khi khác `processing` (`chk_tdt_result`). |
| `tax_notice_no` | `text` | không | — | thuế | Bắt buộc khi `determined`. |
| `result_event_id` | `uuid` | không | — | sàn | `integration_outbox_event.id` của sự kiện đã phát. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

### 10.27 `notification_template` — Mẫu thông báo

Schema `notification`, thêm ở task T2.C2. **Đề xuất của tài liệu**, chờ `CC-152`: `/admin/templates/**` định tuyến tới `notification-service` ([đặc tả API](04-api.md) mục 1.9) nhưng mẫu nằm ở schema `document`, `notification-service` không đọc được ([kiến trúc](02-kien-truc.md) `ADR-001` hệ quả 1). Từ task T4.C1 (đề xuất): `/admin/templates/**` chỉ phục vụ bảng này; biểu mẫu hành chính tách sang `/admin/document-templates/**` của `document-service`. Đầu mục; nội dung ở `notification_template_version`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `code` | `text` PK | có | — | sàn | Mã mẫu, `^[a-z][a-z0-9_]*$`; là `notification.template_code`. |
| `name` | `text` | có | — | sàn | |
| `topic` | `text` | có | — | sàn | Nhóm thông báo, cùng tập giá trị với `notification.topic`. |
| `channels` | `notification_channel[]` | có | `'{in_app}'` | sàn | Kênh mẫu dùng được, ít nhất một. |
| `description` | `text` | không | — | sàn | |
| `status` | `publishable_content_status` | có | `draft` | sàn | |
| `published_version_no` | `integer` | không | — | sàn | Bắt buộc khi `status = 'published'`. |
| `published_at` | `timestamptz` | không | — | sàn | |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `chk_nt_code`, `chk_nt_topic`, `chk_nt_channels`, `chk_nt_published`.

### 10.28 `notification_template_version` — Phiên bản mẫu thông báo

Schema `notification`, thêm ở task T2.C2, đề xuất của tài liệu. Cùng quy tắc tách người soạn và người phát hành như `document_template_version` (`AC-006`, `QT-TP2`, `QT-TP6`), và chặt hơn: trigger `trg_ntv_content_frozen` chặn sửa `title`, `body`, `short_body`, `placeholders` khi phiên bản đã rời trạng thái nháp, và chặn phát hành lại phiên bản đã thu hồi (`AC-007`).

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `id` | `uuid` PK | có | `gen_random_uuid()` | sàn | |
| `template_code` | `text` FK → `notification_template.code` | có | — | sàn | |
| `version_no` | `integer` | có | — | sàn | `UNIQUE (template_code, version_no)`, từ 1. |
| `title` | `text` | có | — | sàn | Tiêu đề cho `in_app`, `email`. |
| `body` | `text` | có | — | sàn | Nội dung đầy đủ cho `in_app`, `email`. |
| `short_body` | `text` | không | — | sàn | Bản ngắn cho `sms`, `zalo`. Giới hạn độ dài theo nhà cung cấp chưa chốt (`CẦN CHỐT: T2.4-SMS-PROVIDER`, `T2.4-ZALO-API`). |
| `placeholders` | `text[]` | có | `'{}'` | sàn | Biến thay thế; phải nằm trong danh sách cố định của mã nguồn ([bảo mật](09-bao-mat.md) mục 9.11). |
| `sample_data` | `jsonb` | có | `'{}'` | sàn | Dữ liệu mẫu cho kết xuất thử. |
| `status` | `publishable_content_status` | có | `draft` | sàn | |
| `change_note` | `text` | không | — | sàn | |
| `drafted_by_officer_id` | `uuid` FK → `officer.id` | có | — | sàn | |
| `drafted_at` | `timestamptz` | có | `now()` | sàn | |
| `published_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | Buộc khác `drafted_by_officer_id`. |
| `published_at` | `timestamptz` | không | — | sàn | |
| `effective_from` | `timestamptz` | không | — | sàn | |
| `withdrawn_by_officer_id` | `uuid` FK → `officer.id` | không | — | sàn | |
| `withdrawn_at` | `timestamptz` | không | — | sàn | |
| `withdraw_reason` | `text` | không | — | sàn | Bắt buộc khi `status = 'withdrawn'`. |
| `created_at`, `updated_at`, `version` | | có | | sàn | |

Ràng buộc: `uq_ntv_version`, `chk_ntv_version_no`, `chk_ntv_title`, `chk_ntv_body`, `chk_ntv_short_body`, `chk_ntv_no_self_publish`, `chk_ntv_published`, `chk_ntv_withdrawn`; chỉ mục duy nhất một phần `uq_ntv_open_draft` (một bản nháp mở mỗi mẫu). Ghi `content_publication_log` khi phát hành, thu hồi: enum `content_kind` chưa có giá trị cho mẫu thông báo, thêm khi `CC-152` có câu trả lời.

### 10.29 `notification_dedup_key` — Khoá khử trùng thông báo

Schema `notification`, thêm ở task T2.C2 (sửa lỗi). Bảng **không phân vùng**, khoá chính `dedup_key`: một khoá sinh tối đa một thông báo dù sự kiện được giao lại lúc nào. `notification-service` chèn vào đây cùng giao dịch với dòng `notification` (`INSERT ... ON CONFLICT (dedup_key) DO NOTHING`; không có dòng nào được chèn thì bỏ qua thông báo). `svc_notification` chỉ có `SELECT`, `INSERT`.

| Trường | Kiểu | Bắt buộc | Mặc định | Nguồn | Mô tả |
|---|---|---|---|---|---|
| `dedup_key` | `text` PK | có | — | sàn | Như `notification.dedup_key`. |
| `notification_id` | `uuid` | có | — | sàn | `notification.id`; không khoá ngoại vì bảng đích phân vùng. |
| `notification_created_at` | `timestamptz` | có | — | sàn | `notification.created_at`, cùng `notification_id` là khoá chính của dòng thông báo. |
| `created_at` | `timestamptz` | có | `now()` | sàn | |

Dọn khoá cũ đi theo thời hạn lưu trữ của `notification` (mục 13), chưa làm.

## 11. Toàn bộ enum

Mỗi enum là một `CREATE TYPE ... AS ENUM` trong migration của schema dùng nó ở `../db/` (enum dùng chung nằm ở `../db/common/`); `../specs/schema.sql` là bản gộp. Giá trị bằng tiếng Anh snake_case, nghĩa bằng tiếng Việt. Thêm giá trị mới dùng `ALTER TYPE ... ADD VALUE`, không bao giờ xoá giá trị đã dùng.

| Enum | Giá trị | Nghĩa |
|---|---|---|
| `admin_unit_level` | `city` | Thành phố |
| | `ward` | Phường |
| | `commune` | Xã |
| `admin_unit_status` | `active` | Đang hiệu lực |
| | `merged` | Đã sắp xếp vào đơn vị khác |
| | `dissolved` | Đã giải thể |
| `land_use_term_type` | `indefinite` | Sử dụng lâu dài |
| | `fixed_term` | Có thời hạn |
| `land_price_position` | `position_1` | Vị trí 1 — mặt tiền đường |
| | `position_2` | Vị trí 2 — hẻm rộng từ 5 m |
| | `position_3` | Vị trí 3 — hẻm rộng 3 m đến dưới 5 m |
| | `position_4` | Vị trí 4 — hẻm rộng dưới 3 m |
| `ownership_form` | `sole` | Sử dụng riêng |
| | `joint_household` | Hộ gia đình |
| | `co_owned` | Đồng sử dụng |
| `certificate_status` | `issued` | Đã cấp |
| | `processing` | Đang xử lý |
| | `not_issued` | Chưa cấp |
| | `revoked` | Đã thu hồi |
| | `replaced` | Đã cấp đổi |
| `parcel_sync_status` | `matched` | Khớp dữ liệu iLIS |
| | `syncing` | Đang đồng bộ |
| | `mismatched_owner` | Lệch chủ sử dụng |
| | `mismatched_area` | Lệch diện tích |
| | `mismatched_address` | Lệch địa chỉ sau sắp xếp đơn vị hành chính |
| | `not_found` | iLIS không còn bản ghi |
| `parcel_trade_status` | `tradable` | Đủ điều kiện giao dịch |
| | `restricted` | Đang bị hạn chế quyền |
| | `in_case` | Đang có hồ sơ xử lý |
| | `locked` | Tạm khoá giao dịch do lệch dữ liệu |
| | `not_digitized` | Chưa số hoá |
| `restriction_type` | `seizure` | Kê biên để bảo đảm thi hành án |
| | `mortgage` | Thế chấp |
| | `planning_recovery` | Quy hoạch thu hồi |
| | `court_order` | Văn bản của toà án |
| | `other` | Loại khác |
| `restriction_status` | `active` | Đang chặn |
| | `expiring` | Sắp hết hiệu lực trong 30 ngày |
| | `expired` | Đã hết hiệu lực |
| | `released` | Đã gỡ chặn, cán bộ đã xác nhận |
| | `pending_review` | Cần cán bộ rà soát |
| `restriction_source` | `ilis_sync` | Tự động từ VNPT iLIS |
| | `enforcement_agency` | Tự động từ Cơ quan Thi hành án dân sự qua trục liên thông |
| | `planning_db` | Tự động từ cơ sở dữ liệu quy hoạch |
| | `court_manual` | Nhập tay từ văn bản giấy của Toà án nhân dân |
| | `bank_manual` | Nhập tay từ văn bản của ngân hàng |
| | `officer_manual` | Cán bộ nhập từ nguồn khác |
| `restriction_impact` | `block_all` | Chặn toàn bộ giao dịch |
| | `partial_limit` | Hạn chế một phần diện tích |
| | `informational` | Chỉ ghi nhận, không chặn |
| `party_kind` | `citizen` | Cá nhân hoặc hộ gia đình |
| | `organization` | Tổ chức |
| `identity_level` | `level_1` | VNeID mức 1 |
| | `level_2` | VNeID mức 2 |
| `account_status` | `active` | Hoạt động |
| | `locked` | Đã khoá |
| | `suspended` | Tạm đình chỉ |
| | `revoked` | Đã thu hồi. Chỉ dùng cho tài khoản cán bộ chuyển công tác hoặc nghỉ việc (`AC-038`); tài khoản công dân không nhận giá trị này |
| `delegation_status` | `pending_verification` | Chờ cán bộ xác nhận văn bản uỷ quyền |
| | `active` | Đang hiệu lực |
| | `expired` | Đã hết hiệu lực |
| | `revoked` | Đã thu hồi |
| `consent_purpose` | `case_processing` | Giải quyết hồ sơ giao dịch đất đai (bắt buộc) |
| | `case_notification` | Nhận thông báo về hồ sơ |
| | `policy_newsletter` | Nhận tin chính sách, quy hoạch (không bắt buộc) |
| | `price_publication` | Cho phép công bố giá giao dịch sau khi hoàn tất |
| | `analytics` | Phục vụ phân tích tổng hợp |
| `consent_status` | `granted` | Đã đồng ý |
| | `withdrawn` | Đã rút lại |
| `case_type` | `transfer` | Chuyển nhượng. Hình thức đi đủ 7 bước |
| | `gift` | Tặng cho |
| | `mortgage` | Thế chấp. Bỏ bước đặt cọc và bước công bố tin |
| | `inheritance` | Thừa kế. Nhiều người nhận trên một hồ sơ |
| | `lease` | Cho thuê quyền sử dụng. Bỏ bước đặt cọc và bước công bố tin |
| `case_state` | `draft` | Nháp |
| | `submitted` | Đã gửi, chờ tiếp nhận |
| | `received` | Đã tiếp nhận |
| | `verifying` | Đang xác thực pháp lý |
| | `pending_leader_approval` | Chờ lãnh đạo đơn vị duyệt (vượt ngưỡng) |
| | `published` | Đang công bố trên sàn |
| | `deposit_held` | Đã đặt cọc, tiền giữ tại Kho bạc |
| | `contract_signing` | Đang công chứng hợp đồng |
| | `registering` | Đang đăng bộ, sang tên |
| | `completed` | Hoàn tất |
| | `awaiting_supplement` | Chờ công dân bổ sung hồ sơ |
| | `suspended` | Tạm dừng do tranh chấp hoặc ngăn chặn |
| | `rejected` | Bị từ chối |
| | `returned` | Bị trả lại |
| | `cancelled` | Công dân thu hồi |
| `case_party_role` | `transferor` | Bên chuyển nhượng (`transfer`) |
| | `transferee` | Bên nhận chuyển nhượng (`transfer`) |
| | `co_owner` | Đồng sử dụng, dùng cho mọi hình thức |
| | `delegate` | Người được uỷ quyền, dùng cho mọi hình thức |
| | `notary_office` | Tổ chức công chứng, dùng cho mọi hình thức |
| | `donor` | Bên tặng cho (`gift`) |
| | `donee` | Bên được tặng cho (`gift`) |
| | `decedent` | Người để lại di sản (`inheritance`) |
| | `heir` | Người nhận thừa kế (`inheritance`), nhiều dòng trên một hồ sơ |
| | `mortgagor` | Bên thế chấp (`mortgage`) |
| | `mortgagee` | Bên nhận thế chấp, là tổ chức tín dụng (`mortgage`) |
| | `lessor` | Bên cho thuê (`lease`) |
| | `lessee` | Bên thuê (`lease`) |
| `inheritance_basis` | `will` | Thừa kế theo di chúc |
| | `law` | Thừa kế theo pháp luật |
| `lease_rent_cycle` | `monthly` | Trả tiền thuê theo tháng |
| | `quarterly` | Theo quý |
| | `semiannual` | Sáu tháng một lần (T3.C2, đề xuất, artboard `SubmitLease`) |
| | `yearly` | Theo năm |
| | `lump_sum` | Trả một lần cho cả thời hạn thuê |
| `verification_condition_code` | `has_certificate` | Khoản 1 — có Giấy chứng nhận quyền sử dụng đất |
| | `no_dispute` | Khoản 2 — không có tranh chấp đang được cơ quan có thẩm quyền thụ lý |
| | `no_seizure` | Khoản 3 — không bị kê biên, không bị áp dụng biện pháp khác để bảo đảm thi hành án |
| | `within_term` | Khoản 4 — còn trong thời hạn sử dụng đất |
| `supplementary_check_code` | `no_right_restriction` | Kiểm bổ sung thứ năm, ngoài Điều 55: quyền sử dụng đất không bị hạn chế (Luật Đất đai 2024). Thêm ở task T2.C3 |
| `verification_result` | `pass` | Đạt |
| | `fail` | Không đạt |
| | `pending` | Chờ kiểm tra |
| | `manual_check` | Cần kiểm thủ công |
| `verification_data_source` | `ilis` | VNPT iLIS |
| | `national_population_db` | Cơ sở dữ liệu quốc gia về dân cư |
| | `ward_committee` | Xác nhận của Ủy ban nhân dân cấp xã |
| | `enforcement_agency` | Cơ quan Thi hành án dân sự |
| | `court` | Toà án nhân dân |
| | `planning_db` | Cơ sở dữ liệu quy hoạch |
| | `officer_manual` | Cán bộ tự xác minh |
| `document_signature_status` | `valid` | Chữ ký số hợp lệ |
| | `invalid` | Chữ ký số không hợp lệ |
| | `expired` | Chứng thư số đã hết hạn |
| | `not_applicable` | Tệp không có chữ ký số |
| `document_review_status` | `pending` | Chờ kiểm |
| | `accepted` | Đã nhận |
| | `rejected` | Không nhận |
| | `resubmit_required` | Yêu cầu nộp lại |
| `supplement_status` | `open` | Đang chờ công dân bổ sung |
| | `fulfilled` | Đã bổ sung đủ |
| | `expired` | Quá hạn 15 ngày |
| | `cancelled` | Cán bộ thu hồi yêu cầu |
| `risk_flag_code` | `low_price` | Khai giá thấp hơn bảng giá quá ngưỡng |
| | `quick_resale` | Cùng thửa giao dịch lại trong thời gian ngắn |
| | `land_accumulation` | Một cá nhân nhận chuyển nhượng nhiều thửa trong 12 tháng |
| | `high_value` | Giá trị vượt ngưỡng duyệt hai cấp; giá trị theo hình thức như duyệt hai cấp ([API](04-api.md) `QT-AC14`, task T3.C3, đề xuất, `CC-208`) |
| | `owner_mismatch` | Lệch chủ sử dụng so với hồ sơ địa chính |
| | `area_mismatch` | Lệch diện tích so với trích lục bản đồ |
| `risk_flag_status` | `open` | Chưa xử lý |
| | `reviewed` | Cán bộ đã rà soát |
| | `dismissed` | Đã bỏ qua có lý do |
| `listing_status` | `pending_verification` | Chờ xác thực |
| | `published` | Đang công bố |
| | `deposited` | Đã có đặt cọc |
| | `completed` | Đã hoàn tất giao dịch |
| | `delisted` | Đã gỡ tin |
| | `expired` | Hết hạn hiển thị |
| | `restricted` | Bị hạn chế quyền sử dụng |
| `listing_media_type` | `image` | Ảnh |
| | `document` | Tài liệu |
| | `floor_plan` | Sơ đồ thửa |
| `fee_type` | `personal_income_tax` | Thuế thu nhập cá nhân chuyển nhượng |
| | `registration_fee` | Lệ phí trước bạ |
| | `appraisal_fee` | Phí thẩm định hồ sơ |
| | `change_registration_fee` | Phí đăng ký biến động đất đai |
| | `notary_fee` | Phí công chứng |
| | `other` | Khoản khác |
| | `mortgage_registration_fee` | Phí đăng ký thế chấp (T3.C2, đề xuất) |
| `fee_payer_role` | `transferor` | Bên chuyển nhượng nộp |
| | `transferee` | Bên nhận chuyển nhượng nộp |
| | `donor` | Bên tặng cho nộp (T3.C2, đề xuất) |
| | `donee` | Bên nhận tặng cho nộp |
| | `heir` | Người thừa kế nộp |
| | `mortgagor` | Bên thế chấp nộp |
| | `mortgagee` | Bên nhận thế chấp nộp |
| | `lessor` | Bên cho thuê nộp |
| | `lessee` | Bên thuê nộp |
| `fee_status` | `unpaid` | Chưa thu |
| | `pending_settlement` | Đã nộp, chờ đối soát |
| | `paid` | Đã thu và đã đối soát |
| | `waived` | Được miễn |
| | `cancelled` | Đã huỷ |
| `payment_method` | `online_gateway` | Thanh toán trực tuyến qua Cổng thanh toán Dịch vụ công quốc gia |
| | `bank_transfer` | Chuyển khoản theo mã hồ sơ |
| | `counter` | Nộp trực tiếp tại quầy |
| `payment_order_status` | `created` | Mới tạo |
| | `pending` | Đang chờ tiền về |
| | `partially_paid` | Đã nộp một phần |
| | `paid` | Đã nộp đủ |
| | `expired` | Hết hạn |
| | `cancelled` | Đã huỷ |
| `payment_txn_status` | `created` | Mới tạo |
| | `pending` | Đang xử lý |
| | `succeeded` | Thành công (trạng thái cuối) |
| | `failed` | Thất bại |
| | `expired` | Hết hạn |
| | `refunded` | Đã hoàn tiền |
| `escrow_status` | `holding` | Đang giữ |
| | `released` | Đã giải ngân cho bên bán |
| | `refunded` | Đã hoàn trả bên đặt cọc |
| | `overdue` | Quá hạn giữ 30 ngày |
| | `disputed` | Tranh chấp, giữ nguyên tại Kho bạc |
| `escrow_movement_type` | `deposit_in` | Tiền cọc vào |
| | `release_out` | Giải ngân ra |
| | `refund_out` | Hoàn trả ra |
| | `adjustment` | Điều chỉnh |
| `reconciliation_status` | `matched` | Khớp |
| | `unmatched_reference` | Không khớp mã hồ sơ do ghi sai nội dung chuyển khoản |
| | `amount_mismatch` | Lệch số tiền |
| | `missing_in_treasury` | Sàn có, Kho bạc không có |
| | `missing_in_platform` | Kho bạc có, sàn không có |
| | `resolved` | Cán bộ đã xử lý |
| `complaint_type` | `feedback` | Phản ánh, kiến nghị — trả lời trong 15 ngày |
| | `appeal` | Khiếu nại — trả lời trong 30 ngày |
| | `denunciation` | Tố cáo — trả lời trong 30 ngày |
| `complaint_status` | `draft` | Nháp |
| | `submitted` | Đã gửi |
| | `processing` | Đang xử lý |
| | `answered` | Đã trả lời |
| | `closed` | Đã kết thúc |
| | `rejected` | Không thụ lý |
| `audit_action_category` | `auth` | Đăng nhập, đăng xuất |
| | `case_decision` | Quyết định trên hồ sơ |
| | `data_edit` | Sửa dữ liệu |
| | `export` | Kết xuất dữ liệu |
| | `config_change` | Thay đổi cấu hình |
| | `permission_change` | Thay đổi phân quyền |
| | `integration` | Xử lý tích hợp |
| | `data_access` | Truy cập dữ liệu cá nhân |
| `audit_result` | `success` | Thành công |
| | `failure` | Thất bại |
| | `needs_review` | Cần xem xét |
| `anchor_mode` | `batch` | Gom lô theo cây Merkle |
| | `immediate` | Ghi mốc ngay một giao dịch |
| `anchor_status` | `pending` | Chờ gửi |
| | `submitted` | Đã gửi, chờ xác nhận |
| | `confirmed` | Đã xác nhận trên chuỗi |
| | `failed` | Lỗi |
| `anchor_network` | `local_hash_chain` | Lớp 1 — chuỗi băm nội bộ trong PostgreSQL (`transaction_hash_chain`) |
| | `besu` | Lớp 2 — mạng Hyperledger Besu riêng cấp tỉnh, 4 validator, IBFT 2.0 |
| | `ndachain` | Lớp 3 — blockchain quốc gia |
| `anchor_role` | `primary` | Sổ cái đối chiếu của pha hiện tại |
| | `secondary` | Lớp ghi kép, chờ đối chiếu với primary |
| | `archive` | Lớp giữ lịch sử sau khi đã chuyển pha |
| `anchor_cross_check_status` | `not_applicable` | Không có gì để đối chiếu (bản ghi primary hoặc archive) |
| | `pending` | Chờ đối chiếu |
| | `matched` | Khớp với lớp primary |
| | `mismatched` | Lệch — sự cố toàn vẹn, phải điều tra |
| `ledger_record_type` | `case_approval` | Duyệt hồ sơ |
| | `case_rejection` | Từ chối hồ sơ |
| | `case_step_change` | Mốc chuyển bước của hồ sơ |
| | `legal_data_change` | Sửa dữ liệu pháp lý |
| | `restriction_add` | Thêm văn bản ngăn chặn |
| | `restriction_remove` | Gỡ văn bản ngăn chặn |
| | `sync_error_resolution` | Quyết định xử lý bản ghi trong hàng đợi lỗi đồng bộ |
| | `retention_destruction` | Xác nhận tiêu huỷ tài liệu đã đến hạn |
| | `periodic_report_finalize` | Chốt kỳ báo cáo định kỳ |
| | `privacy_request_decision` | Quyết định trả lời hoặc từ chối yêu cầu của chủ thể dữ liệu (task T4.C0, đề xuất, `blockchain` V006) |
| | `retention_legal_hold` | Đặt hoặc gỡ cờ giữ lại vì lý do pháp lý của một hồ sơ (task T4.C1, đề xuất, `blockchain` V007) |
| | `setting_change` | Thay đổi cấu hình có hiệu lực, phê duyệt hoặc từ chối đề nghị thay đổi cấu hình (task T4.C2, đề xuất, `blockchain` V008, `CC-233`) |
| | `complaint_response` | Văn bản trả lời cuối cùng của phản ánh, khiếu nại, tố cáo (task T4.C2, đề xuất, `blockchain` V008, `CC-233`) |
| `integration_status` | `healthy` | Ổn định |
| | `degraded` | Chậm |
| | `down` | Không gọi được |
| | `not_connected` | Chưa kết nối |
| `sync_job_type` | `ilis_full` | Đồng bộ toàn bộ VNPT iLIS |
| | `ilis_delta` | Đồng bộ thay đổi VNPT iLIS |
| | `treasury_reconcile` | Đối soát Kho bạc |
| | `planning_layer` | Đồng bộ lớp quy hoạch |
| | `tax_obligation` | Lấy thông báo nghĩa vụ tài chính |
| | `notary_contract` | Liên thông hợp đồng công chứng |
| | `population_check` | Đối chiếu Cơ sở dữ liệu quốc gia về dân cư |
| `sync_job_status` | `queued` | Chờ chạy |
| | `running` | Đang chạy |
| | `succeeded` | Thành công |
| | `failed` | Thất bại |
| | `partial` | Thành công một phần |
| `sync_error_code` | `e_mismatch_owner` | Tên chủ sử dụng trên sàn khác hồ sơ địa chính |
| | `e_area_diff` | Diện tích lệch quá 0,5% giữa trích lục bản đồ và Giấy chứng nhận |
| | `e_addr_unresolved` | Địa chỉ cũ tách vào nhiều đơn vị hành chính mới |
| | `e_treasury_ref` | Giao dịch nộp tiền không khớp mã hồ sơ |
| | `e_cert_not_found` | Không tìm thấy Giấy chứng nhận |
| | `e_other` | Lỗi khác |
| `sync_error_status` | `open` | Chờ xử lý |
| | `investigating` | Đang xác minh |
| | `resolved` | Đã xử lý |
| | `ignored` | Bỏ qua có lý do |
| `notification_channel` | `zalo` | Zalo |
| | `sms` | Tin nhắn SMS |
| | `email` | Thư điện tử |
| | `in_app` | Trong ứng dụng |
| `notification_status` | `queued` | Chờ gửi |
| | `sent` | Đã gửi |
| | `delivered` | Đã nhận |
| | `failed` | Gửi thất bại |
| | `read` | Đã đọc |
| `export_request_status` | `pending_approval` | Chờ lãnh đạo phê duyệt |
| | `approved` | Đã phê duyệt |
| | `rejected` | Không phê duyệt |
| | `completed` | Đã kết xuất |
| | `failed` | Lỗi khi kết xuất |
| `officer_identity_source` | `keycloak` | Người dùng trong realm cán bộ của Keycloak tự host (D-08). **Mặc định, giai đoạn 1 luôn là giá trị này** |
| | `platform_db` | Tài khoản và mật khẩu lưu trong cơ sở dữ liệu của sàn (phương án QĐ-4). Bị `chk_officer_credential` cấm sau D-08 |
| | `agency_directory` | Thư mục người dùng của cơ quan. Không dùng: liên kết thư mục nay làm trong Keycloak |
| | `city_sso` | Hệ đăng nhập một lần của thành phố. Không dùng: nay là IdP môi giới của Keycloak |
| `second_factor_method` | `totp` | Ứng dụng sinh mã theo thời gian |
| | `security_key` | Thiết bị khoá vật lý |
| | `sms` | Tin nhắn gửi mã |
| `second_factor_status` | `pending_enrollment` | Đang đăng ký, chưa dùng được |
| | `active` | Đang dùng |
| | `revoked` | Đã vô hiệu |
| `officer_session_end_reason` | `logout` | Cán bộ tự đăng xuất |
| | `revoked_self` | Cán bộ thu hồi phiên của chính mình, không cần lý do |
| | `revoked_by_other` | Bị người khác buộc đăng xuất, **bắt buộc có lý do** |
| | `idle_timeout` | Hết hạn do không hoạt động |
| | `absolute_timeout` | Hết hạn tuyệt đối |
| | `ip_out_of_range` | Địa chỉ IP ra ngoài dải cho phép trong lúc đang mở phiên |
| | `permission_changed` | Quyền của tài khoản thay đổi |
| | `account_revoked` | Tài khoản bị thu hồi theo `AC-038` |
| `data_subject_request_type` | `access` | Yêu cầu xem dữ liệu |
| | `export` | Yêu cầu cung cấp bản sao |
| | `correction` | Yêu cầu sửa |
| | `deletion` | Yêu cầu xoá, thời hạn theo khoản 5 Điều 16 Nghị định 13/2023/NĐ-CP |
| | `restriction` | Yêu cầu hạn chế xử lý, thời hạn theo khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP |
| | `objection` | Phản đối việc xử lý |
| | `consent_withdrawal` | Rút lại đồng ý |
| `data_subject_request_status` | `submitted` | Đã gửi, chưa phân công |
| | `assigned` | Đã phân công cán bộ xử lý |
| | `processing` | Đang xử lý |
| | `answered` | Đã trả lời |
| | `refused` | Đã từ chối kèm căn cứ pháp lý. Từ chối cũng là trả lời |
| | `overdue` | Quá 72 giờ chưa trả lời. Đặt trạng thái này **không** làm đổi `due_at` và **không** đóng yêu cầu |
| `data_subject_request_due_basis` | `khoan_5_dieu_16_nd_13_2023` | Khoản 5 Điều 16 Nghị định 13/2023/NĐ-CP, yêu cầu xoá dữ liệu |
| | `khoan_6_dieu_9_nd_13_2023` | Khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP, yêu cầu hạn chế xử lý |
| `data_subject_request_action_code` | `received` | Tiếp nhận |
| | `assigned` | Phân công |
| | `reassigned` | Chuyển cán bộ khác |
| | `personal_data_viewed` | Cán bộ xem dữ liệu cá nhân của chủ thể, ghi ở mức bản ghi |
| | `copy_generated` | Sinh bản sao dữ liệu cho chủ thể |
| | `answered` | Trả lời |
| | `refused` | Từ chối kèm căn cứ |
| | `reminder_sent` | Đã nhắc trước hạn |
| | `overdue_flagged` | Đã gắn cờ quá hạn |
| `personal_data_category` | `basic` | Dữ liệu cá nhân cơ bản |
| | `sensitive` | Dữ liệu cá nhân nhạy cảm theo Nghị định 13/2023/NĐ-CP |
| `personal_data_processing_basis` | `consent` | Theo sự đồng ý của chủ thể dữ liệu. Chỉ nhóm này rút lại đồng ý được |
| | `legal_obligation` | Theo nghĩa vụ pháp lý |
| | `public_task` | Theo nhiệm vụ của cơ quan nhà nước |
| | `contract_performance` | Để thực hiện hợp đồng hoặc văn bản uỷ quyền |
| | `vital_interest` | Để bảo vệ tính mạng, sức khoẻ |
| `personal_data_storage_form` | `plain` | Lưu dạng rõ |
| | `encrypted` | Mã hoá ở tầng ứng dụng theo quy ước ba cột ở mục 2.6 |
| | `not_stored` | Hệ thống cố ý không lưu |
| `retention_start_event` | `case_completed` | Tính từ ngày hoàn tất hồ sơ |
| | `decision_issued` | Tính từ ngày ban hành quyết định |
| | `fiscal_year_end` | Tính từ ngày kết thúc năm |
| | `record_created` | Tính từ ngày tạo bản ghi |
| `retention_expiry_action` | `archive` | Chuyển sang lưu trữ |
| | `review` | Đưa vào danh sách chờ xét |
| | `destroy` | Tiêu huỷ, chỉ sau khi có người xác nhận |
| `retention_due_status` | `due` | Đã đến hạn, chờ xét |
| | `confirmed` | Đã xác nhận tiêu huỷ, có số văn bản quyết định |
| | `destroyed` | Đã tiêu huỷ |
| | `on_hold` | Giữ lại vì lý do pháp lý |
| `document_template_kind` | `administrative_form` | Biểu mẫu hành chính |
| | `notification_template` | Mẫu thông báo gửi công dân |
| `publishable_content_status` | `draft` | Bản nháp, tối đa một bản nháp đang mở cho mỗi đầu mục |
| | `published` | Đã phát hành |
| | `withdrawn` | Đã thu hồi. Không xoá bản ghi |
| `news_category` | `policy` | Chính sách, văn bản mới |
| | `guide` | Hướng dẫn sử dụng và hướng dẫn thủ tục |
| | `announcement` | Thông báo chính thức |
| | `price_notice` | Thông báo về bảng giá đất |
| `content_kind` | `news_article` | Tin tức |
| | `document_template` | Biểu mẫu hoặc mẫu thông báo |
| `content_publication_action` | `draft_created` | Tạo bản nháp |
| | `draft_updated` | Sửa bản nháp |
| | `published` | Phát hành. Ghi cả người soạn và người phát hành, hai người buộc khác nhau |
| | `withdrawn` | Thu hồi, bắt buộc nêu lý do |
| `report_frequency` | `monthly` | Hằng tháng |
| | `quarterly` | Hằng quý |
| | `semiannual` | Sáu tháng |
| | `annual` | Hằng năm |
| `periodic_report_status` | `not_started` | Chưa lập |
| | `preparing` | Đang lập số liệu |
| | `finalized` | Đã chốt và ký phát hành. Không sửa được |
| | `overdue` | Quá hạn nộp. Hệ thống không tự chốt kỳ hộ |
| | `adjusted` | Bản điều chỉnh một kỳ đã chốt |
| `data_quality_value_type` | `integer` | Số nguyên |
| | `decimal` | Số thập phân |
| | `percent` | Phần trăm |
| `data_quality_severity` | `low` | Ảnh hưởng thấp |
| | `medium` | Ảnh hưởng trung bình |
| | `high` | Ảnh hưởng cao, thường kèm tạm khoá giao dịch thửa đất |
| `integration_call_direction` | `outbound` | Sàn gọi ra hệ thống ngoài |
| | `inbound` | Hệ thống ngoài gọi vào qua webhook |
| `integration_payload_capture` | `none` | **Mặc định.** Không lưu nội dung thông điệp |
| | `verbose_window` | Lần gọi nằm trong một cửa sổ gỡ lỗi đã được phê duyệt |

---

## 12. Chiến lược chỉ mục

Chỉ liệt kê chỉ mục có lý do cụ thể. Chỉ mục trên khoá chính và khoá duy nhất do PostgreSQL tạo sẵn, không liệt kê lại.

| Bảng | Chỉ mục | Loại | Phục vụ truy vấn |
|---|---|---|---|
| `admin_unit` | `(status, level)` | B-tree | Danh sách 103 phường, xã đang hiệu lực cho bộ lọc. |
| `admin_unit` | `(previous_code)` | B-tree | Tra ngược đơn vị tiền nhiệm. |
| `admin_unit` | `USING GIST (boundary)` | GiST | Lớp ranh giới phường, xã trên bản đồ. |
| `admin_unit_mapping` | `(old_unit_code)`, `(new_unit_code)` | B-tree | Chuyển đổi địa chỉ hai chiều. |
| `land_parcel` | `(admin_unit_code, land_type_code, trade_status)` | B-tree | Lọc thửa theo địa bàn và loại đất ở màn hình Quản lý thửa đất. |
| `land_parcel` | `(sync_status) WHERE sync_status <> 'matched'` | B-tree một phần | Danh sách thửa lệch dữ liệu. |
| `land_parcel` | `(address_resolution_status) WHERE address_resolution_status <> 'confirmed'` | B-tree một phần | Hàng chờ đối chiếu địa chỉ sau sắp xếp đơn vị hành chính. |
| `land_parcel` | `(parcel_code)` | B-tree (unique) | Tra theo mã thửa. |
| `parcel_geometry` | `USING GIST (geom)` | GiST | Truy vấn thửa trong khung nhìn, sinh tile, giao với lớp quy hoạch. |
| `parcel_geometry` | `USING GIST (centroid)` | GiST | Pin giá và gom cụm trên bản đồ. |
| `certificate` | `(parcel_id, status)` | B-tree | Giấy chứng nhận hiện hành của thửa. |
| `certificate` | `(certificate_no)` | B-tree | Tra theo số Giấy chứng nhận. |
| `parcel_owner` | `(national_id_hash) WHERE valid_to IS NULL` | B-tree một phần | Màn hình Thửa đất của tôi: tìm thửa công dân đang đứng tên. |
| `parcel_owner` | `(citizen_id) WHERE valid_to IS NULL` | B-tree một phần | Như trên, khi đã liên kết tài khoản. |
| `parcel_restriction` | `(parcel_id, status) WHERE status = 'active'` | B-tree một phần | Kiểm điều kiện 3 và 4 Điều 55, tra ngăn chặn đang hiệu lực. |
| `parcel_restriction` | `(effective_to) WHERE status IN ('active','expiring')` | B-tree một phần | Danh sách sắp hết hiệu lực trong 30 ngày. |
| `parcel_restriction` | `(restriction_type, issuing_authority)` | B-tree | Bộ lọc theo loại và cơ quan ban hành. |
| `citizen` | `(national_id_hash)` | B-tree (unique) | Đăng nhập và khớp chủ sử dụng. |
| `citizen` | `(vneid_subject_id)` | B-tree (unique) | Luồng đăng nhập VNeID. |
| `officer` | `(registry_branch_id, account_status)` | B-tree | Danh sách cán bộ theo đơn vị. |
| `officer_data_scope` | `(officer_id) WHERE valid_to IS NULL` | B-tree một phần | Dựng bộ lọc phạm vi dữ liệu ở mỗi yêu cầu. |
| `transaction_case` | `(state, current_step_due_at)` | B-tree | Hàng chờ xử lý và phát hiện quá hạn. |
| `transaction_case` | `(admin_unit_code, state)` | B-tree | Danh sách hồ sơ theo địa bàn, kết hợp phạm vi dữ liệu. |
| `transaction_case` | `(registry_branch_id, state)` | B-tree | Khối lượng công việc theo chi nhánh. |
| `transaction_case` | `(parcel_id, created_at DESC)` | B-tree | Lịch sử giao dịch của thửa, phát hiện sang tay nhanh. |
| `transaction_case` | `(created_by_citizen_id, created_at DESC)` | B-tree | Hồ sơ của tôi. |
| `transaction_case` | `(case_code)` | B-tree (unique) | Tra theo mã hồ sơ, dùng cả khi đối soát Kho bạc. |
| `transaction_case` | `(sla_breached, state) WHERE sla_breached = true` | B-tree một phần | Danh sách quá hạn thời hạn xử lý. |
| `transaction_case` | `(parcel_id) WHERE case_type IN ('transfer','gift','inheritance','mortgage') AND state NOT IN ('draft','completed','rejected','returned','cancelled')` | B-tree (unique, một phần) | Chặn hai hồ sơ mở thuộc nhóm hình thức loại trừ lẫn nhau trên cùng một thửa đất, xem mục 6.14. |
| `case_mortgage_detail` | `(mortgagee_party_id)` | B-tree | Tra hồ sơ theo tổ chức tín dụng. |
| `case_lease_detail` | `(lease_to)` | B-tree | Danh sách hợp đồng thuê sắp hết thời hạn. |
| `case_lease_detail` | `(lessee_party_id)` | B-tree | Tra hồ sơ theo bên thuê. |
| `case_party` | `(case_id, role)` | B-tree | Lấy các bên của hồ sơ. |
| `case_party` | `(national_id_hash, role, created_at DESC)` | B-tree | Đếm số thửa một cá nhân nhận chuyển nhượng trong 12 tháng (cờ `land_accumulation`). |
| `case_document` | `(case_id, document_type_code, version_no DESC)` | B-tree | Lấy phiên bản mới nhất của từng loại giấy tờ. |
| `case_state_history` | `(case_id, occurred_at DESC)` | B-tree | Nhật ký xử lý hồ sơ. |
| `case_state_history` | `(actor_officer_id, occurred_at DESC)` | B-tree | Truy vết quyết định theo cán bộ. |
| `case_assignment` | `(officer_id) WHERE released_at IS NULL` | B-tree một phần | Đếm số hồ sơ cán bộ đang giữ, phục vụ cân đối tải. |
| `verification_check` | `(case_id, condition_code)` | B-tree | Hiển thị bảng 4 điều kiện. |
| `supplement_request` | `(due_at) WHERE status = 'open'` | B-tree một phần | Job phát hiện quá hạn 15 ngày. |
| `case_risk_flag` | `(status, flag_code) WHERE status = 'open'` | B-tree một phần | Bộ lọc `Giá bất thường`, `Có tranh chấp` trên danh sách hồ sơ. |
| `listing` | `(status, admin_unit_code, land_type_code) WHERE deleted_at IS NULL` | B-tree một phần | Tra cứu tin rao bán công khai. |
| `listing` | `(status, price_vnd) WHERE deleted_at IS NULL AND status = 'published'` | B-tree một phần | Lọc và sắp xếp theo giá. |
| `listing` | `(published_at DESC) WHERE deleted_at IS NULL` | B-tree một phần | Sắp xếp mới nhất. |
| `listing_view` | `(listing_id, viewed_at DESC)` | B-tree trên từng phân vùng | Gom lượt xem. |
| `fee_item` | `(case_id, status)` | B-tree | Kiểm nghĩa vụ tài chính của cả hai bên. |
| `fee_item` | `(status, due_at) WHERE status = 'unpaid'` | B-tree một phần | Nhắc hạn nộp. |
| `payment_order` | `(case_id, status)` | B-tree | Đơn nộp của hồ sơ. |
| `payment_order` | `(idempotency_key)` | B-tree (unique) | Chống tạo trùng. |
| `payment_transaction` | `(provider_txn_ref)` | B-tree (unique, một phần khi không rỗng) | Chống xử lý webhook trùng. |
| `payment_transaction` | `(status, initiated_at DESC)` | B-tree | Hàng chờ đối soát. |
| `escrow_deposit` | `(status, hold_until) WHERE status = 'holding'` | B-tree một phần | Phát hiện quá hạn giữ 30 ngày. |
| `escrow_movement` | `(escrow_deposit_id, occurred_at)` | B-tree | Lịch sử biến động. |
| `treasury_reconciliation` | `(status, reconciled_at DESC) WHERE status <> 'matched'` | B-tree một phần | Danh sách lệch cần xử lý. |
| `complaint` | `(status, due_at) WHERE status IN ('submitted','processing')` | B-tree một phần | Phát hiện sắp quá hạn trả lời. |
| `complaint` | `(reporter_citizen_id, created_at DESC)` | B-tree | Văn bản công dân đã gửi. |
| `audit_log` | `(occurred_at DESC)` trên từng phân vùng | B-tree | Nhật ký theo thời gian. |
| `audit_log` | `(actor_officer_id, occurred_at DESC)` | B-tree | Truy vết theo người dùng. |
| `audit_log` | `(category, action_code, occurred_at DESC)` | B-tree | Bộ lọc theo hành động. |
| `audit_log` | `(target_type, target_id, occurred_at DESC)` | B-tree | Lịch sử một đối tượng. |
| `audit_log` | `(occurred_at) WHERE anchor_id IS NULL` | B-tree một phần | Hàng chờ ghi mốc của riêng nhánh `immediate`. Hàng chờ của nhánh `batch` lấy từ `transaction_hash_chain` đối chiếu với `anchor_record_link`. |
| `audit_log` | `USING GIN (details)` | GIN | Tìm trong chi tiết sự kiện. |
| `blockchain_anchor` | `(status, created_at) WHERE status <> 'confirmed'` | B-tree một phần | Hàng chờ ghi mốc chưa xác nhận. |
| `blockchain_anchor` | `(anchor_group_id, network)` | B-tree (unique) | Một lô logic nhiều nhất một bản ghi mỗi lớp. |
| `blockchain_anchor` | `(anchor_group_id) WHERE anchor_role = 'primary'` | B-tree (unique, một phần) | Mỗi lô đúng một lớp primary. |
| `blockchain_anchor` | `(network, tx_hash) WHERE tx_hash IS NOT NULL` | B-tree (unique, một phần) | Mã giao dịch duy nhất trong phạm vi một lớp. |
| `blockchain_anchor` | `(cross_check_status, created_at) WHERE cross_check_status IN ('pending','mismatched')` | B-tree một phần | Hàng chờ đối chiếu ghi kép ở giai đoạn 2a. |
| `transaction_hash_chain` | `(record_type, record_id)` | B-tree | Tìm bản ghi trên chuỗi băm. |
| `transaction_hash_chain` | `(occurred_at DESC)` | B-tree | Chuỗi theo thời gian quyết định. |
| `transaction_hash_chain` | `(seq DESC)` | B-tree | Lấy bản ghi cuối chuỗi khi nối chuỗi và khi cron kiểm toàn vẹn. |
| `transaction_hash_chain` | `(prev_chain_hash)` | B-tree (unique) | Chặn chuỗi phân nhánh. |
| `anchor_record_link` | `(record_type, record_id)` | B-tree | Giải mã xác minh: bản ghi này ghi mốc ở lô nào. |
| `anchor_record_link` | `(anchor_id)` | B-tree | Danh sách bản ghi trong một lô. |
| `verification_code` | `(code)` | B-tree (unique) | Tra cứu mã xác minh công khai, khớp đúng toàn bộ (task T2.C10). |
| `verification_code` | `(record_type, record_id)` | B-tree (unique) | Mã của một bản ghi, cho `RecordAnchorStatus.verification_code`. |
| `sync_error_queue` | `(status, endpoint_code, error_code) WHERE status = 'open'` | B-tree một phần | Hàng đợi lỗi trên màn hình Tích hợp hệ thống. |
| `sync_error_queue` | `(endpoint_code, error_code, COALESCE(parcel_id), COALESCE(payment_transaction_id), COALESCE(ilis_parcel_id), resolved_at DESC) WHERE status IN ('resolved','ignored')` | B-tree một phần | Tra quyết định đóng gần nhất của cùng đối tượng khi lệch tái phát (mục 10.5, task T2.C7). |
| `outbox_event`, `integration_outbox_event` | `(created_at) WHERE published_at IS NULL` | B-tree một phần | Job outbox quét sự kiện chưa phát. |
| `audit_log` | `UNIQUE (source_event_id, occurred_at)` | B-tree duy nhất | Khử trùng khi Kafka giao lại cùng sự kiện `audit.entry_recorded`. |
| `notification` | `(recipient_citizen_id, created_at DESC) WHERE deleted_at IS NULL` | B-tree một phần | Hộp thông báo của công dân. |
| `notification` | `(dedup_key)` | B-tree (unique) | Chống gửi trùng. |
| `officer` | `(identity_source, external_id) WHERE external_id IS NOT NULL` | B-tree (unique, một phần) | Khớp tài khoản với nguồn danh tính ngoài theo `AC-063`. |
| `officer` | `(account_valid_to) WHERE account_status = 'active' AND account_valid_to IS NOT NULL` | B-tree một phần | Báo cáo tài khoản sắp hết hiệu lực theo `AC-070`. |
| `officer_second_factor` | `(officer_id, method) WHERE status = 'active'` | B-tree (unique, một phần) | Một phương án hoạt động cho mỗi loại. |
| `officer_session` | `(officer_id, last_seen_at DESC) WHERE ended_at IS NULL` | B-tree một phần | Danh sách phiên đang mở của một tài khoản. |
| `officer_session` | `(expires_at) WHERE ended_at IS NULL` | B-tree một phần | Tác vụ dọn phiên hết hạn. |
| `officer_session` | `(officer_id) WHERE needs_review = true` | B-tree một phần | Phiên cần xem xét theo `AC-036`. |
| `admin_ip_allowlist` | `(cidr_range) WHERE is_active = true` | B-tree (unique, một phần) | Chặn khai trùng dải đang hiệu lực. |
| `data_subject_request` | `(due_at) WHERE status NOT IN ('answered','refused')` | B-tree một phần | Hàng chờ theo hạn 72 giờ và báo cáo vi phạm thời hạn. |
| `data_subject_request` | `(citizen_id, received_at DESC)` | B-tree | Yêu cầu của chính mình ở cổng công dân. |
| `data_subject_request_action` | `(request_id, occurred_at)` | B-tree | Dòng thời gian xử lý một yêu cầu. |
| `retention_due_item` | `(retention_expired_at, admin_unit_code) WHERE status = 'due'` | B-tree một phần | Danh sách tài liệu đến hạn, nhóm theo đơn vị. |
| `retention_due_item` | `(target_type, target_id, policy_code)` | B-tree (unique) | Chống sinh hai mục đến hạn cho cùng đối tượng. |
| `document_template_version` | `(template_code) WHERE status = 'draft'` | B-tree (unique, một phần) | Mỗi biểu mẫu tối đa một bản nháp đang mở (`QT-TP6`). |
| `news_article_version` | `(article_id) WHERE status = 'draft'` | B-tree (unique, một phần) | Mỗi tin tối đa một bản nháp đang mở. |
| `news_article` | `(category, published_at DESC) WHERE status = 'published'` | B-tree một phần | Chuyên trang tin tức, có cache CDN 300 giây. |
| `content_publication_log` | `(content_kind, content_ref, acted_at DESC)` | B-tree | Lịch sử phát hành một tin hoặc một biểu mẫu. |
| `periodic_report` | `(due_at) WHERE status IN ('not_started','preparing','overdue')` | B-tree một phần | Cảnh báo quá hạn nộp. |
| `integration_call_log` | `(occurred_at DESC)` trên từng phân vùng | B-tree | Nhật ký theo thời gian. |
| `integration_call_log` | `(endpoint_code, result_code, occurred_at DESC)` | B-tree | Bộ lọc theo đầu nối và mã kết quả. |
| `integration_call_log` | `(trace_id)` | B-tree | Lần ra hồ sơ liên quan bằng mã tương quan. |
| `integration_call_log` | `(payload_expires_at) WHERE payload_ref IS NOT NULL` | B-tree một phần | Tác vụ xoá nội dung đã ghi sau 7 ngày. |

### 12.1 Chỉ mục văn bản cho tra cứu

Tra cứu tin rao bán và thửa đất theo địa chỉ dùng `pg_trgm` trên `listing.address_display` và `land_parcel.address_text`:

```sql
CREATE INDEX idx_listing_address_trgm ON listing USING GIN (address_display gin_trgm_ops);
CREATE INDEX idx_parcel_address_trgm  ON land_parcel USING GIN (address_text gin_trgm_ops);
```

Không dùng `to_tsvector` tiếng Việt vì PostgreSQL không có bộ phân tích hình thái tiếng Việt sẵn; `pg_trgm` cho kết quả đủ tốt với địa chỉ và tên đường, và chịu được lỗi dấu.

---

## 13. Chiến lược phân vùng

| Bảng | Khoá phân vùng | Chu kỳ | Số phân vùng giữ lại | Lý do |
|---|---|---|---|---|
| `audit_log` | `RANGE (occurred_at)` | Theo tháng | `[CẦN CHỐT]` theo quy định lưu trữ; tạm giữ toàn bộ, không gỡ | Bảng tăng nhanh nhất (hàng nghìn bản ghi mỗi ngày). Phân vùng theo tháng cho phép truy vấn khoảng thời gian chỉ quét một vài phân vùng, và cho phép chuyển phân vùng cũ sang bảng không gian lưu trữ chậm hơn. |
| `listing_view` | `RANGE (viewed_at)` | Theo tháng | 24 tháng | Dữ liệu hành vi, giá trị giảm nhanh theo thời gian. Gỡ phân vùng cũ bằng `DETACH` rồi `DROP`. |
| `integration_call_log` | `RANGE (occurred_at)` | Theo tháng | 90 ngày, theo [phi chức năng](10-phi-chuc-nang.md) mục 10.5 | Bảng tăng nhanh thứ hai sau `audit_log`: mỗi lần gọi ra tám hệ thống ngoài sinh một dòng. Phân vùng theo tháng cho phép gỡ dữ liệu quá hạn bằng `DETACH` rồi `DROP` thay vì `DELETE` hàng loạt, và cho phép truy vấn khoảng thời gian chỉ quét một vài phân vùng. Số liệu tổng hợp theo ngày giữ 24 tháng trong ClickHouse. |
| `notification` | `RANGE (created_at)` | Theo tháng | 36 tháng | Khối lượng lớn, truy vấn hầu như chỉ theo khoảng gần. |

Bốn bảng trên được tạo phân vùng trước 3 tháng bởi job `partition_maintenance` chạy hằng ngày, để không bao giờ có lần chèn nào thất bại vì thiếu phân vùng.

Cách làm từ task T2.C2 (**đề xuất của tài liệu**; `common/migrations/V005__monthly_partitions.sql`):

- Mỗi bảng có phân vùng `DEFAULT` (`<bảng>_default`): dòng ngoài mọi phân vùng tháng vẫn ghi được. Với `audit_log` đây là điều kiện của ràng buộc 6 (mất ghi là mất nhật ký kiểm toán).
- Hàm `common.create_monthly_partition(bảng, tháng)` và `common.ensure_monthly_partitions(bảng, số tháng tới)` (`SECURITY DEFINER`, chủ `gddd_owner`, không cấp cho tài khoản ứng dụng nào) tạo `<bảng>_<yyyy>m<mm>` với ranh giới tháng theo giờ `+07`. Mỗi schema có hàm bọc cấp cho đúng tài khoản sở hữu bảng: `blockchain.ensure_audit_log_partitions` (`svc_blockchain`), `notification.ensure_notification_partitions` (`svc_notification`), `land_parcel.ensure_integration_call_log_partitions` (`svc_integration_gateway`), `"transaction".ensure_listing_view_partitions` (`svc_transaction`). Job `partition_maintenance` là tác vụ định kỳ của chính service sở hữu bảng, mặc định tạo trước 3 tháng.
- Khi `DEFAULT` đã có dòng thuộc tháng cần tạo, PostgreSQL từ chối tạo phân vùng đó; hàm báo lỗi rõ và **không tự chuyển dòng**. Xử lý theo [phi chức năng](10-phi-chuc-nang.md) mục "Phân vùng theo tháng".
- Không dùng `pg_partman`: bảng 13.3 của [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) không có, ảnh `postgis/postgis:16-3.4` không cài sẵn.

`transaction_hash_chain` và `anchor_record_link` **không phân vùng**, và đây là quyết định có ý thức, không phải bỏ sót. `transaction_hash_chain` là một chuỗi liên tục: nối chuỗi phải đọc bản ghi cuối và `UNIQUE (prev_chain_hash)` phải kiểm trên toàn bảng, nên cắt bảng thành nhiều phân vùng làm hai việc đó đắt hơn mà không giải quyết được gì. Khối lượng cũng nhỏ hơn `audit_log` nhiều bậc, vì bảng này chỉ ghi các hành vi thuộc danh sách bắt buộc ghi mốc, không ghi mọi hành vi. Nếu về sau phải phân vùng thì khoá phân vùng là `RANGE (seq)`, không phải theo thời gian, để một phân vùng không bao giờ chứa hai đoạn chuỗi rời nhau.

Các bảng lớn khác (`land_parcel` với hàng triệu bản ghi, `transaction_case`) **không phân vùng** ở giai đoạn 1: truy vấn của chúng hầu hết lọc theo `admin_unit_code` hoặc `state` và đã có chỉ mục phù hợp; phân vùng theo địa bàn sẽ làm phức tạp việc sắp xếp lại đơn vị hành chính về sau. Nếu `land_parcel` vượt mức mà chỉ mục không còn đủ, phương án tiếp theo là phân vùng `LIST (admin_unit_code)` theo nhóm chi nhánh, ghi thành ADR mới.

---

## 14. Dữ liệu cho báo cáo

### 14.1 Cách nạp

CDC qua Debezium đọc WAL của PostgreSQL, publish sự kiện lên Kafka, nạp vào Data Lake (Hadoop hoặc MinIO), rồi ETL bằng Spark hoặc dbt sang ClickHouse. `reporting-service` sở hữu bước ETL. Không dùng RabbitMQ cho luồng này: RabbitMQ dành cho hàng đợi tác vụ. Chi tiết quyết định ở `ADR-004` và `ADR-006`.

Định dạng sự kiện CDC (ghi ở task T4.C2 phần D theo hiện thực T4.1): Debezium hiện dùng **JSON** (`JsonConverter`, không cần Schema Registry); Avro kèm Schema Registry là phương án của [tích hợp](05-tich-hop.md) mục 5.15, `[CẦN CHỐT]` ở đó. Đổi định dạng là việc cấu hình của `infra/etl/`, không đổi lược đồ.

Bảng nguồn được bật `REPLICA IDENTITY FULL` để CDC có giá trị cũ: `transaction_case`, `case_state_history`, `fee_item`, `payment_transaction`, `escrow_deposit`, `escrow_movement`, `listing`, `verification_check`, `case_risk_flag`, `parcel_restriction`.

### 14.2 Bảng trong ClickHouse

| Bảng ClickHouse | Nguồn | Engine | Khoá sắp xếp | Phân vùng | Phục vụ |
|---|---|---|---|---|---|
| `fact_transaction_case` | `transaction_case` join `land_parcel`, `admin_unit` | `ReplacingMergeTree(updated_at)` | `(admin_unit_code, case_type, submitted_at, case_id)` | `toYYYYMM(submitted_at)` | Tổng giao dịch theo kỳ, theo địa bàn, theo loại giao dịch; xu hướng 12 tháng; thống kê theo địa bàn trước sắp xếp qua cột `legacy_province_code`. |
| `fact_case_state_transition` | `case_state_history` | `MergeTree` | `(case_id, occurred_at)` | `toYYYYMM(occurred_at)` | Thời gian xử lý trung bình theo bước; so định mức với thực tế. |
| `fact_verification_result` | `verification_check` | `ReplacingMergeTree(updated_at)` | `(condition_code, result, checked_at)` | `toYYYYMM(checked_at)` | Tỷ lệ hồ sơ đạt điều kiện Điều 55; số hồ sơ bị từ chối theo điều kiện. |
| `fact_revenue` | `fee_item` join `payment_transaction` | `ReplacingMergeTree(updated_at)` | `(fee_type, admin_unit_code, settled_at)` | `toYYYYMM(settled_at)` | Thu ngân sách theo khoản, theo tháng, theo địa bàn. |
| `fact_escrow` | `escrow_deposit`, `escrow_movement` | `ReplacingMergeTree(updated_at)` | `(status, deposited_at, escrow_id)` | `toYYYYMM(deposited_at)` | Tiền đặt cọc đang giữ, đã giải ngân, đã hoàn trả. |
| `fact_published_price` | `transaction_case` lọc `allow_price_publication = true AND state = 'completed'` | `ReplacingMergeTree(updated_at)` | `(admin_unit_code, land_type_code, completed_at)` | `toYYYYMM(completed_at)` | Giá giao dịch thực tế đã công bố: thấp nhất, trung vị, cao nhất theo phường xã và loại đất; trung vị theo tháng. **Không chứa thông tin cá nhân.** |
| `fact_sync_error` | `land_parcel.sync_error_queue` join `shared.land_parcel` (qua CDC, danh sách cột không có dữ liệu cá nhân; `common` V007) | `ReplacingMergeTree(updated_at)` | `(issue_code, detected_at, sync_error_id)` | `toYYYYMM(detected_at)` | Danh sách, chi tiết và tổng hợp bản ghi lệch cho `GET /api/v1/admin/data-quality/issues`, `/issues/{id}`, `/summary` ([API](04-api.md) `QT-DQ7`). Đề xuất của tài liệu; cột: `sync_error_id UUID`, `issue_code LowCardinality(String)`, `admin_unit_code Nullable(String)`, `parcel_code Nullable(String)`, `status LowCardinality(String)`, `occurrence_count UInt32`, `detected_at DateTime64(6, 'UTC')`, `last_seen_at DateTime64(6, 'UTC')`, `locked_parcel UInt8`, `updated_at DateTime64(6, 'UTC')`. Không có `platform_value`, `external_value`, ghi chú xử lý hay dữ liệu định danh. |
| `fact_officer_workload` | `case_assignment`, `transaction_case` | `ReplacingMergeTree(updated_at)` | `(officer_id, snapshot_date)` | `toYYYYMM(snapshot_date)` | Khối lượng công việc theo cán bộ: đang xử lý, quá hạn, thời gian trung bình. |
| `dim_admin_unit` | `admin_unit`, `admin_unit_mapping`, `registry_branch_coverage` | `ReplacingMergeTree(updated_at)` | `(code)` | — | Bảng chiều: 103 phường xã, 28 khu vực đăng ký, ba địa bàn trước sắp xếp. |
| `dim_land_type` | `land_type` | `ReplacingMergeTree(updated_at)` | `(code)` | — | Bảng chiều loại đất. |
| `agg_dashboard_daily` | Gom từ các bảng `fact_*` | `SummingMergeTree` | `(snapshot_date, admin_unit_code)` | `toYYYYMM(snapshot_date)` | Màn hình Tổng quan: khối lượng, thời hạn, cảnh báo theo đơn vị. Nạp bằng materialized view trong ClickHouse. |
| `agg_digitization_by_unit` | `land_parcel` (`is_digitized`) | `SummingMergeTree` | `(admin_unit_code)` | — | Số thửa đã số hoá theo phường, xã cho `GET /api/v1/digitization-coverage` và khối số hoá của màn hình Tổng quan. Mẫu số chưa có nguồn (D-07, `CC-39`). Thêm vào bảng này ở task T4.C2 phần D (đề xuất của tài liệu, ghi lại `infra/etl/dbt` của task T4.1). |
| `etl_run` | Ghi bởi bước ETL sau mỗi lần dựng thành công | `MergeTree` | `(aggregated_at)` | — | Mốc tổng hợp: `aggregated_at` của lần chạy thành công gần nhất là `meta.aggregated_at` (`QT-RP2`); bảng rỗng nghĩa là kho chưa có số liệu, `reporting-service` trả `502 INTEGRATION_UNAVAILABLE` thay vì số 0 ([API](04-api.md) `QT-RP6`). Thêm ở task T4.C2 phần D (đề xuất). |

Hiện trạng sau task T4.1 (ghi ở task T4.C2 phần D): `fact_officer_workload` và `agg_dashboard_daily` **chưa dựng**; màn hình Tổng quan đọc thẳng các bảng `fact_*` và `agg_digitization_by_unit`. Bảng kho cho bản ghi lệch dữ liệu (nguồn `land_parcel.sync_error_queue` qua CDC với danh sách cột không có dữ liệu cá nhân, `common` V007; [API](04-api.md) `QT-DQ7`) là `fact_sync_error` (đề xuất của tài liệu), khoá sắp xếp `(issue_code, detected_at, sync_error_id)`, phân vùng `toYYYYMM(detected_at)`; cột theo bảng trên. Tên chi nhánh cho báo cáo theo chi nhánh lấy từ `identity.registry_branch` (vào publication CDC ở `common` V007), ghép vào `dim_admin_unit`.

### 14.3 Nguyên tắc với dữ liệu cá nhân trong ClickHouse

- **Không** đẩy sang ClickHouse: `citizen.national_id_enc`, `national_id_hash`, `phone_*`, `email_*`, `case_party.national_id_*`, `parcel_owner.national_id_*`, nội dung `case_document`, nội dung `complaint`.
- Bảng `fact_*` chỉ chứa khoá đại diện (`citizen_id` dạng uuid) khi thật cần cho chỉ số như `land_accumulation`, và chỉ cán bộ có `officer_data_scope.allow_personal_data = true` được truy vấn qua `reporting-service`.
- `fact_published_price` tuyệt đối không có khoá người; chỉ có địa bàn, loại đất, diện tích, đơn giá, thời điểm. Đây là nguồn cho dữ liệu mở (tệp CSV tải về từ màn hình Tra cứu giá đất).
- Không truy vấn ClickHouse trực tiếp từ trình duyệt; mọi truy vấn đi qua cổng API nội bộ (`api-gateway-internal`) tới `reporting-service`, nơi áp bộ lọc phạm vi dữ liệu và ghi `audit_log` mã `report.query`.

### 14.4 Báo cáo không lấy từ ClickHouse

Báo cáo chi tiết theo từng hồ sơ (ví dụ danh sách hồ sơ quá hạn kèm cán bộ phụ trách, danh sách văn bản ngăn chặn sắp hết hiệu lực) đọc trực tiếp từ read replica PostgreSQL, vì cần dữ liệu tức thời và khối lượng nhỏ. Chỉ các báo cáo tổng hợp theo kỳ dùng ClickHouse.

---

## 15. Dữ liệu theo tỉnh khi nhân bản

Khả năng nhân bản sang tỉnh khác là yêu cầu hợp đồng. Lược đồ này **không chứa giả định cứng nào về Cần Thơ**: không có ràng buộc nào khoá số đơn vị hành chính, số chi nhánh đăng ký hay tiền tố mã hồ sơ. Những thứ đặc thù địa phương đều là dữ liệu.

Kiến trúc giữ **một bản triển khai cho một tỉnh**: một cơ sở dữ liệu phục vụ một tỉnh, không trộn nhiều tỉnh trong một cơ sở dữ liệu, vì dữ liệu đất đai thuộc thẩm quyền từng tỉnh. Mô hình dữ liệu vì vậy **không có** cột `province_id` hay `tenant_id` trên các bảng nghiệp vụ, và không cần cơ chế tách dữ liệu theo tỉnh ở tầng truy vấn. Nhân bản là dựng một bản triển khai mới rồi nạp bộ dữ liệu của tỉnh đó.

Bảng dưới đây là **danh mục phải nạp khi dựng một bản triển khai mới**. Thiếu bất kỳ dòng nào thì hệ thống không chạy đúng, nên đây cũng là danh mục kiểm trong tiêu chí nghiệm thu khả năng nhân bản ở [kế hoạch](11-ke-hoach.md).

| Bảng hoặc khoá cấu hình | Nội dung theo tỉnh | Hệ quả nếu dùng dữ liệu của tỉnh khác |
|---|---|---|
| `admin_unit` | Toàn bộ đơn vị hành chính hiện hành và các phiên bản lịch sử của tỉnh. Cần Thơ: 103 đơn vị cấp xã (31 phường, 72 xã) hiệu lực 01/7/2025 | Mọi hồ sơ, thửa đất, phạm vi dữ liệu của cán bộ đều gắn `admin_unit_code`; sai danh mục là sai toàn hệ thống |
| `admin_unit.short_code` | Mã viết tắt 2 chữ cái của từng đơn vị, dùng trong mã hồ sơ | Mã hồ sơ sinh sai hoặc trùng |
| `admin_unit.legacy_province_code` | Mã các địa bàn trước sắp xếp, dùng cho báo cáo so sánh. Cần Thơ: `92`, `93`, `94` | Báo cáo theo địa bàn trước sắp xếp không đúng |
| `admin_unit_mapping` | Bản đồ chuyển đổi địa chỉ cũ sang đơn vị hiện hành của tỉnh | Không tra được địa chỉ trên Giấy chứng nhận cấp trước kỳ sắp xếp |
| `registry_branch` | Danh sách chi nhánh Văn phòng Đăng ký đất đai của tỉnh. Cần Thơ: 28 chi nhánh khu vực I–XXVIII. **Số lượng là dữ liệu, không phải ràng buộc** | Không phân công được hồ sơ |
| `registry_branch_coverage` | Phường, xã nào thuộc chi nhánh nào | Phân công hồ sơ sai địa bàn |
| `land_price_zone` | Vùng giá trị của tỉnh. Cần Thơ: 486 vùng | Không tính được giá tham chiếu nhà nước |
| `land_price_table` | Bảng giá đất từng kỳ do Hội đồng nhân dân tỉnh ban hành | Giá tham chiếu sai, cờ rủi ro khai giá thấp sai |
| `k_coefficient` | Hệ số K theo loại đất và theo địa bàn, do Ủy ban nhân dân tỉnh ban hành hằng năm. Cần Thơ: đất ở đô thị 1,15; đất nông nghiệp 1,00 | Như trên |
| `land_type` | Danh mục loại đất. Theo Luật Đất đai 2024 nên giống nhau giữa các tỉnh, nhưng `is_tradable` và thứ tự hiển thị có thể khác | Lọc tra cứu và điều kiện giao dịch sai |
| `document_type` | Thành phần hồ sơ của từng hình thức giao dịch theo danh mục thủ tục hành chính đã công bố của tỉnh | Chặn gửi hồ sơ sai, hoặc nhận hồ sơ thiếu giấy tờ |
| `reject_reason` | Mẫu lý do từ chối kèm căn cứ pháp lý. Phần theo luật giống nhau, phần theo quy định của tỉnh thì khác | Văn bản từ chối dẫn chiếu sai căn cứ |
| `transaction_type_compatibility` | Ma trận tương thích do Văn phòng Đăng ký đất đai của tỉnh duyệt | Trigger chặn mọi hồ sơ khi gặp cặp chưa nạp |
| `system_setting` khoá `province_code`, `province_name`, `case_code_province_prefix` | Tham số địa bàn | Mã hồ sơ, tiêu đề, biểu mẫu, tệp kết xuất mang tên tỉnh khác |
| `system_setting` khoá `working_calendar` | Ngày nghỉ lễ áp dụng | Thời hạn xử lý đếm sai |
| `system_setting` khoá `officer_ip_allowlist` | Dải IP mạng cơ quan của tỉnh | Cán bộ không đăng nhập được, hoặc mở quá rộng |
| `system_setting` nhóm `sla` và `control_threshold` | Thời hạn và ngưỡng nếu tỉnh quy định khác | Cảnh báo quá hạn và cờ rủi ro sai |
| `integration_endpoint` | Địa chỉ, cơ quan chủ quản và tham số của 8 đầu nối ở tỉnh đó | Đồng bộ sai hệ thống |
| `role`, `permission`, `role_permission` | Giống nhau giữa các tỉnh ở giai đoạn 1; chỉ dữ liệu `officer`, `officer_data_scope` và `officer_assigned_case_type` là theo tỉnh | — |
| `admin_ip_allowlist` | Dải IP mạng cơ quan của tỉnh, mỗi dòng cần hai người xác nhận | Cán bộ không đăng nhập được cổng quản trị, hoặc mở quá rộng |
| `system_setting` khoá `ledger_primary_network`, `ledger_secondary_network` | Pha sổ cái mà bản triển khai đó đang ở. Hai bản triển khai của hai tỉnh **có thể ở hai pha khác nhau**: một tỉnh đã cutover sang Besu, tỉnh kia còn ở chuỗi băm nội bộ | Mã xác minh trả về từ lớp không đúng, hoặc ghi mốc lên một mạng mà bản triển khai đó không có quyền ghi |
| `retention_policy` | Danh mục thời hạn lưu trữ theo quy định của ngành và của tỉnh | Không sinh được danh sách tài liệu đến hạn; hoặc tiêu huỷ theo thời hạn của tỉnh khác |
| `periodic_report_schedule` | Kỳ báo cáo, nơi nhận và thời hạn nộp của tỉnh | Báo cáo định kỳ nộp sai kỳ, sai nơi nhận |
| `data_quality_threshold` | Ngưỡng gắn cờ lệch dữ liệu nếu tỉnh quy định khác | Gắn cờ lệch sai, tạm khoá giao dịch thửa đất quá rộng hoặc quá hẹp |
| `personal_data_field_catalog` | Giống nhau giữa các tỉnh ở giai đoạn 1; nội dung mục đích xử lý phải khớp thông báo xử lý dữ liệu cá nhân của tỉnh | Thông báo xử lý dữ liệu cá nhân dẫn sai mục đích |

Những chỗ còn tên Cần Thơ trong migration ở `../db/` (và bản gộp `../specs/schema.sql`) đều nằm trong khối dữ liệu khởi tạo hoặc trong lời chú, không nằm trong định nghĩa bảng và ràng buộc. Khi dựng bản triển khai mới thì thay khối dữ liệu khởi tạo, không sửa phần định nghĩa.

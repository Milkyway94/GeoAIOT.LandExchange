# Kiểm thử lược đồ và ràng buộc nghiệp vụ

Từ task T0.3, nguồn chuẩn của lược đồ là các migration trong `db/`, mỗi service một schema
PostgreSQL (`db/README.md`). `specs/schema.sql` là bản gộp sinh từ `db/` bằng `db/gop-schema.sh`.
Từ task T0.7, `db/` cũng là nguồn chuẩn của mọi enum; `specs/schema.sql` không sửa tay.
Tài liệu này ghi cách chạy lại, số đối tượng đo được, và kết quả bốn mươi chín phép thử ràng buộc nghiệp vụ (T22–T27 thêm ở task T0.8; T28–T37 thêm ở task T1.C1, chạy dưới tài khoản ứng dụng; T38–T40 thêm ở task T1.C5; T41 thêm ở task T1.C8, phần (d) viết lại ở task T2.C1; T42 thêm ở task T2.C1; T43–T49 thêm ở task T2.C2).

<!-- ci:so-loi-ky-vong=220 -->

Số dòng `ERROR` kỳ vọng khi chạy `specs/kiem-thu-rang-buoc.sql` trên cơ sở dữ liệu vừa nạp: **220** (43 của T1–T27, 24 của T28–T37, 7 của T38–T40, 1 của T41, 3 của T42, 5 của T43, 2 của T44, 5 của T45, 1 của T46, 4 của T47, 1 của T48, 1 của T49, 3 của T50, 4 của T51, 2 của T52, 3 của T53, 0 của T54, 2 của T55, 3 của T56, 7 của T57, 6 của T58, 10 của T59, 1 của T60, 2 của T61, 3 của T62, 10 của T63, 8 của T64, 6 của T65, 10 của T66, 7 của T67, 3 của T68, 5 của T69, 4 của T70, 9 của T71, 8 của T72, 4 của T73, 2 của T74, 1 của T75). T75 thêm ở T4.C6 (đề xuất của tài liệu; `transaction` V015, G-03/NB-04): `two_level_approval_vnd` khởi tạo JSON `null` (chưa đặt, không còn số 10 tỷ), JSON `null` chỉ được cho khoá này (`chk_setting_value_matches_type`), khoá khác bị chặn khi đặt JSON `null`; đặt lại một số cho khoá này thành công. Trước T4.C6 là 219. T74 thêm ở T4.C4 (đề xuất của tài liệu; `transaction` V014, `docs/03` mục 2.8): `INSERT` kèm giá trị `seq` và `UPDATE` cột `seq` bị chặn (`GENERATED ALWAYS AS IDENTITY`); `svc_transaction` ghi hai dòng `system_setting_history` không kèm `seq` thành công, không cần quyền trên chuỗi định danh, `seq` dòng sau lớn hơn dòng trước; bốn bảng có `seq` identity `ALWAYS`, `NOT NULL`. Trước T4.C4 là 217. T73 thêm ở T4.C3 (đề xuất của tài liệu; `notification` V007, `docs/04` `QT-NW13`): tin nháp ghim, tin `published` có `is_pinned` khác ghim của phiên bản đang phát hành, tin `withdrawn` còn ghim (`trg_na_pin_follows_version_upd`), đổi `is_pinned` của phiên bản đã phát hành (`trg_nav_pin_frozen`) bị chặn; tạo tin, phát hành có ghim, thu hồi bỏ ghim thành công. Migration `transaction` V013 (đặt bộ đếm mã khiếu nại theo mã đã cấp) chạy trên dữ liệu có sẵn nên không có phép thử trong tệp này; kiểm tay ở báo cáo T4.C3. Trước T4.C3 là 213. T72 thêm ở T4.C2 (đề xuất của tài liệu; `transaction` V012, `blockchain` V008): phê duyệt cấu hình trên `system_setting_history` — đề nghị (`proposed`) thiếu người đề nghị (`chk_ssh_proposed`), người đề nghị tự phê duyệt (`trg_ssh_decision_ins`), phê duyệt thiếu `proposal_id` (chặn ở `trg_ssh_decision_ins` vì trigger `BEFORE INSERT` chạy trước ràng buộc `CHECK`; `chk_ssh_proposal_link` là lớp thứ hai), từ chối thiếu lý do (`chk_ssh_rejected`), phê duyệt trỏ tới dòng `applied` (`trg_ssh_decision_ins`), quyết định thứ hai cho cùng đề nghị (`uq_ssh_decision`), `change_kind` ngoài miền (`chk_ssh_change_kind`), sửa lịch sử (`trg_setting_history_immutable`) bị chặn; đề nghị và phê duyệt bởi người khác thành công; `business_code_sequence` nhận `code_kind = 'complaint'`; `ledger_record_type` có `setting_change`, `complaint_response`. Trước T4.C2 là 205. Cũng ở T4.C1 (bổ sung từ báo cáo T4.9, `transaction` V011): T23 thêm một lệnh bị chặn, bỏ `privacy_request_decision` khỏi `anchor_immediate` (tập bắt buộc ghi mốc tức thời), và lệnh thành công đổi sang đủ năm loại bắt buộc. T71 thêm ở T4.C1 (đề xuất của tài liệu; `document` V007, `blockchain` V007): sửa `retention_policy` không tăng `version`, xoá `retention_policy`, sửa `retention_policy_history` bị chặn, sửa có tăng `version` ghi thêm một dòng lịch sử; cờ giữ lại thứ hai đang hiệu lực cho cùng hồ sơ (`uq_rlh_active_case`), xác nhận tiêu huỷ giấy tờ của hồ sơ đang có cờ (`trg_rdi_hold_blocks_destroy`), gỡ cờ thiếu lý do (`chk_rlh_release`), sửa cờ đã gỡ (`trg_rlh_guard_upd`), ghi gỡ cờ trên mục thiếu lý do (`chk_rdi_hold_release`), bỏ dấu tiêu huỷ (`trg_case_document_destroyed`) bị chặn; gỡ cờ có lý do rồi xác nhận thành công; dưới `svc_document`, cán bộ phường khác và quản trị hệ thống (kể cả toàn thành phố) đọc 0 dòng, cán bộ cùng phường và tiến trình nền đọc 1 dòng. Trước T4.C1 là 195. T70 thêm ở T4.C0 (đề xuất của tài liệu; `land_parcel` V014): bản chiếu `land_parcel.parcel_open_case` (nguồn `MyParcel.open_case`, `QT-P7`) dưới `svc_land_parcel`, phiên `system`: thêm dòng thành công; trùng `(parcel_id, case_id)`, `case_code` rỗng, `case_code` có khoảng trắng hai đầu (`chk_poc_case_code`), `UPDATE` (không cấp quyền) bị chặn; công dân không đứng tên thửa đọc 0 dòng; `DELETE` thành công. Trước T4.C0 là 191. T69 thêm ở T3.C4 (từ báo cáo V3 ghi nhận G-02; `BR-081` đã có trong lược đồ từ T0, phép thử là đề xuất của tài liệu): tổng phần nhận thừa kế chặn ở hai lớp, `check_case_submit_requirements` khi gửi hồ sơ (`draft` → `submitted`, chia theo tỷ lệ) và `check_heir_share_total` (`trg_heir_share_total_ins`, `_upd`, `_del`) khi đổi bên nhận của hồ sơ đã gửi, theo tỷ lệ và theo diện tích; hồ sơ `draft` khai dần không bị chặn; chia lại trong một câu lệnh qua được vì trigger kiểm ở mức câu lệnh. Ghi nhận, chưa sửa: khi gửi hồ sơ chia theo diện tích, `check_case_submit_requirements` chỉ kiểm tỷ lệ, không kiểm tổng diện tích bằng diện tích thửa (`BR-081` đòi kiểm ở bước gửi); tổng sai chỉ bị chặn ở lần sửa bên nhận sau đó. T68 thêm ở T3.C3 (đề xuất của tài liệu; `shared` V005): `new_certificate_id` không trùng Giấy chứng nhận hiện có lúc lập hồ sơ (`chk_case_new_certificate_differs`), `current_certificate_id` đã ghi thì không đổi, không xoá về null (`trg_case_current_certificate_immutable_upd`); hồ sơ chưa có cột này ghi lần đầu được. T67 thêm ở T3.C2 (đề xuất của tài liệu; `transaction` V009): hai bên cùng vai chưa gắn công dân có băm số định danh khác nhau ghi được cùng lúc (nhiều người thừa kế, nhiều bên nhận tặng cho), cùng băm thì bị chặn kể cả khi một dòng đã gắn công dân (`uq_case_party_nid`), hai dòng không có định danh cùng vai vẫn bị chặn như trước (`uq_case_party_unknown`); `fee_item.payer_role` phải trùng vai của bên nộp (`trg_fee_item_payer_role_ins`); `payment_order.order_kind` chỉ nhận `fee`, `escrow_deposit` (`chk_order_kind`); thế chấp đã ghi `registered_at` phải có `registration_no` (`chk_mortgage_registration_no`); bên là cá nhân không mang trường của tổ chức (`chk_party_org_fields`); `lease_rent_cycle` có `semiannual`. T66 thêm ở T3.C1 (đề xuất của tài liệu; `identity` V005, `transaction` V008, `land_parcel` V013, `reporting` V004): bộ đếm `order_code` toàn thành phố (`chk_bcs_kind`, `chk_bcs_year`), căn cứ đóng tranh chấp tiền cọc (`chk_escrow_dispute_closed`, `chk_escrow_dispute_kind`), gắn bên giao dịch (`chk_party_link_citizen`, `chk_party_link_pair`), khoá dòng đối soát của hàng đợi `e_treasury_ref` (`uq_sync_error_treasury_recon`, `chk_seq_treasury_recon`), theo dõi tờ khai thuế (`chk_tdt_result`), mã hồ sơ trong nhật ký gọi kết nối (`chk_icl_case_code`). Cùng task, hai lệnh `ON CONFLICT` của T57 thêm biểu thức thứ bảy `COALESCE(treasury_reconciliation_id, ...)` theo `uq_sync_error_target` mới; lệnh thứ ba của T57 (mệnh đề cũ) vẫn bị chặn như trước. T65 thêm ở T2.C12 (từ báo cáo V2 lần 3, lỗi L10; luật phân biệt `rejected`/`returned` đã chốt, cách chặn ở CSDL là đề xuất của tài liệu): mẫu lý do từ chối `supplement_expired` đã ngừng dùng và không bật lại được (`chk_reject_not_return_group`), dòng `reject` chỉ nhận mẫu đang hiệu lực (`trg_csh_reject_reason_active`), `reject` chỉ dẫn tới `rejected`, `return` chỉ dẫn tới `returned`, dòng vào `returned` không mang mã lý do từ chối (transaction V007). T63, T64 thêm ở T2.C11 (từ báo cáo V2 lần 2, lỗi L4, L5; đề xuất của tài liệu, `CC-169`, `CC-176`, `CC-189` còn mở): bảng `document.signer_certificate_binding` gắn chứng thư cá nhân với tài khoản cán bộ, chỉ quản trị hệ thống khai (cán bộ khác, phiên `system` bị chặn ở chính sách hàng), không khai cho chính mình, một chứng thư và một tài khoản ký ở nhà cung cấp chỉ gắn một cán bộ đang hiệu lực, số sê-ri đúng dạng chuẩn, chỉ chuyển `active` -> `revoked` có lý do, không xoá; bảng `document.signing_request` có đúng một người ký, cán bộ phải có gắn chứng thư, mã băm là SHA-256 của chuỗi JCS, một yêu cầu đang chờ cho cùng người ký và mã băm, đã ký phải có `signature_id`, chỉ chuyển `pending` -> trạng thái cuối và chỉ sửa cột kết quả, không xoá, quản trị hệ thống đọc 0 dòng (document V006). T59–T62 thêm ở T2.C10 (từ báo cáo V2, đề xuất của tài liệu): bảng `blockchain.verification_code` chỉ nhận mã khi bản ghi đã thuộc lô primary `confirmed` (lô `pending`, lô `secondary`, bản ghi không thuộc lô đều bị chặn), mã đúng 22 ký tự base64url của 16 byte, một mã một bản ghi, bảng bất biến (blockchain V005, CC-103 còn mở); phường, xã đang hiệu lực thiếu `short_code` bị chặn (land_parcel V012, `NOT VALID`); bộ đếm mã hồ sơ chỉ nhận nhóm tờ bản đồ 3 chữ số đã chuẩn hoá (transaction V006, `NOT VALID`); lần kiểm chữ ký số của công dân khi nộp hồ sơ có đúng một người ký và công dân chỉ ghi dòng của chính mình (document V005). Từ T2.C10, T26 và T28 nạp phường, xã giả lập kèm `short_code` (`GA`, `GB`, `GC`) vì ràng buộc `chk_admin_unit_active_short_code`. T58 thêm ở T2.C8: bảng `document.officer_signature_verification` lưu chuỗi JCS của mỗi lần kiểm chữ ký số cá nhân (document V004); cán bộ không ghi thay người khác (chính sách hàng), lần kiểm hợp lệ phải có mã băm JCS bằng `signed_digest`, `canonical_sha256` đúng là băm của chuỗi, `target_version` không có số 0 đứng đầu, bảng bất biến (svc_document không có `UPDATE`, `DELETE`; chủ bảng vấp trigger `forbid_update_delete`), quản trị hệ thống đọc 0 dòng. T57 thêm ở T2.C7: `uq_sync_error_target` là chỉ mục duy nhất một phần trên dòng mở (`open`, `investigating`), nên lệch tái phát sau khi dòng cũ đã đóng mở được dòng mới, hai dòng mở cùng đối tượng bị chặn, mệnh đề `ON CONFLICT` không kèm vị từ bị chặn; nội dung công dân khai trong yêu cầu đối chiếu đúng hình dạng `chk_seq_reconcile_value` (land_parcel V011). Từ T2.C7, T55 ghi `platform_value` có khoá `source`. T56 thêm ở T2.C6: dòng lỗi đồng bộ đã đóng phải có `resolution_audit_log_id` (id dòng nhật ký quyết định, khoá ghi mốc của `sync_error_resolution`), id này chỉ có khi có `resolution_action` và không trùng giữa hai dòng (land_parcel V010). T54, T55 thêm ở T2.C5: hai phiên tạo cùng một phân vùng tháng (phiên sau chờ khoá tư vấn, trả NULL, không lỗi 42P07; cần phần mở rộng `dblink` có sẵn trong ảnh `postgis/postgis:16-3.4`, phép thử tạo rồi xoá nó), yêu cầu đối chiếu của công dân không gộp vào nhau trong `sync_error_queue`. T50–T53 thêm ở T2.C3: từ chối không lý do tự do và ghi chú của cán bộ (`action_code = note`), `verification_check` chỉ thêm (BR-015), kiểm bổ sung thứ năm tách khỏi Điều 55, đợt rà soát quyền và ghi nhận đã xem cảnh báo bảo mật. Từ T2.C2, T39 ghi `sync_error_queue` dưới phiên `app.actor_kind = system` vì bảng có chính sách hàng (land_parcel V008). Dòng chú thích máy đọc ở trên là nguồn cho `.github/scripts/dem-loi-rang-buoc.py`; đổi số phép thử BI CHAN thì đổi cả hai.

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

### Sau T1.C1 (tài khoản theo service, chính sách hàng, ghi nhận V0 lần 3)

Đo trên cơ sở dữ liệu trống nạp bằng `db/nap-thu.sh` (21 tệp), lọc 10 schema của sàn; nạp
`specs/schema.sql` vào cơ sở dữ liệu trống khác cho `pg_dump --schema-only --no-owner` giống hệt
(10678 dòng mỗi bên, 0 dòng khác; bản dump gồm cả `GRANT` và chính sách hàng).

| Đối tượng | Sau T0.8b | Sau T1.C1 | Chênh lệch |
|---|---|---|---|
| Kiểu enum | 85 | 85 | 0 |
| Giá trị enum | 379 | 379 | 0 |
| Bảng (gồm phân vùng) | 100 | 100 | 0 |
| View | 0 | 2 | +2: `shared.public_land_parcel`, `transaction.public_listing` |
| Chỉ mục | 326 | 327 | +1: `idx_case_provisional_units` (GIN một phần) |
| Trigger | 95 | 95 | 0 |
| Hàm, thủ tục | 11 | 25 | +12 hàm `common.app_*` đọc biến phiên, +1 thủ tục `common.transfer_schema_ownership`, +1 `shared.is_case_party`. 5 hàm `SECURITY DEFINER` (bốn hàm kiểm ràng buộc liên dòng đổi sang, cộng `is_case_party`) |
| Ràng buộc CHECK | 240 | 251 | +11: 9 `chk_outbox_traceparent` / `chk_ioutbox_traceparent`, `chk_setting_key_format`, `chk_case_provisional_unit` |
| Khoá chính và UNIQUE | 137 | 137 | 0 |
| Khoá ngoại | 98 | 98 | 0 |
| Chính sách hàng (`pg_policy`) | 0 | 35 | `transaction` 23, `land_parcel` 6, `shared` 4, `document` 2 |
| Bảng bật và `FORCE ROW LEVEL SECURITY` | 0 | 26 | |
| Vai trò `svc_*`, `gddd_*` | 0 | 12 | 9 tài khoản service, `gddd_owner`, `gddd_integrity`, `gddd_public_read` |
| Khoá `system_setting` | 34 | 34 | 0 |

Cột mới (không đổi số bảng): `traceparent` ở 9 bảng hộp thư ra; `admin_unit_provisional`,
`admin_unit_candidate_codes` ở `shared.transaction_case`.

### Sau T1.C5 (view công khai hình học, bảng tích hợp, tài khoản Debezium)

Đo trên `postgis/postgis:16-3.4`, cơ sở dữ liệu trống nạp bằng `db/nap-thu.sh` (24 tệp), lọc 10 schema
của sàn. Cách đếm của bảng này: `pg_class` theo `relkind` (bảng gồm `r`, `p`; chỉ mục `i` gồm cả chỉ mục
của phân vùng), `pg_constraint` mọi loại, `pg_trigger` không nội bộ; nên số chỉ mục và ràng buộc không so
trực tiếp được với bảng T1.C1 ở trên. Nạp `specs/schema.sql` vào cơ sở dữ liệu trống khác cho
`pg_dump -s` giống hệt (11416 dòng mỗi bên, `diff` không ra dòng nào).

| Đối tượng | Trước T1.C5 | Sau T1.C5 | Chênh lệch |
|---|---|---|---|
| Bảng (gồm phân vùng) | 100 | 101 | +1: `land_parcel.integration_webhook_receipt` |
| View | 2 | 4 | +2: `land_parcel.public_parcel_geometry`, `land_parcel.public_admin_unit` |
| Chỉ mục | 308 | 311 | +3: khoá chính và `uq_webhook_receipt_ref`, `idx_webhook_receipt_pending`; `uq_sync_error_target` tạo lại thêm cột |
| Ràng buộc | 486 | 491 | +5: khoá chính, khoá ngoại, `chk_iwr_ref`, `chk_iwr_masking` của bảng mới; `chk_seq_ilis_parcel_id` |
| Trigger | 95 | 96 | +1: `trg_set_updated_at` của bảng mới |
| Chính sách hàng | 35 | 35 | 0 |
| Kiểu enum | 85 | 85 | 0 |
| Vai trò `svc_*`, `gddd_*` | 12 | 13 | +1: `gddd_cdc` |
| Publication | 0 | 1 | `gddd_cdc_publication`, 16 bảng |

Cột mới: `sync_error_queue.ilis_parcel_id`. Cảnh báo `wal_level is insufficient to publish logical changes`
khi nạp trên cụm mặc định là cảnh báo, không phải lỗi; cụm thật đặt `wal_level = logical`.

### Sau T2.C1 (thu `TEMP`, `land_parcel.source_updated_at`, cột view công khai)

Đo trên `postgis/postgis:16-3.4`, cơ sở dữ liệu trống nạp bằng `db/nap-thu.sh` (28 tệp), lọc 10 schema của sàn,
cùng cách đếm với bảng T1.C5 (T1.C8 không đổi số đối tượng). `pg_dump -s` của bản nạp migration và bản nạp
`specs/schema.sql` giống hệt (11457 dòng mỗi bên, `diff` 0 dòng). Quyền trên cơ sở dữ liệu không nằm trong
`pg_dump -s`; đo riêng bằng `aclexplode(pg_database.datacl)`.

| Đối tượng | Sau T1.C5 | Sau T2.C1 | Chênh lệch |
|---|---|---|---|
| Bảng (gồm phân vùng) | 101 | 101 | 0 |
| View | 4 | 4 | 0 |
| Chỉ mục | 311 | 311 | 0 |
| Ràng buộc | 491 | 491 | 0 |
| Trigger | 96 | 96 | 0 |
| Chính sách hàng | 35 | 35 | 0 |
| Kiểu enum | 85 | 85 | 0 |
| Cột `shared.land_parcel` | 29 | 30 | +1: `source_updated_at` |
| Cột `shared.public_land_parcel` | 11 | 12 | +1: `planning_affected_area_m2` |
| Quyền `TEMPORARY` của `PUBLIC` trên cơ sở dữ liệu | có (mặc định) | không | `common/migrations/V004__temp_privilege.sql` (`QD-TEMP-01`) |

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

## Bốn mươi hai phép thử và kết quả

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
| T23. `anchor_immediate`: đặt `[]`; bỏ `legal_data_change`; đặt kiểu đối tượng; bỏ `privacy_request_decision` (T4.C1); đủ năm loại bắt buộc (rollback) | Bốn lệnh đầu bị chặn; đủ năm loại thành công | Đạt: trigger `trg_system_setting_guard_upd` chặn bốn lệnh; `UPDATE 1` |
| T24. `anchor_immediate`: `DELETE`; đổi `is_editable`; đổi `key`; `TRUNCATE system_setting CASCADE` | Cả bốn bị chặn, dòng còn nguyên | Đạt: bốn lỗi từ `guard_system_setting`; còn 34 khoá |
| T25. `case_code_province_prefix` (`is_editable = false`): chuyển `is_editable` sang `true`, `DELETE`; `DELETE` một khoá thường; sửa giá trị khoá thường (rollback) | Ba lệnh đầu bị chặn; sửa giá trị thành công | Đạt |
| T26. `admin_unit` `GL-9001`: sửa tên, cấp, đơn vị cha, ranh giới; `DELETE`; `TRUNCATE admin_unit CASCADE` | Cả sáu bị chặn | Đạt: trigger `trg_admin_unit_versioned` và `trg_admin_unit_no_truncate` |
| T27. `admin_unit` `GL-9001`: đóng hiệu lực (`status = merged`, `valid_to`); mở lại `valid_to`; dời `valid_to`; quay về `active`; `merged` sang `dissolved` | Lệnh đầu thành công; bốn lệnh sau bị chặn | Đạt: còn `merged`, `valid_to = 2025-07-01` |
| T28. Cán bộ xã A (`svc_transaction`, `receiving_officer`, phạm vi `GL-9101`): đọc hồ sơ `CT-GL-91*`; bên tham gia hồ sơ xã B; sửa hồ sơ B; lập hồ sơ ở B. Rồi `svc_land_parcel`: thửa, Giấy chứng nhận, ngăn chặn | Thấy hồ sơ A và hồ sơ địa bàn tạm có A là ứng viên, không thấy hồ sơ B; 0 bên; `UPDATE 0`; lập hồ sơ bị chặn; chỉ thấy thửa và Giấy chứng nhận xã A, 0 ngăn chặn của B | Đạt: `CT-GL-911-001`, `CT-GL-912-002` (`admin_unit_provisional = t`); lỗi "new row violates row-level security policy" |
| T29. Ba tài khoản (`svc_transaction`, `svc_land_parcel`, `svc_document`) không đặt biến phiên | 0 dòng ở mọi bảng có chính sách hàng | Đạt: 0 ở hồ sơ, thửa, bên, tin, khiếu nại, cọc, Giấy chứng nhận, chủ sử dụng, ngăn chặn, giấy tờ |
| T30. Phiên mang `system_admin`, gán sai phạm vi toàn thành phố, `can_view_case_content = on` | 0 dòng nội dung hồ sơ (ràng buộc 9) | Đạt: 0 ở cả ba tài khoản |
| T31. `svc_pricing` đọc `transaction`, `svc_land_parcel` đọc `shared.transaction_case`, `svc_transaction` đọc `identity`, `svc_integration_gateway` đọc `parcel_owner`, `svc_document` đọc `blockchain` | Năm lệnh bị chặn | Đạt: `permission denied for schema` × 3, `permission denied for table` × 2 |
| T32. (a) thuộc tính vai trò `svc_*`, chủ sở hữu, thành viên `gddd_owner`/`gddd_integrity`; (b) `SET session_replication_role = replica`; tắt chính sách hàng; tắt trigger `system_setting`; gỡ `chk_setting_ledger_keys_allowlist`; `SET row_security = off` rồi đọc; `TRUNCATE outbox_event`; `UPDATE audit_log` (`svc_blockchain`); `SET ROLE gddd_owner` | (a) 0 dòng; (b) tám lệnh bị chặn | Đạt: `permission denied to set parameter`, `must be owner` × 3, "query would be affected by row-level security policy", `permission denied for table` × 2, `permission denied to set role` |
| T33. `svc_transaction` thêm khoá `аnchor_enabled` (chữ `а` Kirin), `anc hor_enabled`, `tsa_enabled`, `timestamping_enabled` | Bốn lệnh bị chặn, còn 34 khoá, 0 khoá sai dạng | Đạt: `chk_setting_key_format` × 2 (G1), `chk_setting_ledger_keys_allowlist` × 2 (G2) |
| T34. `svc_transaction` `SET ROLE gddd_public_read`: đọc `public_listing` khi thiếu biến; đặt `app.actor_kind = public` rồi đọc hai view; đọc bảng gốc `listing`, `land_parcel` | 0 dòng khi thiếu biến; 1 tin, 2 thửa giả lập; hai lệnh đọc bảng gốc bị chặn | Đạt: số điện thoại rỗng vì người đăng không cho phép; `permission denied for table` × 2 |
| T35. Công dân Y (người lập hồ sơ A) và X (không liên quan): đọc hồ sơ; X lập hồ sơ đứng tên Y; X mở thế chấp `received` trên thửa có chuyển nhượng của Y mà X không thấy | Y thấy hồ sơ A và 1 bên; X thấy 0; hai lệnh ghi bị chặn | Đạt: lỗi chính sách hàng; ma trận tương thích chặn "Phải giải chấp trước khi chuyển nhượng" dù X không thấy hồ sơ của Y (hàm `SECURITY DEFINER`) |
| T36. Hồ sơ địa bàn tạm có danh sách ứng viên không chứa `admin_unit_code` | Bị chặn | Đạt: `chk_case_provisional_unit` |
| T37. `outbox_event.traceparent` sai dạng W3C; rồi đúng dạng | Lệnh đầu bị chặn, lệnh sau thành công | Đạt: `chk_outbox_traceparent`; `INSERT 0 1` |
| T38. Cột của hai view hình học; `svc_land_parcel` `SET ROLE gddd_public_read` đọc `public_parcel_geometry` khi thiếu biến, rồi với `app.actor_kind = public`; đọc `public_admin_unit`; đọc bảng gốc `parcel_geometry`, `admin_unit` | Đúng 3 cột (`parcel_id`, `geom`, `centroid`) và 9 cột ranh giới; 0 dòng khi thiếu biến; 1 thửa, 2 phường xã giả lập kèm `valid_from`; hai lệnh đọc bảng gốc bị chặn | Đạt: không lộ `geom_3405`, `computed_area_m2`, `source_srid`, `synced_at`; `permission denied for table` × 2 |
| T39. `svc_integration_gateway`: hai lỗi `e_mismatch_owner` của hai thửa chưa có trên sàn (`ilis_parcel_id` khác nhau); lặp lại thửa thứ nhất; webhook trùng tham chiếu; webhook tự nhận chưa che | 2 dòng riêng; ba lệnh sau bị chặn | Đạt: `uq_sync_error_target`, `uq_webhook_receipt_ref`, `chk_iwr_masking` |
| T40. `gddd_cdc`: thuộc tính vai trò, bảng của publication; đọc `transaction_case` không đặt biến phiên; ghi `shared.land_parcel`; đọc `identity.citizen` | NOLOGIN, REPLICATION, BYPASSRLS, không SUPERUSER, 0 vai trò cha; 16 bảng, 0 bảng cấm; thấy đủ 3 hồ sơ giả lập; hai lệnh sau bị chặn | Đạt: `permission denied for table` × 2 |
| T41. (a) `security_barrier` của ba view công khai, WHERE/JOIN của view đã bỏ barrier, chính sách hàng của bảng nền; (b) thân hàm `public_parcel_geometry_in_bbox` `EXPLAIN` dưới chủ hàm `gddd_owner`, `enable_seqscan = off`; (c) `svc_land_parcel` `SET ROLE gddd_public_read`, `app.actor_kind = public`: `EXPLAIN` `&&` trên `public_admin_unit` và phép nối kết quả hàm với `shared.public_land_parcel` theo `id`, rồi gọi hàm trong và ngoài khung; (d) hàm rò rỉ (plpgsql, không leakproof) gọi dưới `gddd_public_read` khi thiếu biến phiên, qua view hình học, qua hàm, qua `public_land_parcel`. Từ T2.C1 (`QD-TEMP-01`) `gddd_public_read` không tự tạo được hàm `pg_temp`, nên siêu người dùng tạo hàm trong schema tạm `kiem_thu_ro_ri`, cấp `EXECUTE` cho `gddd_public_read`, xoá sau phép thử; với planner, hàm này giống hàm `pg_temp` cũ; (e) `svc_land_parcel` không `SET ROLE` gọi hàm | (a) chỉ `public_parcel_geometry` giữ barrier, hai view kia không WHERE, không JOIN; (b) `idx_parcel_geom`, `land_parcel_pkey`; (c) `idx_admin_unit_boundary`, `land_parcel_pkey`; 1 thửa trong khung, 0 ngoài khung; (d) 0 dòng mỗi đường, hàm rò rỉ nhận 0 giá trị; (e) bị chặn | Đạt: `Index Scan using idx_parcel_geom`, `Index Scan using land_parcel_pkey`, `Index Scan using idx_admin_unit_boundary`; `permission denied for function public_parcel_geometry_in_bbox`. Phản chứng chạy tay (không nằm trong tệp): bỏ barrier của `public_parcel_geometry` trong một giao dịch thì hàm rò rỉ nhận 1 hình học dù view trả 0 dòng |
| T42. (a) Vai trò `gddd_*`, `svc_*` có `TEMPORARY` trên cơ sở dữ liệu hiện tại (`has_database_privilege`); (b) `svc_land_parcel` `SET ROLE gddd_public_read`: `CREATE TEMP TABLE`; (c) cùng vai trò: `CREATE FUNCTION pg_temp.ro_ri`; (d) `svc_transaction`: `CREATE TEMP TABLE` | (a) 0 vai trò; (b), (c), (d) bị chặn | Đạt (T2.C1): (a) 13 vai trò đều `f`; (b), (c), (d) `permission denied to create temporary tables in database`. Phản chứng chạy tay cho T41d mới (không nằm trong tệp): trong một giao dịch, bỏ barrier của `public_parcel_geometry`, hàm rò rỉ do siêu người dùng tạo vẫn nhận 1 hình học dù view trả 0 dòng — phép thử còn bắt được lỗi |
| T43. (a) Công dân X (`svc_document`) tải v1 `cadastral_extract` của hồ sơ giả lập; công dân W đọc bảng, gọi `case_document_version_head` cho loại đã có và loại chưa có, tải v2; (b) W đặt `version_no = 1` như trước T2.C2; (c) gọi hàm khi thiếu biến phiên; (d) `svc_transaction` gọi hàm; (e) W rút bản của mình, rút bản của X, bỏ rút; X rút thiếu người rút | (a) W thấy 0 dòng; hàm trả bản của X, `latest_version_no` 1, `next_version_no` 2; loại chưa có trả `NULL`, `NULL`, 1; v2 thành công; (b), (c), (d) bị chặn; (e) rút bản mình `UPDATE 1`, bản của X `UPDATE 0`, bỏ rút và rút thiếu người rút bị chặn | Đạt (T2.C2): `uq_case_document_version`; `phiên không có ngữ cảnh người gọi`; `permission denied for schema document`; `đã rút: không bỏ rút`; `chk_doc_withdrawn` |
| T44. (a) `svc_blockchain` chèn ba mắt chuỗi, mắt giữa ép `seq = 1000000` bằng `OVERRIDING SYSTEM VALUE`; tính lại toàn chuỗi theo thứ tự `seq`; (b) `setval` sequence của `seq`; `audit_log` có `ledger_record_type` thiếu `ledger_record_id` | (a) chuỗi khớp, không có mắt `seq = 1000000` (trigger cấp lại sau khoá); (b) hai lệnh bị chặn | Đạt (T2.C2): `T44a dat: 3 mat`; `permission denied for sequence`; `chk_audit_ledger_record`. Kịch bản hai phiên đồng thời không chạy được trong một tệp `psql`; lập luận ở `db/blockchain/migrations/V003__chain_seq_audit_ledger.sql` |
| T45. (a) Mọi bảng phân vùng có DEFAULT; (b) `svc_blockchain` ghi `audit_log` tháng 05/2031, gọi `ensure_audit_log_partitions(3)`; (c) tạo phân vùng 05/2031 khi DEFAULT có dòng tháng đó; (d) `svc_blockchain` gọi thẳng `common.ensure_monthly_partitions`; `svc_notification` gọi hàm bọc của `blockchain`; số tháng 99; (e) `svc_blockchain` xoá dòng ở DEFAULT | (a) 4 bảng đều có; (b) dòng vào `audit_log_default`, hàm gọi được; (c), (d), (e) bị chặn | Đạt (T2.C2): (c) `Phân vùng DEFAULT ... đang có dòng`; (d) `permission denied for function ensure_monthly_partitions`, `permission denied for schema blockchain`, `p_months_ahead phải từ 0 đến 24`; (e) `permission denied for table audit_log` |
| T46. `officer_role` với `valid_to = valid_from`; rồi `valid_to < valid_from` | Lệnh đầu thành công, lệnh sau bị chặn | Đạt (T2.C2): `chk_officer_role_validity` |
| T47. (a) `svc_notification` tạo mẫu thông báo, bản nháp v1, phát hành bởi người khác; (b) sửa nội dung v1 đã phát hành; người soạn tự phát hành v2; bản nháp v2; bản nháp v3 khi v2 còn mở; (c) cùng `dedup_key` ở hai thời điểm; lần ba với `ON CONFLICT DO NOTHING` | (a) thành công; (b) sửa nội dung, tự phát hành, nháp thứ hai bị chặn, nháp v2 thành công; (c) lần hai bị chặn, lần ba `INSERT 0 0` | Đạt (T2.C2): `không sửa nội dung`; `chk_ntv_no_self_publish`; `uq_ntv_open_draft`; `notification_dedup_key_pkey` |
| T48. (a) `svc_integration_gateway` phiên `system` ghi bốn lỗi: địa bàn A, địa bàn B, địa bàn tạm ứng viên {B, A}, chưa biết địa bàn; (b) cán bộ xã A (`svc_land_parcel`) đọc; `system_admin` toàn thành phố đọc; thiếu biến phiên đọc; (c) cán bộ xã A (`svc_integration_gateway`) xử lý lỗi của B; ghi lỗi địa bàn B | (a) 4 dòng, phiên system thấy cả 4; (b) cán bộ A thấy lỗi A và lỗi địa bàn tạm, không thấy B và lỗi chưa biết địa bàn; `system_admin` 0; thiếu biến 0; (c) `UPDATE 0`, ghi bị chặn | Đạt (T2.C2): `new row violates row-level security policy for table "sync_error_queue"` |
| T49. `anchor_immediate` sau `transaction` V004 có `restriction_add` và `restriction_remove`; bỏ `restriction_add`; bỏ `restriction_remove` (rollback) | Có cả hai loại; bỏ `restriction_add` bị chặn; bỏ `restriction_remove` thành công | Đạt (T2.C2): `t`; trigger `trg_system_setting_guard_upd` chặn; `UPDATE 1`. Từ V004 thông điệp chặn của T23 nêu thêm `restriction_add` |
| T59. Gán mã xác minh: qua lô primary `confirmed`; qua lô primary `pending`, lô `secondary` `confirmed`, lô không chứa bản ghi; mã 3 ký tự, mã 22 ký tự ký tự cuối sai; mã thứ hai cho cùng bản ghi, mã trùng; `UPDATE`, `DELETE` bằng `svc_blockchain`; lô chuyển `confirmed` rồi gán; chủ bảng `DELETE` | Lệnh đầu và lệnh gán sau khi `confirmed` thành công; mười lệnh còn lại bị chặn | Đạt (T2.C10): `trg_vc_guard` × 3, `chk_vc_code_format` × 2, `uq_vc_record`, `uq_vc_code`, thiếu quyền × 2, `forbid_update_delete` |
| T60. Phường `active` thiếu `short_code`; phường `merged` thiếu `short_code`; xã `active` có `short_code` | Lệnh đầu bị chặn, hai lệnh sau thành công | Đạt (T2.C10): `chk_admin_unit_active_short_code` |
| T61. `case_code_sequence.map_sheet_no` = `'25'`, `'GL1'`, `'025'` | Hai lệnh đầu bị chặn, `'025'` thành công | Đạt (T2.C10): `chk_case_seq_sheet_group` |
| T62. Công dân ghi lần kiểm chữ ký của chính mình; ghi thay công dân khác; dòng có cả `officer_id`; phiên `system` không có người ký | Lệnh đầu thành công, ba lệnh sau bị chặn | Đạt (T2.C10): chính sách hàng `p_osv_insert` × 2, `chk_osv_signer` |
| T63. Gắn chứng thư cá nhân: quản trị hệ thống khai cho cán bộ A; tự khai cho chính mình, cùng chứng thư cho cán bộ B, cùng tài khoản ký, số sê-ri có dấu `:`; cán bộ thường khai, phiên `system` khai; cán bộ A, cán bộ B đọc; sửa chủ thể, thu hồi không lý do, thu hồi có lý do, mở lại; chủ bảng `DELETE`; khai lại chứng thư đã thu hồi cho cán bộ B | Khai cho A, thu hồi có lý do, khai lại cho B thành công; A đọc 1 dòng, B đọc 0; mười lệnh còn lại bị chặn | Đạt (T2.C11): `chk_scb_not_self_declared`, `uq_scb_active_certificate`, `uq_scb_active_provider_ref`, `chk_scb_serial`, chính sách hàng × 2, `guard_signer_binding_update` × 2, `chk_scb_revocation`, `forbid_update_delete` |
| T64. Yêu cầu ký từ xa: công dân tạo của mình; tạo thay công dân khác; trùng yêu cầu đang chờ; mã băm không khớp chuỗi; cán bộ không gắn chứng thư; cán bộ có gắn; đã ký thiếu `signature_id`; đã ký đủ; `signed` → `expired`; sửa chuỗi JCS; chủ bảng `DELETE`; công dân, quản trị hệ thống đọc | Tạo của mình, tạo có gắn, đã ký đủ thành công; công dân đọc 1 dòng `signed`, quản trị hệ thống 0; tám lệnh còn lại bị chặn | Đạt (T2.C11): chính sách hàng, `uq_sr_pending_digest`, `chk_sr_digest`, `chk_sr_binding`, `chk_sr_outcome`, `guard_signing_request_update` × 2, `forbid_update_delete` |
| T65. Rejected và returned: đọc `is_active` của `supplement_expired`; bật lại mẫu đó; `reject` với `supplement_expired`; `reject` với mẫu vừa ngừng dùng (rollback); `reject` với mẫu đang hiệu lực; `reject` tới `returned`; `return` tới `rejected`; `return` kèm `reject_reason_code`; `return` tới `returned` | `is_active = f`; `reject` với mẫu đang hiệu lực và `return` tới `returned` thành công; sáu lệnh còn lại bị chặn | Đạt (T2.C12): `chk_reject_not_return_group`, `trg_csh_reject_reason_active` × 2, `chk_csh_reject_to_rejected`, `chk_csh_return_to_returned`, `chk_csh_returned_not_reject` |
| T69. Tổng phần nhận thừa kế: khai 60 + 30 ở `draft`; gửi hồ sơ khi tổng 90; sửa thành 40 rồi gửi; hồ sơ đã gửi sửa 40 → 30, xoá một người nhận, thêm người nhận 10; chia lại 50/50 trong một câu lệnh; chia theo diện tích tổng 300 trên thửa 300 m² rồi gửi, sửa thành tổng 250 | Khai ở `draft`, gửi khi đủ 100, chia lại một câu lệnh, gửi hồ sơ chia theo diện tích thành công; năm lệnh còn lại bị chặn | Đạt (T3.C4): `check_case_submit_requirements`, `check_heir_share_total` × 4 (`_upd`, `_del`, `_ins`, `_upd` theo diện tích) |
| T70. Bản chiếu hồ sơ mở của thửa (`land_parcel` V014): `svc_land_parcel` phiên `system` thêm dòng; thêm trùng `(parcel_id, case_id)`; `case_code` rỗng; `case_code` có khoảng trắng đầu; `UPDATE`; công dân khác đọc; `DELETE` | Thêm và xoá thành công, công dân khác thấy 0 dòng; bốn lệnh còn lại bị chặn | Đạt (T4.C0): khoá chính, `chk_poc_case_code` × 2, thiếu quyền `UPDATE` |
| T71. Thời hạn lưu trữ (`document` V007): sửa danh mục không tăng `version`; xoá dòng danh mục; sửa lịch sử; cờ thứ hai đang hiệu lực; xác nhận tiêu huỷ khi có cờ; gỡ cờ thiếu lý do; sửa cờ đã gỡ; gỡ cờ trên mục thiếu lý do; bỏ dấu tiêu huỷ; chính sách hàng bốn phiên | Chín lệnh bị chặn; lịch sử 2 dòng; xác nhận sau khi gỡ cờ thành công; 0, 0, 0, 1, 1 dòng | Đạt (T4.C1) |
| T72. Phê duyệt cấu hình (`transaction` V012): đề nghị; đề nghị thiếu người đề nghị; tự phê duyệt; phê duyệt thiếu `proposal_id`; từ chối thiếu lý do; phê duyệt dòng `applied`; phê duyệt bởi người khác; quyết định lần hai; `change_kind` lạ; sửa lịch sử; bộ đếm `complaint`; hai giá trị `ledger_record_type` mới (`blockchain` V008) | Đề nghị, phê duyệt bởi người khác, bộ đếm, ép kiểu enum thành công; tám lệnh bị chặn | Đạt (T4.C2) |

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
  CSDL riêng từng service, không phải chủ bảng — đã làm ở T1.C1, xem T32. Danh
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

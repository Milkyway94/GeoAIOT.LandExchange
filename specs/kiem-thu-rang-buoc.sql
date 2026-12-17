-- Kiểm thử ràng buộc nghiệp vụ ở tầng cơ sở dữ liệu. Chạy trên một cơ sở dữ liệu
-- vừa nạp db/nap-thu.sh (hoặc specs/schema.sql). Tên bảng ghi kèm schema của
-- service sở hữu (task T0.3). Cách chạy và kết quả: specs/kiem-thu-rang-buoc.md.
-- Mỗi phép thử ghi rõ kỳ vọng; "BI CHAN" nghĩa là câu lệnh phải báo ERROR.
\pset pager off
\set ON_ERROR_STOP off
INSERT INTO identity.citizen (vneid_subject_id, full_name, national_id_enc, national_id_hash, national_id_masked)
VALUES ('vneid-9001','Nguyen Van A','enc', digest('092000000001','sha256'), '0920•••••001');

\echo '### T1. Yeu cau xoa — truyen deadline_hours=120 va due_at xa 500 gio'
INSERT INTO identity.data_subject_request (request_code, citizen_id, request_type, subject_scope, request_text, due_at, due_basis, deadline_hours)
SELECT 'YC-9001', id, 'deletion','Toan bo','Yeu cau xoa', now() + interval '500 hours','khoan_5_dieu_16_nd_13_2023',120
FROM identity.citizen WHERE vneid_subject_id='vneid-9001';
SELECT request_code, deadline_hours, (due_at-received_at) AS khoang_cach,
       (due_at-received_at)=interval '72 hours' AS dung_72_gio, deadline_counts_calendar_hours AS gio_lien_tuc
FROM identity.data_subject_request WHERE request_code='YC-9001';

\echo ''
\echo '### T2. UPDATE noi them 48 gio -> phai BI CHAN'
UPDATE identity.data_subject_request SET due_at = due_at + interval '48 hours' WHERE request_code='YC-9001';
\echo ''
\echo '### T3. UPDATE deadline_hours=168 -> phai BI CHAN'
UPDATE identity.data_subject_request SET deadline_hours = 168 WHERE request_code='YC-9001';
\echo ''
\echo '### T4. UPDATE gio_lien_tuc=false -> phai BI CHAN'
UPDATE identity.data_subject_request SET deadline_counts_calendar_hours = false WHERE request_code='YC-9001';
\echo ''
\echo '### T5. UPDATE trang thai sang processing -> phai THANH CONG'
UPDATE identity.data_subject_request SET status='processing' WHERE request_code='YC-9001';
SELECT request_code, status, deadline_hours, (due_at-received_at) AS van_la_72h FROM identity.data_subject_request WHERE request_code='YC-9001';

-- integration_call_log phân vùng theo occurred_at. T6–T8 ghi thời điểm cố định
-- 10/12/2026 (phân vùng integration_call_log_2026m12 có sẵn trong migration) thay vì now(),
-- để kết quả không phụ thuộc ngày chạy (T0.8).
\echo ''
\echo '### T6. Nhat ky ket noi tu nhan CHUA che -> phai BI CHAN'
INSERT INTO land_parcel.integration_call_log (occurred_at, endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture)
VALUES ('2026-12-10 09:00:00+07','ilis','get_parcel','/api/parcel/***','ok',120,'tr-1','outbound', false, 'none');
\echo ''
\echo '### T7. Nhat ky ket noi DA che -> phai THANH CONG'
INSERT INTO land_parcel.integration_call_log (occurred_at, endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture)
VALUES ('2026-12-10 09:00:00+07','ilis','get_parcel','/api/parcel/***','ok',120,'tr-2','outbound', true, 'none');
\echo ''
\echo '### T8. Luu noi dung thong diep ma khong co cua so go loi -> phai BI CHAN'
INSERT INTO land_parcel.integration_call_log (occurred_at, endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture, payload_ref)
VALUES ('2026-12-10 09:00:00+07','ilis','get_parcel','/api/parcel/***','ok',120,'tr-3','outbound', true, 'none', 's3://x.json');
\echo ''
SELECT trace_id, masking_applied, payload_capture FROM land_parcel.integration_call_log ORDER BY trace_id;

\echo ''
\echo '### T9. Tai khoan can bo nguon keycloak khong co external_id (sub) -> phai BI CHAN (chk_officer_credential)'
INSERT INTO identity.officer (username, full_name, email, unit_name)
VALUES ('cb-9001','Tran Thi B','cb9001@example.invalid','Chi nhanh khu vuc I');
\echo ''
\echo '### T10. Tai khoan can bo nguon platform_db (mat khau trong CSDL san) -> phai BI CHAN (chk_officer_credential, D-08)'
INSERT INTO identity.officer (username, full_name, email, unit_name, identity_source, external_id)
VALUES ('cb-9002','Le Van C','cb9002@example.invalid','Chi nhanh khu vuc I','platform_db','gia-lap-sub-9002');
\echo ''
\echo '### T11. Tai khoan nguon mac dinh co external_id -> phai THANH CONG, identity_source = keycloak, mfa_enabled = true'
INSERT INTO identity.officer (username, full_name, email, unit_name, external_id)
VALUES ('cb-9003','Pham Thi D','cb9003@example.invalid','Chi nhanh khu vuc I','gia-lap-sub-9003');
SELECT username, identity_source, external_id, mfa_enabled FROM identity.officer WHERE username LIKE 'cb-90%' ORDER BY username;

-- -----------------------------------------------------------------------------
-- T12–T18: ma trận tương thích 25 cặp chặn ở TẦNG CƠ SỞ DỮ LIỆU (ADR-001 hệ quả 2).
-- Mọi câu dưới đây là SQL thuần ghi thẳng vào shared.transaction_case, không qua
-- mã ứng dụng nào: nếu bị chặn thì chặn là do trigger trg_case_type_compatibility
-- và chỉ mục uq_case_exclusive_open trong schema shared. Dữ liệu giả lập.
-- -----------------------------------------------------------------------------
INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, land_type_code, area_m2, term_type)
VALUES ('00000000-0000-0000-0000-00000000a001','GIA-LAP-01','901','001','92','ODT',200.00,'indefinite'),
       ('00000000-0000-0000-0000-00000000a002','GIA-LAP-02','901','002','92','ODT',200.00,'indefinite');

\echo ''
\echo '### T12. Thua 1: mo ho so chuyen nhuong (received) -> phai THANH CONG'
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code)
VALUES ('CT-GL-901-001','transfer','received','00000000-0000-0000-0000-00000000a001','92');
\echo ''
\echo '### T13. Thua 1: mo them ho so the chap trong khi chuyen nhuong dang mo -> phai BI CHAN (cap transfer/mortgage khong tuong thich)'
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing)
VALUES ('CT-GL-901-002','mortgage','received','00000000-0000-0000-0000-00000000a001','92', false);
\echo ''
\echo '### T14. Thua 1: ho so nhap (draft) khong chan thua -> phai THANH CONG; chuyen nhap sang received -> phai BI CHAN'
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing)
VALUES ('CT-GL-901-003','gift','draft','00000000-0000-0000-0000-00000000a001','92', false);
UPDATE shared.transaction_case SET state = 'received' WHERE case_code = 'CT-GL-901-003';
\echo ''
\echo '### T15. Thua 2: the chap mot phan 80 m2 va cho thue mot phan 100 m2 (cap tuong thich, khong chong lan) -> phai THANH CONG'
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing, is_partial, partial_area_m2, partial_description)
VALUES ('CT-GL-901-004','mortgage','received','00000000-0000-0000-0000-00000000a002','92', false, true, 80.00, 'Phan phia truoc, gia lap');
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing, is_partial, partial_area_m2, partial_description)
VALUES ('CT-GL-901-005','lease','received','00000000-0000-0000-0000-00000000a002','92', false, true, 100.00, 'Phan phia sau, gia lap');
\echo ''
\echo '### T16. Thua 2: them cho thue mot phan 50 m2, tong 230 m2 vuot dien tich thua 200 m2 -> phai BI CHAN (BR-084)'
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing, is_partial, partial_area_m2, partial_description)
VALUES ('CT-GL-901-006','lease','received','00000000-0000-0000-0000-00000000a002','92', false, true, 50.00, 'Phan ben hong, gia lap');
\echo ''
\echo '### T17. Thua 2: cho thue TOAN thua trong khi the chap mot phan dang mo -> phai BI CHAN (cap lease/mortgage bat buoc ca hai la ho so mot phan)'
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing)
VALUES ('CT-GL-901-007','lease','received','00000000-0000-0000-0000-00000000a002','92', false);
\echo ''
\echo '### T18. Rang buoc nam o co so du lieu: trigger va chi muc gan tren shared.transaction_case'
SELECT c.relnamespace::regnamespace AS schema_bang, c.relname AS bang, t.tgname AS trigger_hoac_chi_muc
  FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid
 WHERE t.tgname = 'trg_case_type_compatibility'
UNION ALL
SELECT c.relnamespace::regnamespace, c.relname, i.indexrelid::regclass::text
  FROM pg_index i JOIN pg_class c ON c.oid = i.indrelid
 WHERE i.indexrelid::regclass::text LIKE '%uq_case_exclusive_open';
SELECT case_code, case_type, state, is_partial, partial_area_m2
  FROM shared.transaction_case WHERE case_code LIKE 'CT-GL-901-%' ORDER BY case_code;

-- -----------------------------------------------------------------------------
-- T19–T21: D-08 (Keycloak) và ghi nhật ký kiểm toán qua outbox (docs/13 mục 13.2).
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T19. Khong con cot hay bang nao giu mat khau, khoa yeu to thu hai, ma du phong cua can bo -> phai ra 0 dong'
SELECT table_schema, table_name, column_name FROM information_schema.columns
 WHERE table_schema = 'identity' AND table_name LIKE 'officer%'
   AND (column_name ~ '(password|secret|public_key|recovery|code_hash|failed_login|locked_until)'
        OR table_name IN ('officer_password_history', 'officer_recovery_code'));
\echo ''
\echo '### T20. Quan tri dat lai yeu to thu hai cua nguoi khac khong co xac nhan cua lanh dao -> phai BI CHAN (chk_osf_reset_confirmed); co xac nhan -> THANH CONG'
INSERT INTO identity.officer (username, full_name, email, unit_name, external_id)
VALUES ('cb-9004','Vo Van E','cb9004@example.invalid','So Nong nghiep va Moi truong','gia-lap-sub-9004'),
       ('cb-9005','Dang Thi G','cb9005@example.invalid','Chi nhanh khu vuc I','gia-lap-sub-9005');
INSERT INTO identity.officer_second_factor (officer_id, method, status, credential_ref, enrolled_at, revoked_at, revoked_by_officer_id, revoke_reason)
SELECT o.id, 'totp', 'revoked', 'kc-cred-gia-lap-1', now(), now(), a.id, 'Mat thiet bi'
  FROM identity.officer o, identity.officer a WHERE o.username = 'cb-9003' AND a.username = 'cb-9004';
INSERT INTO identity.officer_second_factor (officer_id, method, status, credential_ref, enrolled_at, revoked_at, revoked_by_officer_id, revoke_reason, leader_confirmed_by, leader_confirmed_at)
SELECT o.id, 'totp', 'revoked', 'kc-cred-gia-lap-2', now(), now(), a.id, 'Mat thiet bi', l.id, now()
  FROM identity.officer o, identity.officer a, identity.officer l
 WHERE o.username = 'cb-9003' AND a.username = 'cb-9004' AND l.username = 'cb-9005';
SELECT credential_ref, status, leader_confirmed_by IS NOT NULL AS co_xac_nhan FROM identity.officer_second_factor ORDER BY credential_ref;
\echo ''
\echo '### T21. outbox_event mang vo su kien; blockchain.audit_log nhan trung cung su kien -> lan hai phai BI CHAN (uq_audit_source_event)'
INSERT INTO "transaction".outbox_event (id, event_name, aggregate_type, aggregate_id, occurred_at, actor_kind, actor_id, actor_label, request_id, payload)
VALUES ('00000000-0000-0000-0000-00000000e001','audit.entry_recorded','audit_log','00000000-0000-0000-0000-00000000f001',
        '2026-12-10 09:00:00+07','officer','00000000-0000-0000-0000-00000000c001','Can bo gia lap','req-gia-lap-1','{}');
INSERT INTO land_parcel.integration_outbox_event (event_name, aggregate_type, aggregate_id, occurred_at, actor_kind, actor_label, payload)
VALUES ('integration.degraded','integration_endpoint','ilis', now(), 'system', 'integration-gateway', '{}');
INSERT INTO blockchain.audit_log (id, occurred_at, category, action_code, action_label, actor_kind, actor_label, source_service, source_event_id, record_hash)
VALUES ('00000000-0000-0000-0000-00000000f001','2026-12-10 09:00:00+07','case_decision','case.approve','Duyet ho so gia lap','officer','Can bo gia lap',
        'transaction-service','00000000-0000-0000-0000-00000000e001', sha256('gia-lap'::bytea));
INSERT INTO blockchain.audit_log (id, occurred_at, category, action_code, action_label, actor_kind, actor_label, source_service, source_event_id, record_hash)
VALUES ('00000000-0000-0000-0000-00000000f002','2026-12-10 09:00:00+07','case_decision','case.approve','Duyet ho so gia lap','officer','Can bo gia lap',
        'transaction-service','00000000-0000-0000-0000-00000000e001', sha256('gia-lap'::bytea));
SELECT aggregate_type, aggregate_id, actor_kind FROM land_parcel.integration_outbox_event;
SELECT count(*) AS so_dong_audit FROM blockchain.audit_log WHERE source_event_id = '00000000-0000-0000-0000-00000000e001';

-- -----------------------------------------------------------------------------
-- T22–T25: ghi mốc không tắt được và cấu hình không xoá được (CLAUDE.md ràng buộc 6;
-- task T0.8). Câu SQL thuần ghi thẳng vào transaction.system_setting, không qua API.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T22. Khong con cong tac ghi moc. (a) khoa ten nhom so cai ngoai 4 khoa cho phep, cot anchor...enabl, dong value_type lech kieu that -> 0 dong. (b) 9 lenh dung lai cong tac hoac lach kieu -> deu BI CHAN'
SELECT 'system_setting' AS noi, key AS ten FROM "transaction".system_setting
 WHERE key ~* '(anchor|ledger|blockchain|chain|besu|ndachain|merkle|notar|tsa|timestamp)'
   AND key NOT IN ('anchor_batch_interval_seconds', 'anchor_immediate',
                   'ledger_primary_network', 'ledger_secondary_network')
UNION ALL
SELECT 'system_setting lech kieu', key FROM "transaction".system_setting
 WHERE NOT (value_type = jsonb_typeof(value)
            OR (value_type IN ('integer', 'decimal') AND jsonb_typeof(value) = 'number')
            OR (value_type IN ('string', 'enum') AND jsonb_typeof(value) = 'string')
            OR (key = 'two_level_approval_vnd' AND value = 'null'::jsonb))
UNION ALL
SELECT table_schema || '.' || table_name, column_name FROM information_schema.columns
 WHERE column_name ILIKE '%anchor%enabl%';
SELECT key, value, value_type, is_editable FROM "transaction".system_setting
 WHERE key ~* '(anchor|ledger)' ORDER BY key;
-- Ca tái hiện L1b (reports/V0-lan-2.md) và biến thể: mỗi lệnh phải BI CHAN.
-- 1. Giá trị boolean khai nhãn string (L1b nguyên văn)
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name, is_editable)
VALUES ('anchor_enabled', 'false', 'string', 'automation', 'Khoi phuc cong tac', true);
-- 2. Công tắc dạng số 0 khai integer
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('anchor_enabled', '0', 'integer', 'automation', 'Cong tac so');
-- 3. Công tắc dạng enum "off"
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('anchor_mode', '"off"', 'enum', 'automation', 'Cong tac enum');
-- 4. Tên khác nhóm sổ cái, boolean
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('blockchain_enabled', 'false', 'boolean', 'automation', 'Cong tac ten khac');
-- 5. Tên ledger, boolean
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('ledger_write_on', 'false', 'boolean', 'automation', 'Cong tac gia lap');
-- 6. Khoá ngoài nhóm sổ cái nhưng lệch kiểu (luật chung value_type khớp kiểu thật)
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('gia_lap_lech_kieu', 'false', 'string', 'automation', 'Lech kieu');
-- 7. Chu kỳ gom lô bằng 0, và đổi nhãn khoá này sang boolean
UPDATE "transaction".system_setting SET value = '0' WHERE key = 'anchor_batch_interval_seconds';
UPDATE "transaction".system_setting SET value = 'false', value_type = 'boolean' WHERE key = 'anchor_batch_interval_seconds';
-- 8. integer không nguyên
UPDATE "transaction".system_setting SET value = '1.5' WHERE key = 'sla_step2_receive_days';
SELECT count(*) AS so_khoa_cau_hinh FROM "transaction".system_setting;
\echo ''
\echo '### T23. anchor_immediate: dat [] -> BI CHAN; bo legal_data_change -> BI CHAN; dat kieu object -> BI CHAN; bo privacy_request_decision (T4.C1) -> BI CHAN; tap bat buoc -> THANH CONG (rollback)'
UPDATE "transaction".system_setting SET value = '[]' WHERE key = 'anchor_immediate';
UPDATE "transaction".system_setting SET value = '["case_approval","case_rejection"]' WHERE key = 'anchor_immediate';
UPDATE "transaction".system_setting SET value = '{"case_approval":1,"case_rejection":1,"legal_data_change":1}' WHERE key = 'anchor_immediate';
UPDATE "transaction".system_setting SET value = '["case_approval","case_rejection","legal_data_change","restriction_add"]' WHERE key = 'anchor_immediate';
BEGIN;
UPDATE "transaction".system_setting SET value = '["case_approval","case_rejection","legal_data_change","privacy_request_decision","restriction_add"]' WHERE key = 'anchor_immediate';
SELECT key, value FROM "transaction".system_setting WHERE key = 'anchor_immediate';
ROLLBACK;
\echo ''
\echo '### T24. anchor_immediate: DELETE -> BI CHAN; doi is_editable -> BI CHAN; doi key -> BI CHAN; TRUNCATE ... CASCADE -> BI CHAN'
DELETE FROM "transaction".system_setting WHERE key = 'anchor_immediate';
UPDATE "transaction".system_setting SET is_editable = false WHERE key = 'anchor_immediate';
UPDATE "transaction".system_setting SET key = 'anchor_immediate_cu' WHERE key = 'anchor_immediate';
SET client_min_messages TO warning;
TRUNCATE "transaction".system_setting CASCADE;
RESET client_min_messages;
SELECT key, value, is_editable FROM "transaction".system_setting WHERE key = 'anchor_immediate';
SELECT count(*) AS so_khoa_cau_hinh FROM "transaction".system_setting;
\echo ''
\echo '### T25. Moi dong is_editable = false: chuyen sang true -> BI CHAN; DELETE -> BI CHAN. Dong thuong: DELETE -> BI CHAN; sua gia tri -> THANH CONG (rollback)'
-- case_code_province_prefix là khoá nạp sẵn có is_editable = false (docs/03 mục 10.6).
UPDATE "transaction".system_setting SET is_editable = true WHERE key = 'case_code_province_prefix';
DELETE FROM "transaction".system_setting WHERE key = 'case_code_province_prefix';
DELETE FROM "transaction".system_setting WHERE key = 'auto_rebalance_load';
BEGIN;
UPDATE "transaction".system_setting SET value = '2' WHERE key = 'sla_step2_receive_days';
SELECT key, value FROM "transaction".system_setting WHERE key = 'sla_step2_receive_days';
ROLLBACK;
SELECT key, is_editable FROM "transaction".system_setting WHERE key IN ('case_code_province_prefix', 'auto_rebalance_load') ORDER BY key;

-- -----------------------------------------------------------------------------
-- T26–T27: danh mục hành chính có phiên bản (CLAUDE.md ràng buộc 2; task T0.8).
-- Dữ liệu giả lập: đơn vị GL-9001 là bản ghi lịch sử giả, không phải đơn vị thật.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T26. admin_unit: sua ten, cap, don vi cha, ranh gioi -> BI CHAN; DELETE -> BI CHAN; TRUNCATE ... CASCADE -> BI CHAN'
INSERT INTO land_parcel.admin_unit (code, name, short_code, level, parent_code, status, valid_from, legal_basis)
VALUES ('GL-9001', 'Phuong gia lap', 'GA', 'ward', '92', 'active', '2020-01-01', 'Gia lap kiem thu');
UPDATE land_parcel.admin_unit SET name = 'Ten khac' WHERE code = 'GL-9001';
UPDATE land_parcel.admin_unit SET level = 'commune' WHERE code = 'GL-9001';
UPDATE land_parcel.admin_unit SET parent_code = NULL WHERE code = 'GL-9001';
UPDATE land_parcel.admin_unit SET boundary = ST_Multi(ST_MakeEnvelope(105.7, 10.0, 105.8, 10.1, 4326)) WHERE code = 'GL-9001';
DELETE FROM land_parcel.admin_unit WHERE code = 'GL-9001';
SET client_min_messages TO warning;  -- bỏ 30 dòng NOTICE "truncate cascades"
TRUNCATE land_parcel.admin_unit CASCADE;
RESET client_min_messages;
SELECT code, name, level, parent_code, status, valid_to, boundary IS NULL AS chua_co_ranh_gioi FROM land_parcel.admin_unit ORDER BY code;
\echo ''
\echo '### T27. admin_unit: dong hieu luc (status merged, valid_to) -> THANH CONG; mo lai hoac doi ngay -> BI CHAN; quay ve active hoac sang dissolved -> BI CHAN'
UPDATE land_parcel.admin_unit SET status = 'merged', valid_to = '2025-07-01' WHERE code = 'GL-9001';
UPDATE land_parcel.admin_unit SET valid_to = NULL WHERE code = 'GL-9001';
UPDATE land_parcel.admin_unit SET valid_to = '2025-08-01' WHERE code = 'GL-9001';
UPDATE land_parcel.admin_unit SET status = 'active' WHERE code = 'GL-9001';
UPDATE land_parcel.admin_unit SET status = 'dissolved' WHERE code = 'GL-9001';
SELECT code, status, valid_from, valid_to FROM land_parcel.admin_unit WHERE code = 'GL-9001';

-- -----------------------------------------------------------------------------
-- T28–T37: tài khoản theo service, chính sách hàng, ghi nhận V0 lần 3 (task T1.C1).
-- Chạy DƯỚI VAI TRÒ ỨNG DỤNG bằng SET SESSION AUTHORIZATION svc_<service> (phiên mang đúng danh tính tài khoản service), không phải siêu người dùng:
-- siêu người dùng bỏ qua chính sách hàng, nên phép thử chạy bằng postgres không chứng
-- minh được gì. Biến phiên đặt bằng SET (mức phiên) để một lệnh BI CHAN không làm hỏng
-- giao dịch của các lệnh sau; ứng dụng thật dùng set_config(..., true) mỗi giao dịch.
-- Dữ liệu giả lập: hai phường GL-9101 (A), GL-9102 (B), không phải đơn vị thật; mã cán bộ,
-- mã công dân là uuid giả.
-- -----------------------------------------------------------------------------
\set xoa_ngu_canh 'RESET SESSION AUTHORIZATION; RESET ALL;'
\set can_bo_a 'SET app.actor_kind = ''officer''; SET app.actor_id = ''00000000-0000-0000-0000-0000000b0a01''; SET app.roles = ''{receiving_officer}''; SET app.admin_unit_codes = ''{GL-9101}''; SET app.city_wide = ''off''; SET app.can_view_case_content = ''on'';'

INSERT INTO land_parcel.admin_unit (code, name, short_code, level, parent_code, status, valid_from, legal_basis)
VALUES ('GL-9101', 'Phuong A gia lap', 'GB', 'ward', '92', 'active', '2025-07-01', 'Gia lap kiem thu'),
       ('GL-9102', 'Xa B gia lap', 'GC', 'commune', '92', 'active', '2025-07-01', 'Gia lap kiem thu');
INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, land_type_code, area_m2, term_type)
VALUES ('00000000-0000-0000-0000-00000000a011','GIA-LAP-11','911','001','GL-9101','ODT',150.00,'indefinite'),
       ('00000000-0000-0000-0000-00000000a012','GIA-LAP-12','912','001','GL-9102','ODT',180.00,'indefinite');
-- Hồ sơ xã A do công dân Y lập; hồ sơ xã B nháp; hồ sơ địa bàn tạm gắn B, ứng viên {B, A} (AC-002).
INSERT INTO shared.transaction_case (id, case_code, case_type, state, parcel_id, admin_unit_code, created_by_citizen_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','CT-GL-911-001','transfer','received','00000000-0000-0000-0000-00000000a011','GL-9101','00000000-0000-0000-0000-0000000c0001');
INSERT INTO shared.transaction_case (id, case_code, case_type, state, parcel_id, admin_unit_code, publish_listing)
VALUES ('00000000-0000-0000-0000-00000000ca12','CT-GL-912-001','gift','draft','00000000-0000-0000-0000-00000000a012','GL-9102', false);
INSERT INTO shared.transaction_case (id, case_code, case_type, state, parcel_id, admin_unit_code, publish_listing,
                                     admin_unit_provisional, admin_unit_candidate_codes)
VALUES ('00000000-0000-0000-0000-00000000ca13','CT-GL-912-002','lease','draft','00000000-0000-0000-0000-00000000a012','GL-9102', false,
        true, '{GL-9102,GL-9101}');
INSERT INTO "transaction".case_party (case_id, role, citizen_id, full_name)
VALUES ('00000000-0000-0000-0000-00000000ca11','transferor','00000000-0000-0000-0000-0000000c0001','Nguoi gia lap Y'),
       ('00000000-0000-0000-0000-00000000ca12','donor',NULL,'Nguoi gia lap Z');
INSERT INTO "transaction".listing (case_id, parcel_id, admin_unit_code, land_type_code, title, address_display, area_m2, price_vnd, price_per_m2, status, published_at)
VALUES ('00000000-0000-0000-0000-00000000ca11','00000000-0000-0000-0000-00000000a011','GL-9101','ODT','Tin gia lap','Phuong A gia lap',150.00,1500000000,10000000,'published','2026-12-10 09:00:00+07');
INSERT INTO land_parcel.certificate (parcel_id, certificate_no)
VALUES ('00000000-0000-0000-0000-00000000a011','GL-GCN-11'), ('00000000-0000-0000-0000-00000000a012','GL-GCN-12');
INSERT INTO land_parcel.parcel_owner (parcel_id, full_name, citizen_id)
VALUES ('00000000-0000-0000-0000-00000000a011','Nguoi gia lap Y','00000000-0000-0000-0000-0000000c0001'),
       ('00000000-0000-0000-0000-00000000a012','Nguoi gia lap Z',NULL);
INSERT INTO land_parcel.parcel_restriction (parcel_id, document_no, restriction_type, issuing_authority, effective_from, source)
VALUES ('00000000-0000-0000-0000-00000000a012','GL-NC-12','seizure','Co quan gia lap','2026-01-01','ilis_sync');
INSERT INTO document.case_document (case_id, document_type_code, file_name, storage_key, mime_type, size_bytes, sha256)
VALUES ('00000000-0000-0000-0000-00000000ca11','certificate_scan','gia-lap.pdf','gia-lap/1','application/pdf',10, sha256('gia-lap'::bytea));

\echo ''
\echo '### T28. Can bo xa A (svc_transaction): thay ho so A va ho so dia ban tam co A la ung vien, KHONG thay ho so B; ben tham gia cua B 0 dong; sua ho so B -> UPDATE 0; tao ho so o B -> phai BI CHAN (chinh sach hang)'
SET SESSION AUTHORIZATION svc_transaction;
:can_bo_a
SELECT case_code, admin_unit_code, admin_unit_provisional FROM shared.transaction_case
 WHERE case_code LIKE 'CT-GL-91%' ORDER BY case_code;
SELECT count(*) AS ben_tham_gia_cua_b FROM "transaction".case_party
 WHERE case_id = '00000000-0000-0000-0000-00000000ca12';
UPDATE shared.transaction_case SET partial_description = NULL WHERE case_code = 'CT-GL-912-001';
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing)
VALUES ('CT-GL-912-003','gift','draft','00000000-0000-0000-0000-00000000a012','GL-9102', false);
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_land_parcel;
:can_bo_a
SELECT parcel_code FROM shared.land_parcel WHERE parcel_code LIKE 'GIA-LAP-1_' ORDER BY 1;
SELECT certificate_no FROM land_parcel.certificate WHERE certificate_no LIKE 'GL-GCN-%' ORDER BY 1;
SELECT count(*) AS ngan_chan_cua_b FROM land_parcel.parcel_restriction WHERE document_no = 'GL-NC-12';
:xoa_ngu_canh

\echo ''
\echo '### T29. Thieu bien phien (dong mac dinh): moi bang co chinh sach hang -> 0 dong'
SET SESSION AUTHORIZATION svc_transaction;
SELECT (SELECT count(*) FROM shared.transaction_case) AS ho_so,
       (SELECT count(*) FROM shared.land_parcel) AS thua,
       (SELECT count(*) FROM "transaction".case_party) AS ben,
       (SELECT count(*) FROM "transaction".listing) AS tin,
       (SELECT count(*) FROM "transaction".complaint) AS khieu_nai,
       (SELECT count(*) FROM "transaction".escrow_deposit) AS coc;
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_land_parcel;
SELECT (SELECT count(*) FROM shared.land_parcel) AS thua,
       (SELECT count(*) FROM land_parcel.certificate) AS gcn,
       (SELECT count(*) FROM land_parcel.parcel_owner) AS chu,
       (SELECT count(*) FROM land_parcel.parcel_restriction) AS ngan_chan;
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) AS giay_to FROM document.case_document;
:xoa_ngu_canh

\echo ''
\echo '### T30. system_admin, du gan sai pham vi toan thanh pho va co xem noi dung: 0 dong noi dung ho so (rang buoc 9)'
SET app.actor_kind = 'officer';
SET app.actor_id = '00000000-0000-0000-0000-0000000b0ad1';
SET app.roles = '{system_admin}';
SET app.admin_unit_codes = '{GL-9101,GL-9102}';
SET app.city_wide = 'on';
SET app.can_view_case_content = 'on';
SET SESSION AUTHORIZATION svc_transaction;
SELECT (SELECT count(*) FROM shared.transaction_case) AS ho_so,
       (SELECT count(*) FROM shared.land_parcel) AS thua,
       (SELECT count(*) FROM "transaction".case_party) AS ben,
       (SELECT count(*) FROM "transaction".listing WHERE status <> 'published') AS tin_chua_cong_bo,
       (SELECT count(*) FROM "transaction".complaint) AS khieu_nai;
RESET SESSION AUTHORIZATION;
SET SESSION AUTHORIZATION svc_land_parcel;
SELECT (SELECT count(*) FROM shared.land_parcel) AS thua,
       (SELECT count(*) FROM land_parcel.certificate) AS gcn,
       (SELECT count(*) FROM land_parcel.parcel_owner) AS chu,
       (SELECT count(*) FROM land_parcel.parcel_restriction) AS ngan_chan;
RESET SESSION AUTHORIZATION;
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) AS giay_to FROM document.case_document;
:xoa_ngu_canh

\echo ''
\echo '### T31. Tai khoan ung dung khong doc duoc schema cua service khac -> 5 lenh deu BI CHAN (permission denied)'
SET SESSION AUTHORIZATION svc_pricing;
SELECT count(*) FROM "transaction".system_setting;
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_land_parcel;
SELECT count(*) FROM shared.transaction_case;
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_transaction;
SELECT count(*) FROM identity.citizen;
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_integration_gateway;
SELECT count(*) FROM land_parcel.parcel_owner;
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) FROM blockchain.audit_log;
:xoa_ngu_canh

\echo ''
\echo '### T32. Tai khoan ung dung khong vuot quyen: (a) thuoc tinh vai tro va chu so huu -> 0 dong; (b) 8 lenh deu BI CHAN: session_replication_role, tat RLS, tat trigger, go rang buoc, row_security off, TRUNCATE, UPDATE nhat ky bat bien, SET ROLE gddd_owner'
SELECT r.rolname, r.rolsuper, r.rolbypassrls, r.rolcreaterole, r.rolcreatedb, r.rolreplication
  FROM pg_roles r
 WHERE r.rolname LIKE 'svc\_%'
   AND (r.rolsuper OR r.rolbypassrls OR r.rolcreaterole OR r.rolcreatedb OR r.rolreplication
        OR EXISTS (SELECT 1 FROM pg_class c WHERE c.relowner = r.oid)
        OR EXISTS (SELECT 1 FROM pg_auth_members m JOIN pg_roles g ON g.oid = m.roleid
                    WHERE m.member = r.oid AND g.rolname IN ('gddd_owner', 'gddd_integrity')));
SET SESSION AUTHORIZATION svc_transaction;
SET session_replication_role = replica;
ALTER TABLE shared.transaction_case DISABLE ROW LEVEL SECURITY;
ALTER TABLE "transaction".system_setting DISABLE TRIGGER ALL;
ALTER TABLE "transaction".system_setting DROP CONSTRAINT chk_setting_ledger_keys_allowlist;
:can_bo_a
SET row_security = off;
SELECT count(*) FROM shared.transaction_case;
TRUNCATE "transaction".outbox_event;
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_blockchain;
UPDATE blockchain.audit_log SET action_label = 'sua' WHERE source_event_id = '00000000-0000-0000-0000-00000000e001';
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_transaction;
SET ROLE gddd_owner;
:xoa_ngu_canh

\echo ''
\echo '### T33. G1, G2: khoa cau hinh gia dang (chu Kirin, dau cach) -> BI CHAN (chk_setting_key_format); tsa_enabled, timestamping_enabled -> BI CHAN (chk_setting_ledger_keys_allowlist); con 34 khoa'
SET SESSION AUTHORIZATION svc_transaction;
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES (U&'\0430nchor_enabled', 'false', 'boolean', 'automation', 'Kirin');
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('anc hor_enabled', 'false', 'boolean', 'automation', 'Dau cach');
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('tsa_enabled', 'false', 'boolean', 'automation', 'Tat TSA');
INSERT INTO "transaction".system_setting (key, value, value_type, group_code, name)
VALUES ('timestamping_enabled', 'false', 'boolean', 'automation', 'Tat dau thoi gian');
SELECT count(*) AS so_khoa_cau_hinh, count(*) FILTER (WHERE key !~ '^[a-z][a-z0-9_]*$') AS khoa_sai_dang
  FROM "transaction".system_setting;
:xoa_ngu_canh

\echo ''
\echo '### T34. Duong cong khai: gddd_public_read doc hai view (1 tin, 2 thua gia lap); khong co app.actor_kind -> 0 dong; doc bang goc -> 2 lenh BI CHAN'
SET SESSION AUTHORIZATION svc_transaction;
SET ROLE gddd_public_read;
SELECT count(*) AS tin_khi_thieu_bien FROM "transaction".public_listing;
SET app.actor_kind = 'public';
SELECT title, price_vnd, contact_phone_masked FROM "transaction".public_listing;
SELECT parcel_code, admin_unit_code, area_m2 FROM shared.public_land_parcel WHERE parcel_code LIKE 'GIA-LAP-1_' ORDER BY 1;
SELECT count(*) FROM "transaction".listing;
SELECT count(*) FROM shared.land_parcel;
:xoa_ngu_canh

\echo ''
\echo '### T35. Cong dan: Y thay ho so minh lap va ben tham gia; X khong thay; X lap ho so dung ten Y -> BI CHAN (chinh sach hang); X mo the chap tren thua dang co chuyen nhuong cua Y ma X khong thay -> BI CHAN boi ma tran (ham SECURITY DEFINER)'
SET SESSION AUTHORIZATION svc_transaction;
SET app.actor_kind = 'citizen';
SET app.actor_id = '00000000-0000-0000-0000-0000000c0001';
SELECT case_code, (SELECT count(*) FROM "transaction".case_party p WHERE p.case_id = c.id) AS so_ben
  FROM shared.transaction_case c WHERE case_code LIKE 'CT-GL-91%';
SET app.actor_id = '00000000-0000-0000-0000-0000000c0002';
SELECT count(*) AS ho_so_x_thay FROM shared.transaction_case;
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing, created_by_citizen_id)
VALUES ('CT-GL-911-002','gift','draft','00000000-0000-0000-0000-00000000a011','GL-9101', false, '00000000-0000-0000-0000-0000000c0001');
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing, created_by_citizen_id)
VALUES ('CT-GL-911-003','mortgage','received','00000000-0000-0000-0000-00000000a011','GL-9101', false, '00000000-0000-0000-0000-0000000c0002');
:xoa_ngu_canh

\echo ''
\echo '### T36. Dia ban tam (AC-002): danh sach ung vien khong chua admin_unit_code -> BI CHAN (chk_case_provisional_unit)'
INSERT INTO shared.transaction_case (case_code, case_type, state, parcel_id, admin_unit_code, publish_listing,
                                     admin_unit_provisional, admin_unit_candidate_codes)
VALUES ('CT-GL-912-004','lease','draft','00000000-0000-0000-0000-00000000a012','GL-9102', false, true, '{GL-9101,GL-9001}');

\echo ''
\echo '### T37. outbox_event.traceparent: sai dang W3C -> BI CHAN (chk_outbox_traceparent); dung dang -> THANH CONG'
INSERT INTO "transaction".outbox_event (event_name, aggregate_type, aggregate_id, occurred_at, actor_kind, actor_label, traceparent, payload)
VALUES ('case.state_changed','transaction_case','00000000-0000-0000-0000-00000000ca11','2026-12-10 09:00:00+07','system','gia-lap','khong-phai-traceparent','{}');
INSERT INTO "transaction".outbox_event (event_name, aggregate_type, aggregate_id, occurred_at, actor_kind, actor_label, traceparent, payload)
VALUES ('case.state_changed','transaction_case','00000000-0000-0000-0000-00000000ca11','2026-12-10 09:00:00+07','system','gia-lap',
        '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01','{}');
SELECT traceparent FROM "transaction".outbox_event WHERE traceparent IS NOT NULL;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T38–T40: view công khai cho hình học, hàng đợi lỗi đồng bộ và biên nhận webhook, tài
-- khoản Debezium (task T1.C5). Hình học giả lập, không phải ranh giới thật.
-- -----------------------------------------------------------------------------
INSERT INTO land_parcel.parcel_geometry (parcel_id, geom, centroid)
VALUES ('00000000-0000-0000-0000-00000000a011',
        ST_Multi(ST_GeomFromText('POLYGON((105.70 10.00,105.701 10.00,105.701 10.001,105.70 10.001,105.70 10.00))', 4326)),
        ST_SetSRID(ST_MakePoint(105.7005, 10.0005), 4326));

\echo ''
\echo '### T38. View cong khai hinh hoc: dung 3 cot (parcel_id, geom, centroid) va 9 cot ranh gioi; gddd_public_read thieu bien -> 0 dong; actor_kind = public -> 1 thua, 2 phuong xa gia lap co valid_from; doc bang goc parcel_geometry, admin_unit -> 2 lenh BI CHAN'
SELECT table_name, string_agg(column_name, ',' ORDER BY ordinal_position) AS cot
  FROM information_schema.columns
 WHERE table_schema = 'land_parcel' AND table_name IN ('public_parcel_geometry', 'public_admin_unit')
 GROUP BY table_name ORDER BY table_name;
SET SESSION AUTHORIZATION svc_land_parcel;
SET ROLE gddd_public_read;
SELECT count(*) AS hinh_hoc_khi_thieu_bien FROM land_parcel.public_parcel_geometry;
SET app.actor_kind = 'public';
SELECT parcel_id, ST_GeometryType(geom) AS kieu FROM land_parcel.public_parcel_geometry;
SELECT code, level, valid_from, valid_to FROM land_parcel.public_admin_unit WHERE code LIKE 'GL-91%' ORDER BY code;
SELECT count(*) FROM land_parcel.parcel_geometry;
SELECT count(*) FROM land_parcel.admin_unit;
:xoa_ngu_canh

\echo ''
\echo '### T39. svc_integration_gateway: hai loi cung loai cua hai thua chua co tren san (ilis_parcel_id khac nhau) -> 2 dong rieng; lap lai thua thu nhat -> BI CHAN (uq_sync_error_target); webhook trung tham chieu -> BI CHAN (uq_webhook_receipt_ref); webhook tu nhan chua che -> BI CHAN (chk_iwr_masking)'
SET SESSION AUTHORIZATION svc_integration_gateway;
-- Từ T2.C2 sync_error_queue có chính sách hàng: bộ đồng bộ ghi dưới phiên system (land_parcel V008).
SET app.actor_kind = 'system';
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id)
VALUES ('ilis', 'e_mismatch_owner', 'Lech chu su dung gia lap', 'GL-ILIS-001'),
       ('ilis', 'e_mismatch_owner', 'Lech chu su dung gia lap', 'GL-ILIS-002');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id)
VALUES ('ilis', 'e_mismatch_owner', 'Lech chu su dung gia lap lan hai', 'GL-ILIS-001');
SELECT ilis_parcel_id, occurrence_count FROM land_parcel.sync_error_queue
 WHERE ilis_parcel_id LIKE 'GL-ILIS-%' ORDER BY 1;
INSERT INTO land_parcel.integration_webhook_receipt (endpoint_code, webhook_ref, payload_masked)
VALUES ('ilis', 'GL-WH-001', '{"parcel_ref": "***"}');
INSERT INTO land_parcel.integration_webhook_receipt (endpoint_code, webhook_ref, payload_masked)
VALUES ('ilis', 'GL-WH-001', '{"parcel_ref": "***"}');
INSERT INTO land_parcel.integration_webhook_receipt (endpoint_code, webhook_ref, payload_masked, masking_applied)
VALUES ('ilis', 'GL-WH-002', '{"parcel_ref": "***"}', false);
SELECT webhook_ref, masking_applied FROM land_parcel.integration_webhook_receipt ORDER BY 1;
:xoa_ngu_canh

\echo ''
\echo '### T40. gddd_cdc: (a) NOLOGIN, REPLICATION, BYPASSRLS, khong SUPERUSER, khong la thanh vien vai tro nao; publication 16 bang, khong outbox_event, citizen, case_party, parcel_owner; (b) doc transaction_case khong dat bien phien -> thay du 3 ho so gia lap (lan chup dau); (c) ghi land_parcel, doc identity.citizen -> 2 lenh BI CHAN'
SELECT rolcanlogin, rolreplication, rolbypassrls, rolsuper,
       (SELECT count(*) FROM pg_auth_members m WHERE m.member = r.oid) AS so_vai_tro_cha
  FROM pg_roles r WHERE rolname = 'gddd_cdc';
SELECT count(*) AS so_bang,
       count(*) FILTER (WHERE tablename IN ('outbox_event', 'citizen', 'case_party', 'parcel_owner')) AS bang_cam
  FROM pg_publication_tables WHERE pubname = 'gddd_cdc_publication';
SET SESSION AUTHORIZATION gddd_cdc;
SELECT count(*) AS ho_so_gia_lap FROM shared.transaction_case WHERE case_code LIKE 'CT-GL-91%';
UPDATE shared.land_parcel SET area_m2 = area_m2 WHERE parcel_code = 'GIA-LAP-11';
SELECT count(*) FROM identity.citizen;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T41: đường công khai hình học dùng được chỉ mục GiST mà không lộ dữ liệu (task T1.C8).
-- Kế hoạch đo với enable_seqscan = off (như T1.9b) vì bảng kiểm thử chỉ vài dòng, planner
-- tự chọn quét tuần tự khi rẻ hơn; điều cần chứng minh là chỉ mục DÙNG ĐƯỢC (điều kiện đẩy
-- được vào). Mỗi khối DO in dòng kế hoạch có tên chỉ mục rồi RAISE EXCEPTION nếu thiếu, nên
-- kết quả hỏng làm lệch số ERROR kỳ vọng.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T41. (a) security_barrier: giu o public_parcel_geometry, bo o public_admin_unit va shared.public_land_parcel (hai view khong WHERE, bang nen admin_unit khong co chinh sach hang, land_parcel FORCE RLS)'
SELECT n.nspname || '.' || c.relname AS view_cong_khai,
       coalesce(c.reloptions::text, '{}') AS tuy_chon,
       pg_get_viewdef(c.oid) ~* '\mwhere\M' AS co_where
  FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
 WHERE (n.nspname, c.relname) IN (('land_parcel','public_parcel_geometry'), ('land_parcel','public_admin_unit'),
                                  ('shared','public_land_parcel'))
 ORDER BY 1;
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = 'land_parcel.public_parcel_geometry'::regclass
                  AND 'security_barrier=true' = ANY (reloptions)) THEN
    RAISE EXCEPTION 'T41a: public_parcel_geometry phai giu security_barrier (view tu loc dong bang JOIN)';
  END IF;
  -- View đã bỏ barrier thì không được tự lọc dòng: không WHERE, không JOIN (chỉ một bảng nền).
  IF EXISTS (SELECT 1 FROM pg_class c
              WHERE c.oid IN ('land_parcel.public_admin_unit'::regclass, 'shared.public_land_parcel'::regclass)
                AND NOT coalesce('security_barrier=true' = ANY (c.reloptions), false)
                AND (pg_get_viewdef(c.oid) ~* '\m(where|join)\M'
                     OR (SELECT count(DISTINCT d.refobjid) FROM pg_depend d JOIN pg_rewrite r ON r.oid = d.objid
                          WHERE r.ev_class = c.oid AND d.refobjid <> c.oid AND d.classid = 'pg_rewrite'::regclass
                            AND d.refclassid = 'pg_class'::regclass) <> 1)) THEN
    RAISE EXCEPTION 'T41a: view cong khai khong security_barrier ma tu loc dong (WHERE/JOIN) -> phai bat lai security_barrier';
  END IF;
  IF (SELECT relrowsecurity FROM pg_class WHERE oid = 'land_parcel.admin_unit'::regclass)
     OR NOT (SELECT relforcerowsecurity FROM pg_class WHERE oid = 'shared.land_parcel'::regclass) THEN
    RAISE EXCEPTION 'T41a: gia dinh doi: admin_unit co chinh sach hang hoac shared.land_parcel khong FORCE RLS -> xem lai security_barrier';
  END IF;
  RAISE NOTICE 'T41a dat';
END $$;

\echo ''
\echo '### T41. (b) Than ham public_parcel_geometry_in_bbox, chay duoi chu ham gddd_owner (chiu chinh sach hang vi FORCE), actor_kind = public -> idx_parcel_geom va land_parcel_pkey'
SET app.actor_kind = 'public';
DO $$
DECLARE
  dong text;
  thay_geom boolean := false;
  thay_pkey boolean := false;
  co_dk_khung boolean := false;
BEGIN
  SET LOCAL ROLE gddd_owner;
  SET LOCAL enable_seqscan = off;
  SET LOCAL search_path = pg_catalog, public;
  FOR dong IN EXECUTE 'EXPLAIN (COSTS OFF) '
      || (SELECT prosrc FROM pg_proc WHERE oid = 'land_parcel.public_parcel_geometry_in_bbox(geometry)'::regprocedure)
      USING ST_MakeEnvelope(105.69, 9.99, 105.71, 10.01, 4326) LOOP
    IF dong ~ 'idx_parcel_geom' THEN thay_geom := true; RAISE NOTICE 'ke hoach: %', btrim(regexp_replace(dong, '^\s*->\s*', '')); END IF;
    IF dong ~ 'land_parcel_pkey' THEN thay_pkey := true; RAISE NOTICE 'ke hoach: %', btrim(regexp_replace(dong, '^\s*->\s*', '')); END IF;
    IF dong ~ 'Index Cond: \(geom && ' THEN co_dk_khung := true; END IF;
  END LOOP;
  IF NOT (thay_geom AND thay_pkey AND co_dk_khung) THEN
    RAISE EXCEPTION 'T41b: than ham khong dung idx_parcel_geom (%) / land_parcel_pkey (%) / Index Cond && (%)', thay_geom, thay_pkey, co_dk_khung;
  END IF;
END $$;
:xoa_ngu_canh

\echo ''
\echo '### T41. (c) svc_land_parcel SET ROLE gddd_public_read, actor_kind = public: && tren public_admin_unit -> idx_admin_unit_boundary; noi ket qua ham voi shared.public_land_parcel theo id -> land_parcel_pkey; ham tra 1 thua trong khung, 0 thua ngoai khung'
SET SESSION AUTHORIZATION svc_land_parcel;
SET ROLE gddd_public_read;
SET app.actor_kind = 'public';
SET enable_seqscan = off;
DO $$
DECLARE
  dong text;
  thay_ranh_gioi boolean := false;
  thay_pkey boolean := false;
  co_dk_khung boolean := false;
  co_subquery boolean := false;
BEGIN
  FOR dong IN EXECUTE 'EXPLAIN (COSTS OFF) SELECT code FROM land_parcel.public_admin_unit a WHERE a.boundary && $1'
      USING ST_MakeEnvelope(105.69, 9.99, 105.71, 10.01, 4326) LOOP
    IF dong ~ 'idx_admin_unit_boundary' THEN thay_ranh_gioi := true; RAISE NOTICE 'ke hoach: %', btrim(regexp_replace(dong, '^\s*->\s*', '')); END IF;
    IF dong ~ 'Index Cond: \(boundary && ' THEN co_dk_khung := true; END IF;
    IF dong ~ 'Subquery Scan' THEN co_subquery := true; END IF;
  END LOOP;
  FOR dong IN EXECUTE 'EXPLAIN (COSTS OFF) SELECT p.parcel_code FROM land_parcel.public_parcel_geometry_in_bbox($1) g '
                      'JOIN shared.public_land_parcel p ON p.id = g.parcel_id'
      USING ST_MakeEnvelope(105.69, 9.99, 105.71, 10.01, 4326) LOOP
    IF dong ~ 'land_parcel_pkey' THEN thay_pkey := true; RAISE NOTICE 'ke hoach: %', btrim(regexp_replace(dong, '^\s*->\s*', '')); END IF;
    IF dong ~ 'Subquery Scan' THEN co_subquery := true; END IF;
  END LOOP;
  -- Subquery Scan nghĩa là view không được gộp vào câu ngoài (còn barrier): điều kiện không đẩy vào được.
  IF NOT (thay_ranh_gioi AND co_dk_khung AND thay_pkey) OR co_subquery THEN
    RAISE EXCEPTION 'T41c: view cong khai khong dung chi muc: idx_admin_unit_boundary %, Index Cond && %, land_parcel_pkey %, Subquery Scan %',
      thay_ranh_gioi, co_dk_khung, thay_pkey, co_subquery;
  END IF;
END $$;
SELECT parcel_id, ST_GeometryType(geom) AS kieu
  FROM land_parcel.public_parcel_geometry_in_bbox(ST_MakeEnvelope(105.69, 9.99, 105.71, 10.01, 4326));
SELECT count(*) AS ngoai_khung
  FROM land_parcel.public_parcel_geometry_in_bbox(ST_MakeEnvelope(106.50, 10.50, 106.51, 10.51, 4326));
:xoa_ngu_canh

\echo ''
\echo '### T41. (d) Ham ro ri goi duoi gddd_public_read, thieu bien phien (chinh sach che moi thua): qua view hinh hoc, qua ham theo khung, qua public_land_parcel -> 0 dong, ham ro ri ghi nhan 0 lan goi'
-- Từ T2.C1 (QD-TEMP-01, common V004) PUBLIC không còn TEMP: gddd_public_read không tự tạo được
-- pg_temp.<hàm> (T42 kiểm). View vẫn phải an toàn trước người gọi có hàm rò rỉ, nên siêu người
-- dùng tạo hàm rò rỉ (plpgsql, SECURITY INVOKER, không leakproof, COST rất nhỏ để planner muốn
-- chạy trước) trong schema tạm của phép thử, cấp EXECUTE cho gddd_public_read, rồi gọi dưới
-- svc_land_parcel SET ROLE gddd_public_read. Với planner, hàm này giống hệt hàm pg_temp cũ.
CREATE SCHEMA kiem_thu_ro_ri;
CREATE TABLE kiem_thu_ro_ri.ro_ri_log (gia_tri text);
CREATE FUNCTION kiem_thu_ro_ri.ro_ri(g geometry) RETURNS boolean
LANGUAGE plpgsql COST 0.0000001 AS $$ BEGIN INSERT INTO kiem_thu_ro_ri.ro_ri_log VALUES (ST_AsText(g)); RETURN true; END $$;
CREATE FUNCTION kiem_thu_ro_ri.ro_ri_text(t text) RETURNS boolean
LANGUAGE plpgsql COST 0.0000001 AS $$ BEGIN INSERT INTO kiem_thu_ro_ri.ro_ri_log VALUES (t); RETURN true; END $$;
GRANT USAGE ON SCHEMA kiem_thu_ro_ri TO gddd_public_read;
GRANT INSERT ON kiem_thu_ro_ri.ro_ri_log TO gddd_public_read;
GRANT EXECUTE ON FUNCTION kiem_thu_ro_ri.ro_ri(geometry), kiem_thu_ro_ri.ro_ri_text(text) TO gddd_public_read;
SET SESSION AUTHORIZATION svc_land_parcel;
SET ROLE gddd_public_read;
SELECT count(*) AS qua_view FROM land_parcel.public_parcel_geometry WHERE kiem_thu_ro_ri.ro_ri(geom);
SELECT count(*) AS qua_ham
  FROM land_parcel.public_parcel_geometry_in_bbox(ST_MakeEnvelope(105.69, 9.99, 105.71, 10.01, 4326)) WHERE kiem_thu_ro_ri.ro_ri(geom);
SELECT count(*) AS qua_public_land_parcel FROM shared.public_land_parcel WHERE kiem_thu_ro_ri.ro_ri_text(parcel_code);
:xoa_ngu_canh
DO $$
BEGIN
  IF (SELECT count(*) FROM kiem_thu_ro_ri.ro_ri_log) <> 0 THEN
    RAISE EXCEPTION 'T41d: ham ro ri nhan duoc % gia tri cua dong bi che', (SELECT count(*) FROM kiem_thu_ro_ri.ro_ri_log);
  END IF;
  RAISE NOTICE 'T41d dat: ham ro ri nhan 0 gia tri';
END $$;
DROP SCHEMA kiem_thu_ro_ri CASCADE;

\echo ''
\echo '### T41. (e) svc_land_parcel khong SET ROLE goi public_parcel_geometry_in_bbox -> BI CHAN (chi gddd_public_read co EXECUTE)'
SET SESSION AUTHORIZATION svc_land_parcel;
SELECT count(*) FROM land_parcel.public_parcel_geometry_in_bbox(ST_MakeEnvelope(105.69, 9.99, 105.71, 10.01, 4326));
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T42: không tài khoản ứng dụng nào có TEMP trên cơ sở dữ liệu (task T2.C1, QD-TEMP-01,
-- db/common/migrations/V004__temp_privilege.sql). 3 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T42. (a) Khong vai tro gddd_* / svc_* nao co TEMP tren co so du lieu hien tai (PUBLIC da bi thu)'
SELECT r.rolname, has_database_privilege(r.rolname, current_database(), 'TEMPORARY') AS co_temp
  FROM pg_roles r
 WHERE r.rolname LIKE 'gddd\_%' OR r.rolname LIKE 'svc\_%'
 ORDER BY 1;
DO $$
DECLARE
  co text;
BEGIN
  SELECT string_agg(r.rolname, ', ' ORDER BY r.rolname) INTO co
    FROM pg_roles r
   WHERE (r.rolname LIKE 'gddd\_%' OR r.rolname LIKE 'svc\_%')
     AND NOT r.rolsuper
     AND has_database_privilege(r.rolname, current_database(), 'TEMPORARY');
  IF co IS NOT NULL THEN
    RAISE EXCEPTION 'T42a: vai tro con TEMP: %', co;
  END IF;
  RAISE NOTICE 'T42a dat: 0 vai tro ung dung co TEMP';
END $$;

\echo ''
\echo '### T42. (b) svc_land_parcel SET ROLE gddd_public_read: CREATE TEMP TABLE -> BI CHAN'
SET SESSION AUTHORIZATION svc_land_parcel;
SET ROLE gddd_public_read;
CREATE TEMP TABLE ro_ri_log (gia_tri text);
:xoa_ngu_canh

\echo ''
\echo '### T42. (c) svc_land_parcel SET ROLE gddd_public_read: CREATE FUNCTION pg_temp.ro_ri -> BI CHAN'
SET SESSION AUTHORIZATION svc_land_parcel;
SET ROLE gddd_public_read;
CREATE FUNCTION pg_temp.ro_ri(g geometry) RETURNS boolean
LANGUAGE plpgsql COST 0.0000001 AS $$ BEGIN RAISE NOTICE '%', ST_AsText(g); RETURN true; END $$;
:xoa_ngu_canh

\echo ''
\echo '### T42. (d) svc_transaction (khong SET ROLE): CREATE TEMP TABLE -> BI CHAN'
SET SESSION AUTHORIZATION svc_transaction;
CREATE TEMP TABLE tam (x int);
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T43: hai bên cùng hồ sơ tải cùng loại giấy tờ (task T2.C2, document V003). Chính sách
-- p_case_document_citizen giấu bản của bên kia; hàm case_document_version_head trả đầu chuỗi
-- phiên bản (không trả nội dung) nên bên sau đặt được version_no kế tiếp. Rút giấy tờ là
-- đặt withdrawn_at, không xoá, không bỏ rút. 5 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\set cong_dan_x 'SET app.actor_kind = ''citizen''; SET app.actor_id = ''00000000-0000-0000-0000-0000000c0001'';'
\set cong_dan_w 'SET app.actor_kind = ''citizen''; SET app.actor_id = ''00000000-0000-0000-0000-0000000c0002'';'
\echo ''
\echo '### T43. (a) Cong dan X tai v1 trich luc; cong dan W khong thay ban cua X nhung ham dau chuoi tra latest 1, next 2; W tai v2 -> THANH CONG'
SET SESSION AUTHORIZATION svc_document;
:cong_dan_x
INSERT INTO document.case_document (id, case_id, document_type_code, version_no, file_name, storage_key, mime_type, size_bytes, sha256, uploaded_by_citizen_id)
VALUES ('00000000-0000-0000-0000-0000000d0c01','00000000-0000-0000-0000-00000000ca11','cadastral_extract',1,'x.pdf','gia-lap/x','application/pdf',10, sha256('x'::bytea),'00000000-0000-0000-0000-0000000c0001');
RESET ALL;
:cong_dan_w
SELECT count(*) AS w_thay_ban_cua_x FROM document.case_document WHERE document_type_code = 'cadastral_extract';
SELECT latest_id, latest_version_no, next_version_no
  FROM document.case_document_version_head('00000000-0000-0000-0000-00000000ca11', 'cadastral_extract');
SELECT latest_id IS NULL AS chua_co, latest_version_no, next_version_no
  FROM document.case_document_version_head('00000000-0000-0000-0000-00000000ca11', 'death_certificate');
INSERT INTO document.case_document (id, case_id, document_type_code, version_no, supersedes_id, file_name, storage_key, mime_type, size_bytes, sha256, uploaded_by_citizen_id)
VALUES ('00000000-0000-0000-0000-0000000d0c02','00000000-0000-0000-0000-00000000ca11','cadastral_extract',2,'00000000-0000-0000-0000-0000000d0c01','w.pdf','gia-lap/w','application/pdf',10, sha256('w'::bytea),'00000000-0000-0000-0000-0000000c0002');
\echo ''
\echo '### T43. (b) W tinh version_no tu ban minh thay (1) nhu truoc T2.C2 -> BI CHAN (uq_case_document_version)'
INSERT INTO document.case_document (case_id, document_type_code, version_no, file_name, storage_key, mime_type, size_bytes, sha256, uploaded_by_citizen_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','cadastral_extract',1,'w2.pdf','gia-lap/w2','application/pdf',10, sha256('w2'::bytea),'00000000-0000-0000-0000-0000000c0002');
:xoa_ngu_canh
\echo ''
\echo '### T43. (c) svc_document goi ham dau chuoi khi khong co bien phien -> BI CHAN'
SET SESSION AUTHORIZATION svc_document;
SELECT * FROM document.case_document_version_head('00000000-0000-0000-0000-00000000ca11', 'cadastral_extract');
:xoa_ngu_canh
\echo ''
\echo '### T43. (d) svc_transaction goi ham dau chuoi cua document -> BI CHAN (khong co quyen)'
SET SESSION AUTHORIZATION svc_transaction;
:can_bo_a
SELECT * FROM document.case_document_version_head('00000000-0000-0000-0000-00000000ca11', 'cadastral_extract');
:xoa_ngu_canh
\echo ''
\echo '### T43. (e) W rut ban cua minh -> THANH CONG; W rut ban cua X -> UPDATE 0; W bo rut -> BI CHAN; X rut thieu nguoi rut -> BI CHAN'
SET SESSION AUTHORIZATION svc_document;
:cong_dan_w
UPDATE document.case_document SET withdrawn_at = '2026-12-13 10:00:00+07', withdrawn_by_citizen_id = '00000000-0000-0000-0000-0000000c0002'
 WHERE id = '00000000-0000-0000-0000-0000000d0c02';
UPDATE document.case_document SET withdrawn_at = '2026-12-13 10:00:00+07', withdrawn_by_citizen_id = '00000000-0000-0000-0000-0000000c0002'
 WHERE id = '00000000-0000-0000-0000-0000000d0c01';
UPDATE document.case_document SET withdrawn_at = NULL, withdrawn_by_citizen_id = NULL
 WHERE id = '00000000-0000-0000-0000-0000000d0c02';
RESET ALL;
:cong_dan_x
UPDATE document.case_document SET withdrawn_at = now() WHERE id = '00000000-0000-0000-0000-0000000d0c01';
:xoa_ngu_canh
SELECT id, version_no, withdrawn_at IS NOT NULL AS da_rut FROM document.case_document
 WHERE document_type_code = 'cadastral_extract' ORDER BY version_no;

-- -----------------------------------------------------------------------------
-- T44: seq của chuỗi băm cấp SAU khoá khuyến nghị (task T2.C2, blockchain V003); audit_log
-- mang ledger_record_type, ledger_record_id theo cặp. 2 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T44. (a) svc_blockchain chen ba mat, mot mat ep seq = 1000000 bang OVERRIDING SYSTEM VALUE -> THANH CONG, trigger cap lai seq; toan chuoi tinh lai khop'
SET SESSION AUTHORIZATION svc_blockchain;
INSERT INTO blockchain.transaction_hash_chain (record_type, record_id, source_table, record_hash, prev_chain_hash, chain_hash, occurred_at)
VALUES ('case_approval','00000000-0000-0000-0000-0000000e0001','case_state_history', sha256('r1'::bytea), sha256('z'::bytea), sha256('z'::bytea), '2026-12-13 09:00:00+07');
INSERT INTO blockchain.transaction_hash_chain (seq, record_type, record_id, source_table, record_hash, prev_chain_hash, chain_hash, occurred_at)
OVERRIDING SYSTEM VALUE
VALUES (1000000, 'case_rejection','00000000-0000-0000-0000-0000000e0002','case_state_history', sha256('r2'::bytea), sha256('z'::bytea), sha256('z'::bytea), '2026-12-13 09:01:00+07');
INSERT INTO blockchain.transaction_hash_chain (record_type, record_id, source_table, record_hash, prev_chain_hash, chain_hash, occurred_at)
VALUES ('legal_data_change','00000000-0000-0000-0000-0000000e0003','parcel_restriction', sha256('r3'::bytea), sha256('z'::bytea), sha256('z'::bytea), '2026-12-13 09:02:00+07');
:xoa_ngu_canh
DO $$
DECLARE
  r record;
  truoc bytea := '\x0000000000000000000000000000000000000000000000000000000000000000'::bytea;
  so int := 0;
BEGIN
  FOR r IN SELECT seq, record_hash, prev_chain_hash, chain_hash FROM blockchain.transaction_hash_chain ORDER BY seq LOOP
    IF r.prev_chain_hash <> truoc OR r.chain_hash <> sha256(r.prev_chain_hash || r.record_hash || int8send(r.seq)) THEN
      RAISE EXCEPTION 'T44a: chuoi vo tai seq %', r.seq;
    END IF;
    truoc := r.chain_hash;
    so := so + 1;
  END LOOP;
  IF EXISTS (SELECT 1 FROM blockchain.transaction_hash_chain WHERE seq = 1000000) THEN
    RAISE EXCEPTION 'T44a: seq do nguoi goi ep (1000000) khong bi trigger cap lai';
  END IF;
  RAISE NOTICE 'T44a dat: % mat, chuoi khop theo thu tu seq, seq ep bi cap lai', so;
END $$;
\echo ''
\echo '### T44. (b) svc_blockchain dat lai sequence seq (setval) -> BI CHAN; audit_log co ledger_record_type ma thieu ledger_record_id -> BI CHAN'
SET SESSION AUTHORIZATION svc_blockchain;
SELECT setval(pg_get_serial_sequence('blockchain.transaction_hash_chain', 'seq'), 1);
INSERT INTO blockchain.audit_log (occurred_at, category, action_code, action_label, actor_kind, actor_label, record_hash, ledger_record_type)
VALUES ('2026-12-13 09:00:00+07','case_decision','case.approve','Duyet ho so','system','Gia lap', sha256('a'::bytea), 'case_approval');
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T45: bảng phân vùng theo tháng có phân vùng DEFAULT, hàm tạo phân vùng tháng chỉ gọi được
-- qua hàm bọc của schema sở hữu (task T2.C2, common V005). 5 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T45. (a) Moi bang phan vung deu co phan vung DEFAULT'
SELECT p.relnamespace::regnamespace AS schema, p.relname AS bang, c.relname AS phan_vung_default
  FROM pg_partitioned_table pt
  JOIN pg_class p ON p.oid = pt.partrelid
  LEFT JOIN pg_class c ON c.oid = pt.partdefid
 ORDER BY 1, 2;
DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM pg_partitioned_table WHERE partdefid = 0) THEN
    RAISE EXCEPTION 'T45a: con bang phan vung khong co DEFAULT';
  END IF;
  RAISE NOTICE 'T45a dat: moi bang phan vung co DEFAULT';
END $$;
\echo ''
\echo '### T45. (b) svc_blockchain ghi audit_log thang 05/2031 (chua co phan vung) -> THANH CONG, vao audit_log_default; goi ensure_audit_log_partitions -> THANH CONG'
SET SESSION AUTHORIZATION svc_blockchain;
INSERT INTO blockchain.audit_log (occurred_at, category, action_code, action_label, actor_kind, actor_label, record_hash)
VALUES ('2031-05-10 09:00:00+07','auth','auth.login','Dang nhap','system','Gia lap', sha256('p'::bytea));
SELECT tableoid::regclass AS phan_vung FROM blockchain.audit_log WHERE occurred_at = '2031-05-10 09:00:00+07';
SELECT blockchain.ensure_audit_log_partitions(3) >= 0 AS goi_duoc;
:xoa_ngu_canh
\echo ''
\echo '### T45. (c) Tao phan vung 05/2031 khi DEFAULT dang co dong cua thang do -> BI CHAN (khong tu chuyen dong)'
SELECT common.create_monthly_partition('blockchain.audit_log'::regclass, '2031-05-01');
\echo ''
\echo '### T45. (d) svc_blockchain goi thang common.ensure_monthly_partitions -> BI CHAN; svc_notification goi ham boc cua blockchain -> BI CHAN; so thang 99 -> BI CHAN'
SET SESSION AUTHORIZATION svc_blockchain;
SELECT common.ensure_monthly_partitions('blockchain.audit_log'::regclass, 1);
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_notification;
SELECT blockchain.ensure_audit_log_partitions(1);
:xoa_ngu_canh
SET SESSION AUTHORIZATION svc_notification;
SELECT notification.ensure_notification_partitions(99);
:xoa_ngu_canh
\echo ''
\echo '### T45. (e) svc_blockchain xoa dong trong audit_log_default -> BI CHAN'
SET SESSION AUTHORIZATION svc_blockchain;
DELETE FROM blockchain.audit_log WHERE occurred_at = '2031-05-10 09:00:00+07';
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T46: vai trò gán rồi thu hồi trong cùng ngày (task T2.C2, identity V003). 1 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
INSERT INTO identity.officer (id, username, full_name, email, unit_name, external_id)
VALUES ('00000000-0000-0000-0000-0000000b0f46','cb-9046','Gia lap T46','cb9046@example.invalid','Chi nhanh gia lap','gia-lap-sub-9046');
\echo ''
\echo '### T46. officer_role valid_to = valid_from -> THANH CONG (khoang rong); valid_to < valid_from -> BI CHAN'
INSERT INTO identity.officer_role (officer_id, role_code, valid_from, valid_to)
VALUES ('00000000-0000-0000-0000-0000000b0f46','receiving_officer','2026-12-13','2026-12-13');
INSERT INTO identity.officer_role (officer_id, role_code, valid_from, valid_to)
VALUES ('00000000-0000-0000-0000-0000000b0f46','verification_officer','2026-12-13','2026-12-12');

-- -----------------------------------------------------------------------------
-- T47: mẫu thông báo theo phiên bản và khoá khử trùng (task T2.C2, notification V003). 4 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T47. (a) svc_notification tao mau, ban nhap, phat hanh boi nguoi khac -> THANH CONG'
SET SESSION AUTHORIZATION svc_notification;
INSERT INTO notification.notification_template (code, name, topic, channels)
VALUES ('gia_lap_case_received', 'Mau gia lap', 'case_state', '{in_app,sms}');
INSERT INTO notification.notification_template_version (id, template_code, version_no, title, body, short_body, placeholders, drafted_by_officer_id)
VALUES ('00000000-0000-0000-0000-0000000f4701','gia_lap_case_received',1,'Tieu de','Noi dung {case_code}','Ngan {case_code}','{case_code}','00000000-0000-0000-0000-0000000b0a01');
UPDATE notification.notification_template_version
   SET status = 'published', published_by_officer_id = '00000000-0000-0000-0000-0000000b0a02', published_at = '2026-12-13 10:00:00+07'
 WHERE id = '00000000-0000-0000-0000-0000000f4701';
\echo ''
\echo '### T47. (b) Sua noi dung phien ban da phat hanh -> BI CHAN; nguoi soan tu phat hanh -> BI CHAN; ban nhap v2 -> THANH CONG; ban nhap thu hai (v3) -> BI CHAN'
UPDATE notification.notification_template_version SET body = 'Noi dung khac' WHERE id = '00000000-0000-0000-0000-0000000f4701';
INSERT INTO notification.notification_template_version (template_code, version_no, title, body, drafted_by_officer_id, status, published_by_officer_id, published_at)
VALUES ('gia_lap_case_received',2,'Tieu de','Noi dung','00000000-0000-0000-0000-0000000b0a01','published','00000000-0000-0000-0000-0000000b0a01','2026-12-13 11:00:00+07');
INSERT INTO notification.notification_template_version (template_code, version_no, title, body, drafted_by_officer_id)
VALUES ('gia_lap_case_received',2,'Tieu de','Noi dung','00000000-0000-0000-0000-0000000b0a01');
INSERT INTO notification.notification_template_version (template_code, version_no, title, body, drafted_by_officer_id)
VALUES ('gia_lap_case_received',3,'Tieu de','Noi dung','00000000-0000-0000-0000-0000000b0a01');
\echo ''
\echo '### T47. (c) Cung dedup_key o hai thoi diem khac nhau: notification_dedup_key -> BI CHAN; ON CONFLICT DO NOTHING -> INSERT 0'
INSERT INTO notification.notification_dedup_key (dedup_key, notification_id, notification_created_at)
VALUES ('gia_lap_case_received:ca11:1:in_app:c0001', gen_random_uuid(), '2026-12-13 10:00:00+07');
INSERT INTO notification.notification_dedup_key (dedup_key, notification_id, notification_created_at)
VALUES ('gia_lap_case_received:ca11:1:in_app:c0001', gen_random_uuid(), '2026-12-20 10:00:00+07');
INSERT INTO notification.notification_dedup_key (dedup_key, notification_id, notification_created_at)
VALUES ('gia_lap_case_received:ca11:1:in_app:c0001', gen_random_uuid(), '2026-12-20 10:00:00+07')
ON CONFLICT (dedup_key) DO NOTHING;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T48: hàng đợi lỗi đồng bộ theo phạm vi phường xã ở tầng cơ sở dữ liệu (task T2.C2,
-- land_parcel V008). 1 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T48. (a) svc_integration_gateway phien system ghi ba loi: dia ban A, dia ban B, dia ban tam ung vien {B, A}, va mot loi chua biet dia ban -> THANH CONG'
SET SESSION AUTHORIZATION svc_integration_gateway;
SET app.actor_kind = 'system';
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id, admin_unit_code, admin_unit_candidate_codes)
VALUES ('ilis', 'e_area_diff', 'Gia lap A', 'GL-ILIS-481', 'GL-9101', '{}'),
       ('ilis', 'e_area_diff', 'Gia lap B', 'GL-ILIS-482', 'GL-9102', '{}'),
       ('ilis', 'e_addr_unresolved', 'Gia lap tam', 'GL-ILIS-483', 'GL-9102', '{GL-9102,GL-9101}'),
       ('ilis', 'e_area_diff', 'Gia lap chua biet', 'GL-ILIS-484', NULL, '{}');
SELECT count(*) AS system_thay FROM land_parcel.sync_error_queue WHERE ilis_parcel_id LIKE 'GL-ILIS-48_';
:xoa_ngu_canh
\echo ''
\echo '### T48. (b) Can bo xa A (svc_land_parcel): thay loi A va loi dia ban tam, khong thay B, khong thay loi chua biet dia ban; system_admin toan thanh pho: 0; thieu bien phien: 0'
SET SESSION AUTHORIZATION svc_land_parcel;
:can_bo_a
SELECT ilis_parcel_id FROM land_parcel.sync_error_queue WHERE ilis_parcel_id LIKE 'GL-ILIS-48_' ORDER BY 1;
RESET ALL;
SET app.actor_kind = 'officer';
SET app.actor_id = '00000000-0000-0000-0000-0000000b0ad1';
SET app.roles = '{system_admin}';
SET app.admin_unit_codes = '{}';
SET app.city_wide = 'on';
SET app.can_view_case_content = 'on';
SELECT count(*) AS system_admin_thay FROM land_parcel.sync_error_queue;
RESET ALL;
SELECT count(*) AS thieu_bien_thay FROM land_parcel.sync_error_queue;
:xoa_ngu_canh
\echo ''
\echo '### T48. (c) Can bo xa A (svc_integration_gateway) xu ly loi cua B -> UPDATE 0; ghi loi dia ban B -> BI CHAN'
SET SESSION AUTHORIZATION svc_integration_gateway;
:can_bo_a
UPDATE land_parcel.sync_error_queue SET status = 'ignored', resolution_note = 'Gia lap' WHERE ilis_parcel_id = 'GL-ILIS-482';
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id, admin_unit_code)
VALUES ('ilis', 'e_area_diff', 'Gia lap B2', 'GL-ILIS-485', 'GL-9102');
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T49: anchor_immediate có restriction_add trong tập tối thiểu (task T2.C2, transaction V004,
-- QT-R5). 1 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T49. anchor_immediate sau V004 co restriction_add va restriction_remove; bo restriction_add -> BI CHAN; bo restriction_remove -> THANH CONG (rollback)'
SELECT value @> '["restriction_add","restriction_remove"]'::jsonb AS co_hai_loai_ngan_chan
  FROM "transaction".system_setting WHERE key = 'anchor_immediate';
-- Từ transaction V011 (T4.C1) tập tối thiểu có thêm privacy_request_decision: hai giá trị dưới giữ loại đó để chỉ đo
-- đúng restriction_add và restriction_remove.
UPDATE "transaction".system_setting SET value = '["case_approval","case_rejection","legal_data_change","privacy_request_decision","restriction_remove"]' WHERE key = 'anchor_immediate';
BEGIN;
UPDATE "transaction".system_setting SET value = '["case_approval","case_rejection","legal_data_change","privacy_request_decision","restriction_add"]' WHERE key = 'anchor_immediate';
ROLLBACK;

-- -----------------------------------------------------------------------------
-- T50: từ chối hồ sơ không có lý do tự do (task T2.C3, transaction V005, CLAUDE.md ràng buộc 7).
-- 3 lệnh BI CHAN (1 reject kèm lý do tự do, 2 ghi chú sai dạng). Chạy bằng siêu người dùng (bảng bất biến, kiểm CHECK).
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T50. reject chi co reject_reason_code -> THANH CONG; reject kem reason_text -> BI CHAN; return kem reason_text -> THANH CONG'
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reject_reason_code, legal_basis_snapshot, signature_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','verifying','rejected','reject','officer','00000000-0000-0000-0000-0000000b0a01','no_certificate','Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023','sig-gia-lap-50a');
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reject_reason_code, reason_text, signature_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','verifying','rejected','reject','officer','00000000-0000-0000-0000-0000000b0a01','no_certificate','Ly do tu do','sig-gia-lap-50b');
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, reason_text)
VALUES ('00000000-0000-0000-0000-00000000ca11','awaiting_supplement','returned','return','system','Qua han bo sung');
\echo ''
\echo '### T50. ghi chu noi bo (action note, an voi cong dan) -> THANH CONG; ghi chu noi bo ma hien cho cong dan -> BI CHAN; ghi chu doi trang thai -> BI CHAN'
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reason_text, is_internal_note, visible_to_citizen)
VALUES ('00000000-0000-0000-0000-00000000ca11','verifying','verifying','note','officer','00000000-0000-0000-0000-0000000b0a01','Ghi chu noi bo',true,false);
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reason_text, is_internal_note, visible_to_citizen)
VALUES ('00000000-0000-0000-0000-00000000ca11','verifying','verifying','note','officer','00000000-0000-0000-0000-0000000b0a01','Ghi chu noi bo',true,true);
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reason_text, is_internal_note, visible_to_citizen)
VALUES ('00000000-0000-0000-0000-00000000ca11','verifying','published','note','officer','00000000-0000-0000-0000-0000000b0a01','Ghi chu',false,true);

-- -----------------------------------------------------------------------------
-- T51: verification_check chỉ thêm, không ghi đè (task T2.C3, transaction V005, BR-015).
-- 4 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T51. (a) Hai ban ghi so bo hien hanh cung dieu kien -> BI CHAN'
INSERT INTO "transaction".verification_check (id, case_id, condition_code, legal_clause, result, data_source)
VALUES ('00000000-0000-0000-0000-0000000e5101','00000000-0000-0000-0000-00000000ca11','has_certificate','Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023','pass','ilis');
INSERT INTO "transaction".verification_check (case_id, condition_code, legal_clause, result, data_source)
VALUES ('00000000-0000-0000-0000-00000000ca11','has_certificate','Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023','fail','ilis');
\echo ''
\echo '### T51. (b) Lan kiem moi: dat superseded cho ban cu va them ban moi trong mot giao dich -> THANH CONG; 2 dong, 1 hien hanh'
BEGIN;
UPDATE "transaction".verification_check SET superseded_at = now(), superseded_by = '00000000-0000-0000-0000-0000000e5102'
 WHERE id = '00000000-0000-0000-0000-0000000e5101';
INSERT INTO "transaction".verification_check (id, case_id, condition_code, legal_clause, result, data_source)
VALUES ('00000000-0000-0000-0000-0000000e5102','00000000-0000-0000-0000-00000000ca11','has_certificate','Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023','fail','ilis');
COMMIT;
SELECT count(*) AS tong, count(*) FILTER (WHERE superseded_at IS NULL) AS hien_hanh
  FROM "transaction".verification_check WHERE case_id = '00000000-0000-0000-0000-00000000ca11';
\echo ''
\echo '### T51. (c) Sua ket qua ban hien hanh -> BI CHAN; sua ban da bi thay -> BI CHAN; xoa -> BI CHAN'
UPDATE "transaction".verification_check SET result = 'pass' WHERE id = '00000000-0000-0000-0000-0000000e5102';
UPDATE "transaction".verification_check SET evidence_note = 'sua' WHERE id = '00000000-0000-0000-0000-0000000e5101';
DELETE FROM "transaction".verification_check WHERE id = '00000000-0000-0000-0000-0000000e5102';

-- -----------------------------------------------------------------------------
-- T52: kiểm bổ sung thứ năm tách khỏi Điều 55 (task T2.C3, transaction V005, QT-V55-2, QT-V55-3).
-- 2 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T52. enum Dieu 55 van 4 gia tri; supplementary_check dung can cu -> THANH CONG; vien dan khoan cua Dieu 55 -> BI CHAN; gia tri thu hai cua enum -> BI CHAN'
SELECT count(*) AS so_dieu_kien_dieu_55 FROM unnest(enum_range(NULL::common.verification_condition_code));
INSERT INTO "transaction".supplementary_check (case_id, check_code, legal_clause, result, data_source)
VALUES ('00000000-0000-0000-0000-00000000ca11','no_right_restriction','Luật Đất đai 2024; không thuộc Điều 55 Luật Kinh doanh bất động sản 2023','manual_check','planning_db');
INSERT INTO "transaction".supplementary_check (case_id, check_code, legal_clause, result, data_source, is_preliminary, checked_by, checked_at)
VALUES ('00000000-0000-0000-0000-00000000ca11','no_right_restriction','Khoản 4 Điều 55 Luật Kinh doanh bất động sản 2023','pass','planning_db', false, '00000000-0000-0000-0000-0000000b0a01', now());
INSERT INTO "transaction".supplementary_check (case_id, check_code, legal_clause, result, data_source)
VALUES ('00000000-0000-0000-0000-00000000ca11','within_term','Luật Đất đai 2024','pass','ilis');

-- -----------------------------------------------------------------------------
-- T53: đợt rà soát quyền và ghi nhận đã xem cảnh báo bảo mật (task T2.C3, identity V004,
-- blockchain V004). 3 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T53. (a) Mo dot ra soat toan thanh pho -> THANH CONG; dot thu hai cung pham vi dang mo -> BI CHAN'
INSERT INTO identity.access_review (scope_kind, opened_by, due_date)
VALUES ('city','00000000-0000-0000-0000-0000000b0f46', (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date + 30);
INSERT INTO identity.access_review (scope_kind, opened_by, due_date)
VALUES ('city','00000000-0000-0000-0000-0000000b0f46', (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date + 30);
\echo ''
\echo '### T53. (b) svc_blockchain ghi nhan da xem mot canh bao -> THANH CONG; sua ghi nhan -> BI CHAN; ghi nhan lan hai -> BI CHAN'
SET SESSION AUTHORIZATION svc_blockchain;
INSERT INTO blockchain.security_alert_review (audit_log_id, audit_occurred_at, reviewed_by, outcome, note)
SELECT id, occurred_at, '00000000-0000-0000-0000-0000000b0a01', 'false_positive', 'Gia lap: dang nhap ngoai gio co lich truc'
  FROM blockchain.audit_log ORDER BY occurred_at LIMIT 1;
UPDATE blockchain.security_alert_review SET outcome = 'handled';
INSERT INTO blockchain.security_alert_review (audit_log_id, audit_occurred_at, reviewed_by, outcome, note)
SELECT id, occurred_at, '00000000-0000-0000-0000-0000000b0a02', 'handled', 'Gia lap lan hai'
  FROM blockchain.audit_log ORDER BY occurred_at LIMIT 1;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T54: hai phiên tạo cùng một phân vùng tháng đồng thời (task T2.C5, common V006). Phiên chính giữ
-- giao dịch đã tạo phân vùng; phiên thứ hai (dblink, không đồng bộ) phải CHỜ khoá tư vấn rồi trả NULL
-- ("đã có"), không lỗi 42P07. 0 lệnh BI CHAN. Phản chứng (chạy tay): bỏ pg_advisory_xact_lock và
-- nhánh duplicate_table, unique_violation của V006 thì dblink_get_result báo lỗi trùng.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T54. Hai phien cung tao phan vung listing_view 2099m01 -> phien sau cho khoa, tra NULL, khong loi'
CREATE EXTENSION IF NOT EXISTS dblink;
SELECT dblink_connect('t54', format('dbname=%s user=%s', current_database(), current_user)) AS ket_noi;
BEGIN;
SELECT common.create_monthly_partition('"transaction".listing_view'::regclass, DATE '2099-01-01') AS phien_1_tao;
SELECT dblink_send_query('t54',
  $q$SELECT common.create_monthly_partition('"transaction".listing_view'::regclass, DATE '2099-01-01')$q$) AS gui_phien_2;
SELECT pg_sleep(1);
SELECT dblink_is_busy('t54') = 1 AS phien_2_dang_cho,
       EXISTS (SELECT 1 FROM pg_locks WHERE locktype = 'advisory' AND NOT granted) AS cho_khoa_tu_van;
COMMIT;
SELECT phien_2_tra IS NULL AS phien_2_tra_null
  FROM dblink_get_result('t54') AS t(phien_2_tra text);
SELECT dblink_disconnect('t54') AS ngat;
SELECT count(*) AS so_phan_vung_2099m01 FROM pg_class WHERE relname = 'listing_view_2099m01';
DROP TABLE "transaction".listing_view_2099m01;
DROP EXTENSION dblink;

-- -----------------------------------------------------------------------------
-- T55: yêu cầu đối chiếu của công dân trong sync_error_queue (task T2.C5, land_parcel V009).
-- 2 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T55. Hai yeu cau doi chieu khac request_id -> THANH CONG, 2 dong rieng; trung request_id -> BI CHAN; thieu bam than yeu cau -> BI CHAN'
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256, platform_value)
VALUES ('ilis','e_cert_not_found','Gia lap: cong dan yeu cau doi chieu', '00000000-0000-0000-0000-00000000c501',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 1','sha256'), '{"source":"citizen_reconcile_request","certificate_no":"CT 000001"}'),
       ('ilis','e_cert_not_found','Gia lap: cong dan yeu cau doi chieu', '00000000-0000-0000-0000-00000000c502',
        '00000000-0000-0000-0000-00000000c1d2', digest('yeu cau 2','sha256'), '{"source":"citizen_reconcile_request","certificate_no":"CT 000002"}');
SELECT count(*) AS so_yeu_cau_doi_chieu FROM land_parcel.sync_error_queue WHERE reconcile_request_id IS NOT NULL;
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256, platform_value)
VALUES ('ilis','e_cert_not_found','Gia lap trung', '00000000-0000-0000-0000-00000000c501',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 1','sha256'),
        '{"source":"citizen_reconcile_request","certificate_no":"CT 000001"}');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, platform_value)
VALUES ('ilis','e_cert_not_found','Gia lap thieu bam', '00000000-0000-0000-0000-00000000c503',
        '00000000-0000-0000-0000-00000000c1d3', '{"source":"citizen_reconcile_request","certificate_no":"CT 000003"}');
DELETE FROM land_parcel.sync_error_queue WHERE reconcile_request_id IS NOT NULL;

-- -----------------------------------------------------------------------------
-- T56: khoá ghi mốc của quyết định xử lý lỗi đồng bộ (task T2.C6, land_parcel V010, docs/09 mục 9.6
-- "Khoá ghi mốc", docs/04 QT-I9). 3 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T56. Dong loi dong co id nhat ky quyet dinh -> THANH CONG; dong khong co id -> BI CHAN; id khong kem hanh dong -> BI CHAN; trung id -> BI CHAN'
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id)
VALUES ('ilis', 'e_other', 'Gia lap T56 a', 'GL-ILIS-561'),
       ('ilis', 'e_other', 'Gia lap T56 b', 'GL-ILIS-562'),
       ('ilis', 'e_other', 'Gia lap T56 c', 'GL-ILIS-563');
UPDATE land_parcel.sync_error_queue
   SET status = 'resolved', resolution_action = 'confirm_external', resolution_note = 'Gia lap quyet dinh',
       resolution_audit_log_id = '00000000-0000-0000-0000-00000000a561'
 WHERE ilis_parcel_id = 'GL-ILIS-561';
SELECT status, resolution_audit_log_id FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = 'GL-ILIS-561';
UPDATE land_parcel.sync_error_queue
   SET status = 'ignored', resolution_action = 'no_action', resolution_note = 'Gia lap khong id'
 WHERE ilis_parcel_id = 'GL-ILIS-562';
UPDATE land_parcel.sync_error_queue
   SET resolution_audit_log_id = '00000000-0000-0000-0000-00000000a563'
 WHERE ilis_parcel_id = 'GL-ILIS-563';
UPDATE land_parcel.sync_error_queue
   SET status = 'resolved', resolution_action = 'confirm_platform', resolution_note = 'Gia lap trung id',
       resolution_audit_log_id = '00000000-0000-0000-0000-00000000a561'
 WHERE ilis_parcel_id = 'GL-ILIS-563';
DELETE FROM land_parcel.sync_error_queue WHERE ilis_parcel_id LIKE 'GL-ILIS-56_';

-- -----------------------------------------------------------------------------
-- T57: lệch tái phát và nội dung công dân khai (task T2.C7, land_parcel V011, docs/03 mục 10.5,
-- docs/04 QT-I10, QT-P5). 7 lệnh BI CHAN (2 ở phần a, 5 ở phần b).
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T57. (a) Hai dong mo cung doi tuong -> BI CHAN; dong cu da dong thi mo dong moi -> THANH CONG; ON CONFLICT kem vi tu gom vao dong mo; ON CONFLICT khong vi tu -> BI CHAN'
SET app.actor_kind = 'system';
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id,
  platform_value, external_value)
VALUES ('ilis', 'e_area_diff', 'Gia lap T57 lan dau', 'GL-ILIS-571', '{"area_m2":"100.00"}', '{"area_m2":"102.00"}');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id)
VALUES ('ilis', 'e_area_diff', 'Gia lap T57 dong mo thu hai', 'GL-ILIS-571');
UPDATE land_parcel.sync_error_queue
   SET status = 'resolved', resolution_action = 'confirm_platform', resolution_note = 'Gia lap giu theo san',
       resolution_audit_log_id = '00000000-0000-0000-0000-00000000a571', resolved_at = now()
 WHERE ilis_parcel_id = 'GL-ILIS-571';
-- Lệch tái phát sau khi đóng: dòng mới mở được.
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id,
  platform_value, external_value)
VALUES ('ilis', 'e_area_diff', 'Gia lap T57 tai phat', 'GL-ILIS-571', '{"area_m2":"100.00"}', '{"area_m2":"103.00"}')
ON CONFLICT (endpoint_code, error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(treasury_reconciliation_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status IN ('open', 'investigating')
DO UPDATE SET occurrence_count = sync_error_queue.occurrence_count + 1;
-- Lần nữa khi dòng mới còn mở: gom vào dòng mở.
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id)
VALUES ('ilis', 'e_area_diff', 'Gia lap T57 gom', 'GL-ILIS-571')
ON CONFLICT (endpoint_code, error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(treasury_reconciliation_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status IN ('open', 'investigating')
DO UPDATE SET occurrence_count = sync_error_queue.occurrence_count + 1;
SELECT status, occurrence_count FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = 'GL-ILIS-571'
 ORDER BY status;
-- Mệnh đề ON CONFLICT cũ (không vị từ) không còn khớp chỉ mục nào.
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id)
VALUES ('ilis', 'e_area_diff', 'Gia lap T57 menh de cu', 'GL-ILIS-571')
ON CONFLICT (endpoint_code, error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid))
DO NOTHING;
DELETE FROM land_parcel.sync_error_queue WHERE ilis_parcel_id = 'GL-ILIS-571';

\echo ''
\echo '### T57. (b) Yeu cau doi chieu: noi dung dung dang -> THANH CONG; gui lai sau khi dong -> 0 dong moi; thieu source -> BI CHAN; co external_value -> BI CHAN; khoa la -> BI CHAN; dong dong bo mang source cong dan -> BI CHAN; thieu platform_value -> BI CHAN'
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256, platform_value)
VALUES ('ilis','e_cert_not_found','Gia lap T57 yeu cau', '00000000-0000-0000-0000-00000000c571',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 571','sha256'),
        '{"source":"citizen_reconcile_request","certificate_no":"CT 000571","parcel_no":"57","note":"Dia chi cu gia lap"}');
UPDATE land_parcel.sync_error_queue
   SET status = 'ignored', resolution_action = 'no_action', resolution_note = 'Gia lap da khop',
       resolution_audit_log_id = '00000000-0000-0000-0000-00000000a572', resolved_at = now()
 WHERE reconcile_request_id = '00000000-0000-0000-0000-00000000c571';
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256, platform_value)
VALUES ('ilis','e_cert_not_found','Gia lap T57 gui lai', '00000000-0000-0000-0000-00000000c571',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 571','sha256'),
        '{"source":"citizen_reconcile_request","certificate_no":"CT 000571","parcel_no":"57","note":"Dia chi cu gia lap"}')
ON CONFLICT (reconcile_request_id) WHERE reconcile_request_id IS NOT NULL DO NOTHING;
SELECT count(*) AS so_dong_yeu_cau_571 FROM land_parcel.sync_error_queue
 WHERE reconcile_request_id = '00000000-0000-0000-0000-00000000c571';
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256, platform_value)
VALUES ('ilis','e_cert_not_found','Gia lap thieu source', '00000000-0000-0000-0000-00000000c572',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 572','sha256'), '{"certificate_no":"CT 000572"}');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256, platform_value, external_value)
VALUES ('ilis','e_cert_not_found','Gia lap co external', '00000000-0000-0000-0000-00000000c573',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 573','sha256'),
        '{"source":"citizen_reconcile_request","certificate_no":"CT 000573"}', '{"certificate_no":"CT 000573"}');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256, platform_value)
VALUES ('ilis','e_cert_not_found','Gia lap khoa la', '00000000-0000-0000-0000-00000000c574',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 574','sha256'),
        '{"source":"citizen_reconcile_request","certificate_no":"CT 000574","full_name":"Gia lap"}');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id, platform_value)
VALUES ('ilis', 'e_cert_not_found', 'Gia lap dong bo mang source', 'GL-ILIS-575',
        '{"source":"citizen_reconcile_request","certificate_no":"CT 000575"}');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, reconcile_request_id,
  requested_by_citizen_id, request_payload_sha256)
VALUES ('ilis','e_cert_not_found','Gia lap thieu noi dung', '00000000-0000-0000-0000-00000000c576',
        '00000000-0000-0000-0000-00000000c1d1', digest('yeu cau 576','sha256'));
DELETE FROM land_parcel.sync_error_queue
 WHERE reconcile_request_id::text LIKE '00000000-0000-0000-0000-00000000c57_' OR ilis_parcel_id = 'GL-ILIS-575';
RESET app.actor_kind;

-- -----------------------------------------------------------------------------
-- T58: bản ghi kiểm chữ ký số cá nhân của cán bộ, lưu chuỗi JCS (task T2.C8, document V004).
-- 6 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T58. (a) svc_document, phien system: ghi lan kiem hop le -> THANH CONG; can bo ghi lan kiem khong hop le cua chinh minh -> THANH CONG; can bo ghi thay nguoi khac -> BI CHAN'
SET app.actor_kind = 'system';
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, officer_id, action_code,
  target_type, target_id, target_version, signed_digest, canonical_json, canonical_sha256, is_valid, evidence)
VALUES ('GL-SIG-581', 'GL-SERIAL-581', '00000000-0000-0000-0000-0000000b0a01', 'restriction.release',
        'parcel_restriction', '00000000-0000-0000-0000-00000000d581', '3',
        sha256(convert_to('{"action_code":"restriction.release","body":{},"target_id":"gia-lap","target_type":"parcel_restriction","target_version":"3"}', 'UTF8')),
        convert_to('{"action_code":"restriction.release","body":{},"target_id":"gia-lap","target_type":"parcel_restriction","target_version":"3"}', 'UTF8'),
        sha256(convert_to('{"action_code":"restriction.release","body":{},"target_id":"gia-lap","target_type":"parcel_restriction","target_version":"3"}', 'UTF8')),
        true, '{"ocsp":"good"}');
:xoa_ngu_canh
:can_bo_a
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, officer_id, action_code,
  target_type, target_id, signed_digest, canonical_json, canonical_sha256, is_valid, failure_reason)
VALUES ('GL-SIG-582', 'GL-SERIAL-582', '00000000-0000-0000-0000-0000000b0a01', 'case.reject', 'transaction_case',
        'gia-lap-582', sha256('khac'::bytea), convert_to('{"a":1}', 'UTF8'), sha256(convert_to('{"a":1}', 'UTF8')),
        false, 'digest_mismatch');
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, officer_id, action_code,
  target_type, target_id, signed_digest, canonical_json, canonical_sha256, is_valid, failure_reason)
VALUES ('GL-SIG-583', 'GL-SERIAL-583', '00000000-0000-0000-0000-0000000b0a02', 'case.reject', 'transaction_case',
        'gia-lap-583', sha256('khac'::bytea), convert_to('{"a":1}', 'UTF8'), sha256(convert_to('{"a":1}', 'UTF8')),
        false, 'signer_mismatch');
:xoa_ngu_canh
\echo ''
\echo '### T58. (b) Rang buoc: hop le ma ma bam lech -> BI CHAN; canonical_sha256 khong phai bam cua chuoi -> BI CHAN; target_version co so 0 dung dau -> BI CHAN'
SET app.actor_kind = 'system';
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, officer_id, action_code,
  target_type, target_id, signed_digest, canonical_json, canonical_sha256, is_valid)
VALUES ('GL-SIG-584', 'GL-SERIAL-584', '00000000-0000-0000-0000-0000000b0a01', 'case.approve', 'transaction_case',
        'gia-lap-584', sha256('khac'::bytea), convert_to('{"a":1}', 'UTF8'), sha256(convert_to('{"a":1}', 'UTF8')), true);
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, officer_id, action_code,
  target_type, target_id, signed_digest, canonical_json, canonical_sha256, is_valid, failure_reason)
VALUES ('GL-SIG-585', 'GL-SERIAL-585', '00000000-0000-0000-0000-0000000b0a01', 'case.approve', 'transaction_case',
        'gia-lap-585', sha256('khac'::bytea), convert_to('{"a":1}', 'UTF8'), sha256('khac'::bytea), false, 'digest_mismatch');
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, officer_id, action_code,
  target_type, target_id, target_version, signed_digest, canonical_json, canonical_sha256, is_valid, failure_reason)
VALUES ('GL-SIG-586', 'GL-SERIAL-586', '00000000-0000-0000-0000-0000000b0a01', 'case.approve', 'transaction_case',
        'gia-lap-586', '007', sha256('khac'::bytea), convert_to('{"a":1}', 'UTF8'), sha256(convert_to('{"a":1}', 'UTF8')),
        false, 'digest_mismatch');
\echo ''
\echo '### T58. (c) Bat bien: UPDATE -> BI CHAN; DELETE -> BI CHAN'
UPDATE document.officer_signature_verification SET is_valid = true, failure_reason = NULL
 WHERE signature_id = 'GL-SIG-582';
DELETE FROM document.officer_signature_verification WHERE signature_id = 'GL-SIG-581';
:xoa_ngu_canh
\echo ''
\echo '### T58. (d) Doc: can bo xem noi dung ho so -> 2 dong; system_admin -> 0 dong (rang buoc 9)'
:can_bo_a
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) AS so_lan_kiem FROM document.officer_signature_verification;
:xoa_ngu_canh
SET app.actor_kind = 'officer';
SET app.actor_id = '00000000-0000-0000-0000-0000000b0ad1';
SET app.roles = '{system_admin}';
SET app.city_wide = 'on';
SET app.can_view_case_content = 'on';
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) AS so_lan_kiem_quan_tri FROM document.officer_signature_verification;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T59: mã xác minh của công dân (task T2.C10, blockchain V005, đề xuất mặc định, CC-103 còn mở).
-- Mã chỉ gán khi bản ghi đã thuộc lô primary confirmed (ràng buộc 6: không mã giả), 22 ký tự base64url
-- của 16 byte, duy nhất theo mã và theo bản ghi, bảng bất biến. Chạy bằng svc_blockchain. Dữ liệu giả lập:
-- mọi uuid, mã băm và mã xác minh dưới đây do phép thử tự đặt.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T59. (chuan bi) Lo primary confirmed A1 (ban ghi R1, R5), lo primary pending A2 (R2), lo secondary confirmed A3 cung nhom A1 (R3)'
SET SESSION AUTHORIZATION svc_blockchain;
INSERT INTO blockchain.blockchain_anchor (id, anchor_group_id, anchor_mode, network, anchor_role, merkle_root, event_count, status, confirmed_at)
VALUES ('00000000-0000-4000-8000-0000000f5901', '00000000-0000-4000-8000-0000000f59a1', 'batch', 'local_hash_chain', 'primary', sha256('gl-59-a1'::bytea), 2, 'confirmed', now()),
       ('00000000-0000-4000-8000-0000000f5902', '00000000-0000-4000-8000-0000000f59a2', 'immediate', 'local_hash_chain', 'primary', sha256('gl-59-r2'::bytea), 1, 'pending', NULL);
INSERT INTO blockchain.blockchain_anchor (id, anchor_group_id, anchor_mode, network, anchor_role, merkle_root, event_count, status, cross_check_status, cross_checked_at, confirmed_at)
VALUES ('00000000-0000-4000-8000-0000000f5903', '00000000-0000-4000-8000-0000000f59a1', 'batch', 'besu', 'secondary', sha256('gl-59-a1'::bytea), 2, 'confirmed', 'matched', now(), now());
INSERT INTO blockchain.anchor_record_link (anchor_id, record_type, record_id, record_hash, leaf_index)
VALUES ('00000000-0000-4000-8000-0000000f5901', 'case_approval',  '00000000-0000-4000-8000-0000000f5911', sha256('gl-59-r1'::bytea), 0),
       ('00000000-0000-4000-8000-0000000f5901', 'case_rejection', '00000000-0000-4000-8000-0000000f5915', sha256('gl-59-r5'::bytea), 1),
       ('00000000-0000-4000-8000-0000000f5902', 'case_approval',  '00000000-0000-4000-8000-0000000f5912', sha256('gl-59-r2'::bytea), 0),
       ('00000000-0000-4000-8000-0000000f5903', 'case_step_change', '00000000-0000-4000-8000-0000000f5913', sha256('gl-59-r3'::bytea), 0);
\echo ''
\echo '### T59. (a) Gan ma cho R1 qua lo primary confirmed A1 -> THANH CONG'
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59aaA', 'case_approval', '00000000-0000-4000-8000-0000000f5911', '00000000-0000-4000-8000-0000000f5901');
\echo ''
\echo '### T59. (b) Lo primary pending -> BI CHAN; lo secondary du confirmed -> BI CHAN; ban ghi khong thuoc lo -> BI CHAN'
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59bbA', 'case_approval', '00000000-0000-4000-8000-0000000f5912', '00000000-0000-4000-8000-0000000f5902');
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59ccA', 'case_step_change', '00000000-0000-4000-8000-0000000f5913', '00000000-0000-4000-8000-0000000f5903');
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59ddA', 'case_approval', '00000000-0000-4000-8000-0000000f5914', '00000000-0000-4000-8000-0000000f5901');
\echo ''
\echo '### T59. (c) Dinh dang: ma 3 ky tu -> BI CHAN; 22 ky tu ma ky tu cuoi khong thuoc {A,Q,g,w} -> BI CHAN'
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('abc', 'case_rejection', '00000000-0000-4000-8000-0000000f5915', '00000000-0000-4000-8000-0000000f5901');
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59eeB', 'case_rejection', '00000000-0000-4000-8000-0000000f5915', '00000000-0000-4000-8000-0000000f5901');
\echo ''
\echo '### T59. (d) Ma thu hai cho R1 -> BI CHAN; ma cua R1 dung lai cho R5 -> BI CHAN'
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59ffA', 'case_approval', '00000000-0000-4000-8000-0000000f5911', '00000000-0000-4000-8000-0000000f5901');
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59aaA', 'case_rejection', '00000000-0000-4000-8000-0000000f5915', '00000000-0000-4000-8000-0000000f5901');
\echo ''
\echo '### T59. (e) Bat bien: svc_blockchain UPDATE -> BI CHAN; DELETE -> BI CHAN'
UPDATE blockchain.verification_code SET code = 'GiaLapMaXacMinhSo59ggA' WHERE record_id = '00000000-0000-4000-8000-0000000f5911';
DELETE FROM blockchain.verification_code WHERE record_id = '00000000-0000-4000-8000-0000000f5911';
\echo ''
\echo '### T59. (f) Lo A2 chuyen confirmed roi gan ma cho R2 -> THANH CONG; con 2 ma'
UPDATE blockchain.blockchain_anchor SET status = 'confirmed', confirmed_at = now() WHERE id = '00000000-0000-4000-8000-0000000f5902';
INSERT INTO blockchain.verification_code (code, record_type, record_id, anchor_id)
VALUES ('GiaLapMaXacMinhSo59hhQ', 'case_approval', '00000000-0000-4000-8000-0000000f5912', '00000000-0000-4000-8000-0000000f5902');
SELECT record_type, code FROM blockchain.verification_code WHERE code LIKE 'GiaLapMaXacMinhSo59%' ORDER BY code;
RESET SESSION AUTHORIZATION;
\echo ''
\echo '### T59. (g) Chu bang: DELETE -> BI CHAN (trigger forbid_update_delete)'
DELETE FROM blockchain.verification_code WHERE record_id = '00000000-0000-4000-8000-0000000f5912';

-- -----------------------------------------------------------------------------
-- T60: phường, xã đang hiệu lực phải có short_code (task T2.C10, land_parcel V012, NOT VALID).
-- Dữ liệu giả lập.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T60. Phuong dang hieu luc thieu short_code -> BI CHAN; phuong da sap xep thieu short_code -> THANH CONG; xa dang hieu luc co short_code -> THANH CONG'
INSERT INTO land_parcel.admin_unit (code, name, level, parent_code, status, valid_from, legal_basis)
VALUES ('GL-9601', 'Phuong thieu ma viet tat gia lap', 'ward', '92', 'active', '2025-07-01', 'Gia lap kiem thu');
INSERT INTO land_parcel.admin_unit (code, name, level, parent_code, status, valid_from, valid_to, legal_basis)
VALUES ('GL-9602', 'Phuong cu gia lap', 'ward', '92', 'merged', '2008-01-01', '2025-07-01', 'Gia lap kiem thu');
INSERT INTO land_parcel.admin_unit (code, name, short_code, level, parent_code, status, valid_from, legal_basis)
VALUES ('GL-9603', 'Xa co ma viet tat gia lap', 'GD', 'commune', '92', 'active', '2025-07-01', 'Gia lap kiem thu');
SELECT code, status, short_code FROM land_parcel.admin_unit WHERE code LIKE 'GL-960%' ORDER BY code;

-- -----------------------------------------------------------------------------
-- T61: bộ đếm mã hồ sơ khoá theo nhóm tờ bản đồ đã chuẩn hoá 3 chữ số (task T2.C10, transaction V006).
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T61. case_code_sequence: map_sheet_no ''25'' -> BI CHAN; ''GL1'' -> BI CHAN; ''025'' -> THANH CONG'
INSERT INTO "transaction".case_code_sequence (admin_unit_code, map_sheet_no) VALUES ('GL-9101', '25');
INSERT INTO "transaction".case_code_sequence (admin_unit_code, map_sheet_no) VALUES ('GL-9101', 'GL1');
INSERT INTO "transaction".case_code_sequence (admin_unit_code, map_sheet_no) VALUES ('GL-9101', '025');
SELECT admin_unit_code, map_sheet_no, next_value FROM "transaction".case_code_sequence WHERE admin_unit_code = 'GL-9101';

-- -----------------------------------------------------------------------------
-- T62: lần kiểm chữ ký số của công dân khi nộp hồ sơ (task T2.C10, document V005). Đúng một người ký
-- (officer_id hoặc citizen_id); công dân chỉ ghi dòng của chính mình. Dữ liệu giả lập.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T62. Cong dan ghi lan kiem cua chinh minh -> THANH CONG; ghi thay cong dan khac -> BI CHAN; co ca officer_id -> BI CHAN; phien system khong co nguoi ky -> BI CHAN'
SET app.actor_kind = 'citizen';
SET app.actor_id = '00000000-0000-4000-8000-0000000c6201';
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, citizen_id, action_code,
  target_type, target_id, target_version, signed_digest, canonical_json, canonical_sha256, is_valid)
VALUES ('GL-SIG-621', 'GL-SERIAL-621', '00000000-0000-4000-8000-0000000c6201', 'case.submit', 'transaction_case',
        'gia-lap-621', '4', sha256(convert_to('{"a":1}', 'UTF8')), convert_to('{"a":1}', 'UTF8'),
        sha256(convert_to('{"a":1}', 'UTF8')), true);
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, citizen_id, action_code,
  target_type, target_id, signed_digest, canonical_json, canonical_sha256, is_valid, failure_reason)
VALUES ('GL-SIG-622', 'GL-SERIAL-622', '00000000-0000-4000-8000-0000000c6202', 'case.submit', 'transaction_case',
        'gia-lap-622', sha256('khac'::bytea), convert_to('{"a":1}', 'UTF8'), sha256(convert_to('{"a":1}', 'UTF8')),
        false, 'digest_mismatch');
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, officer_id, citizen_id, action_code,
  target_type, target_id, signed_digest, canonical_json, canonical_sha256, is_valid, failure_reason)
VALUES ('GL-SIG-623', 'GL-SERIAL-623', '00000000-0000-0000-0000-0000000b0a01', '00000000-0000-4000-8000-0000000c6201',
        'case.submit', 'transaction_case', 'gia-lap-623', sha256('khac'::bytea), convert_to('{"a":1}', 'UTF8'),
        sha256(convert_to('{"a":1}', 'UTF8')), false, 'digest_mismatch');
:xoa_ngu_canh
SET app.actor_kind = 'system';
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.officer_signature_verification (signature_id, certificate_serial, action_code,
  target_type, target_id, signed_digest, canonical_json, canonical_sha256, is_valid, failure_reason)
VALUES ('GL-SIG-624', 'GL-SERIAL-624', 'case.submit', 'transaction_case', 'gia-lap-624', sha256('khac'::bytea),
        convert_to('{"a":1}', 'UTF8'), sha256(convert_to('{"a":1}', 'UTF8')), false, 'digest_mismatch');
SELECT signature_id, officer_id IS NULL AS khong_can_bo, citizen_id FROM document.officer_signature_verification
 WHERE signature_id LIKE 'GL-SIG-62%' ORDER BY signature_id;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T63: gắn chứng thư cá nhân với tài khoản cán bộ (task T2.C11, document V006, đề xuất; CC-176 còn mở).
-- Chỉ quản trị hệ thống khai, không khai cho chính mình; một chứng thư một cán bộ tại một thời điểm; chỉ
-- chuyển active -> revoked; không xoá. Dữ liệu giả lập: mọi uuid, số sê-ri, tên chủ thể do phép thử tự đặt.
-- 10 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\set quan_tri 'SET app.actor_kind = ''officer''; SET app.actor_id = ''00000000-0000-0000-0000-0000000b0ad1''; SET app.roles = ''{system_admin}''; SET app.city_wide = ''on''; SET app.can_view_case_content = ''off'';'
\echo ''
\echo '### T63. (a) Quan tri he thong khai chung thu cho can bo A -> THANH CONG'
:quan_tri
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.signer_certificate_binding (id, officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-4000-8000-0000000f6301', '00000000-0000-0000-0000-0000000b0a01', 'ca_mock', 'gia-lap-key-631',
        '1a2b631', 'CN=CA GIA LAP - CAP 2', 'CN=CAN BO GIA LAP A', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0ad1', 'Gia lap kiem thu');
\echo ''
\echo '### T63. (b) Tu khai cho chinh minh -> BI CHAN; cung chung thu cho can bo B khi dang active -> BI CHAN; cung tai khoan ky -> BI CHAN; so se-ri sai dang -> BI CHAN'
INSERT INTO document.signer_certificate_binding (officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-0000-0000-0000000b0ad1', 'ca_mock', 'gia-lap-key-632', '1a2b632', 'CN=CA GIA LAP - CAP 2',
        'CN=QUAN TRI GIA LAP', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0ad1', 'Gia lap kiem thu');
INSERT INTO document.signer_certificate_binding (officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-0000-0000-0000000b0a02', 'ca_mock', 'gia-lap-key-633', '1a2b631', 'CN=CA GIA LAP - CAP 2',
        'CN=CAN BO GIA LAP A', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0ad1', 'Gia lap kiem thu');
INSERT INTO document.signer_certificate_binding (officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-0000-0000-0000000b0a02', 'ca_mock', 'gia-lap-key-631', '1a2b634', 'CN=CA GIA LAP - CAP 2',
        'CN=CAN BO GIA LAP B', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0ad1', 'Gia lap kiem thu');
INSERT INTO document.signer_certificate_binding (officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-0000-0000-0000000b0a02', 'ca_mock', 'gia-lap-key-635', '1A:2B:63:5', 'CN=CA GIA LAP - CAP 2',
        'CN=CAN BO GIA LAP B', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0ad1', 'Gia lap kiem thu');
:xoa_ngu_canh
\echo ''
\echo '### T63. (c) Can bo khong phai quan tri khai -> BI CHAN; phien system khai -> BI CHAN'
:can_bo_a
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.signer_certificate_binding (officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-0000-0000-0000000b0a02', 'ca_mock', 'gia-lap-key-636', '1a2b636', 'CN=CA GIA LAP - CAP 2',
        'CN=CAN BO GIA LAP B', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0a01', 'Gia lap kiem thu');
:xoa_ngu_canh
SET app.actor_kind = 'system';
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.signer_certificate_binding (officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-0000-0000-0000000b0a02', 'ca_mock', 'gia-lap-key-637', '1a2b637', 'CN=CA GIA LAP - CAP 2',
        'CN=CAN BO GIA LAP B', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0ad1', 'Gia lap kiem thu');
:xoa_ngu_canh
\echo ''
\echo '### T63. (d) Can bo A doc gan cua chinh minh -> 1 dong; can bo B -> 0 dong'
:can_bo_a
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) AS so_gan_can_bo_a FROM document.signer_certificate_binding;
:xoa_ngu_canh
SET app.actor_kind = 'officer';
SET app.actor_id = '00000000-0000-0000-0000-0000000b0a02';
SET app.roles = '{verification_officer}';
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) AS so_gan_can_bo_b FROM document.signer_certificate_binding;
:xoa_ngu_canh
\echo ''
\echo '### T63. (e) Sua chu the khi dang active -> BI CHAN; thu hoi khong ly do -> BI CHAN; thu hoi co ly do -> THANH CONG; mo lai -> BI CHAN; DELETE -> BI CHAN'
:quan_tri
SET SESSION AUTHORIZATION svc_document;
UPDATE document.signer_certificate_binding SET certificate_subject = 'CN=KHAC', version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6301';
UPDATE document.signer_certificate_binding SET status = 'revoked', revoked_by = '00000000-0000-0000-0000-0000000b0ad1',
       revoked_at = now(), version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6301';
UPDATE document.signer_certificate_binding SET status = 'revoked', revoked_by = '00000000-0000-0000-0000-0000000b0ad1',
       revoked_at = now(), revoke_reason = 'Gia lap: chung thu thay the', version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6301';
UPDATE document.signer_certificate_binding SET status = 'active', revoked_by = NULL, revoked_at = NULL,
       revoke_reason = NULL, version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6301';
:xoa_ngu_canh
DELETE FROM document.signer_certificate_binding WHERE id = '00000000-0000-4000-8000-0000000f6301';
\echo ''
\echo '### T63. (f) Sau khi thu hoi, cung chung thu gan cho can bo B -> THANH CONG'
:quan_tri
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.signer_certificate_binding (officer_id, provider_code, provider_signer_ref, certificate_serial,
  certificate_issuer, certificate_subject, certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES ('00000000-0000-0000-0000-0000000b0a02', 'ca_mock', 'gia-lap-key-631', '1a2b631', 'CN=CA GIA LAP - CAP 2',
        'CN=CAN BO GIA LAP A', now() - interval '1 day', now() + interval '1 year',
        '00000000-0000-0000-0000-0000000b0ad1', 'Gia lap kiem thu');
SELECT officer_id, status FROM document.signer_certificate_binding WHERE certificate_serial = '1a2b631' ORDER BY declared_at, status;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T64: yêu cầu ký từ xa (task T2.C11, document V006, đề xuất; CC-169 còn mở). Đúng một người ký, cán bộ phải
-- có gắn chứng thư, mã băm là SHA-256 của chuỗi JCS, một yêu cầu đang chờ cho cùng người ký và mã băm, chỉ
-- chuyển pending -> trạng thái cuối, bất biến sau đó, quản trị hệ thống không đọc yêu cầu của người khác.
-- Dữ liệu giả lập. 8 lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T64. (a) Cong dan tao yeu cau cua chinh minh -> THANH CONG; tao thay cong dan khac -> BI CHAN; trung yeu cau dang cho -> BI CHAN; ma bam khong phai bam cua chuoi -> BI CHAN'
SET app.actor_kind = 'citizen';
SET app.actor_id = '00000000-0000-4000-8000-0000000c6401';
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.signing_request (id, citizen_id, provider_code, provider_request_ref, action_code, target_type,
  target_id, canonical_json, signed_digest, display_text, expires_at)
VALUES ('00000000-0000-4000-8000-0000000f6401', '00000000-0000-4000-8000-0000000c6401', 'ca_mock', 'gia-lap-req-641',
        'case.submit', 'transaction_case', 'gia-lap-641', convert_to('{"a":641}', 'UTF8'),
        sha256(convert_to('{"a":641}', 'UTF8')), 'Ky gui ho so gia lap', now() + interval '5 minutes');
INSERT INTO document.signing_request (citizen_id, provider_code, provider_request_ref, action_code, target_type,
  target_id, canonical_json, signed_digest, expires_at)
VALUES ('00000000-0000-4000-8000-0000000c6402', 'ca_mock', 'gia-lap-req-642', 'case.submit', 'transaction_case',
        'gia-lap-642', convert_to('{"a":642}', 'UTF8'), sha256(convert_to('{"a":642}', 'UTF8')), now() + interval '5 minutes');
INSERT INTO document.signing_request (citizen_id, provider_code, provider_request_ref, action_code, target_type,
  target_id, canonical_json, signed_digest, expires_at)
VALUES ('00000000-0000-4000-8000-0000000c6401', 'ca_mock', 'gia-lap-req-643', 'case.submit', 'transaction_case',
        'gia-lap-641', convert_to('{"a":641}', 'UTF8'), sha256(convert_to('{"a":641}', 'UTF8')), now() + interval '5 minutes');
INSERT INTO document.signing_request (citizen_id, provider_code, provider_request_ref, action_code, target_type,
  target_id, canonical_json, signed_digest, expires_at)
VALUES ('00000000-0000-4000-8000-0000000c6401', 'ca_mock', 'gia-lap-req-644', 'case.submit', 'transaction_case',
        'gia-lap-644', convert_to('{"a":644}', 'UTF8'), sha256('khac'::bytea), now() + interval '5 minutes');
:xoa_ngu_canh
\echo ''
\echo '### T64. (b) Can bo tao yeu cau khong co gan chung thu -> BI CHAN; co gan -> THANH CONG'
SET app.actor_kind = 'officer';
SET app.actor_id = '00000000-0000-0000-0000-0000000b0a02';
SET app.roles = '{verification_officer}';
SET SESSION AUTHORIZATION svc_document;
INSERT INTO document.signing_request (officer_id, provider_code, provider_request_ref, action_code, target_type,
  target_id, target_version, canonical_json, signed_digest, expires_at)
VALUES ('00000000-0000-0000-0000-0000000b0a02', 'ca_mock', 'gia-lap-req-645', 'case.approve', 'transaction_case',
        'gia-lap-645', '3', convert_to('{"a":645}', 'UTF8'), sha256(convert_to('{"a":645}', 'UTF8')), now() + interval '5 minutes');
INSERT INTO document.signing_request (id, officer_id, binding_id, provider_code, provider_request_ref, action_code,
  target_type, target_id, target_version, canonical_json, signed_digest, expires_at)
SELECT '00000000-0000-4000-8000-0000000f6406', '00000000-0000-0000-0000-0000000b0a02', b.id, 'ca_mock', 'gia-lap-req-646',
       'case.approve', 'transaction_case', 'gia-lap-646', '3', convert_to('{"a":646}', 'UTF8'),
       sha256(convert_to('{"a":646}', 'UTF8')), now() + interval '5 minutes'
  FROM document.signer_certificate_binding b
 WHERE b.officer_id = '00000000-0000-0000-0000-0000000b0a02' AND b.status = 'active';
:xoa_ngu_canh
\echo ''
\echo '### T64. (c) Ky xong thieu signature_id -> BI CHAN; ky xong du -> THANH CONG; doi signed -> expired -> BI CHAN; sua chuoi JCS -> BI CHAN; DELETE -> BI CHAN'
SET app.actor_kind = 'citizen';
SET app.actor_id = '00000000-0000-4000-8000-0000000c6401';
SET SESSION AUTHORIZATION svc_document;
UPDATE document.signing_request SET status = 'signed', certificate_serial = '1a2b641', completed_at = now(),
       version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6401';
UPDATE document.signing_request SET status = 'signed', signature_id = 'GL-SIG-641', certificate_serial = '1a2b641',
       signed_at = now(), completed_at = now(), version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6401';
UPDATE document.signing_request SET status = 'expired', status_reason = 'expired_unconfirmed', signature_id = NULL,
       certificate_serial = NULL, signed_at = NULL, version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6401';
:xoa_ngu_canh
SET app.actor_kind = 'officer';
SET app.actor_id = '00000000-0000-0000-0000-0000000b0a02';
SET app.roles = '{verification_officer}';
SET SESSION AUTHORIZATION svc_document;
UPDATE document.signing_request SET canonical_json = convert_to('{"a":0}', 'UTF8'),
       signed_digest = sha256(convert_to('{"a":0}', 'UTF8')), status = 'rejected', status_reason = 'declined_by_signer',
       completed_at = now(), version = version + 1
 WHERE id = '00000000-0000-4000-8000-0000000f6406';
:xoa_ngu_canh
DELETE FROM document.signing_request WHERE id = '00000000-0000-4000-8000-0000000f6401';
\echo ''
\echo '### T64. (d) Doc: cong dan -> 1 dong cua minh; quan tri he thong -> 0 dong (rang buoc 9)'
SET app.actor_kind = 'citizen';
SET app.actor_id = '00000000-0000-4000-8000-0000000c6401';
SET SESSION AUTHORIZATION svc_document;
SELECT status, signature_id FROM document.signing_request ORDER BY created_at;
:xoa_ngu_canh
:quan_tri
SET SESSION AUTHORIZATION svc_document;
SELECT count(*) AS so_yeu_cau_quan_tri_doc FROM document.signing_request;
:xoa_ngu_canh

-- -----------------------------------------------------------------------------
-- T65: phân biệt rejected và returned (task T2.C12, transaction V007, báo cáo V2 lần 3 lỗi L10; luật đã chốt,
-- cách chặn là đề xuất của tài liệu). Mẫu 'supplement_expired' ngừng dùng và không bật lại được; dòng 'reject'
-- chỉ nhận mẫu đang hiệu lực; reject chỉ tới rejected, return chỉ tới returned, dòng vào returned không mang
-- mã lý do từ chối. 6 lệnh BI CHAN. Chạy bằng siêu người dùng (bảng bất biến, kiểm CHECK và trigger).
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T65. (a) supplement_expired da ngung dung (f); bat lai -> BI CHAN'
SELECT code, is_active FROM "transaction".reject_reason WHERE code = 'supplement_expired';
UPDATE "transaction".reject_reason SET is_active = true, version = version + 1 WHERE code = 'supplement_expired';
\echo ''
\echo '### T65. (b) reject voi supplement_expired -> BI CHAN; reject voi mau vua ngung dung (rollback) -> BI CHAN; reject voi mau dang hieu luc -> THANH CONG'
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reject_reason_code, legal_basis_snapshot, signature_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','awaiting_supplement','rejected','reject','officer','00000000-0000-0000-0000-0000000b0a01','supplement_expired','Quy dinh ve thu tuc hanh chinh','sig-gia-lap-65a');
BEGIN;
UPDATE "transaction".reject_reason SET is_active = false, version = version + 1 WHERE code = 'price_declaration_invalid';
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reject_reason_code, legal_basis_snapshot, signature_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','verifying','rejected','reject','officer','00000000-0000-0000-0000-0000000b0a01','price_declaration_invalid','Luat Dat dai 2024','sig-gia-lap-65b');
ROLLBACK;
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reject_reason_code, legal_basis_snapshot, signature_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','verifying','rejected','reject','officer','00000000-0000-0000-0000-0000000b0a01','document_invalid','Luat Dat dai 2024','sig-gia-lap-65c');
\echo ''
\echo '### T65. (c) reject toi returned -> BI CHAN; return toi rejected -> BI CHAN; return kem reject_reason_code -> BI CHAN; return toi returned -> THANH CONG'
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, actor_officer_id, reject_reason_code, legal_basis_snapshot, signature_id)
VALUES ('00000000-0000-0000-0000-00000000ca11','awaiting_supplement','returned','reject','officer','00000000-0000-0000-0000-0000000b0a01','document_invalid','Luat Dat dai 2024','sig-gia-lap-65d');
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind)
VALUES ('00000000-0000-0000-0000-00000000ca11','awaiting_supplement','rejected','return','system');
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind, reject_reason_code)
VALUES ('00000000-0000-0000-0000-00000000ca11','awaiting_supplement','returned','return','system','document_invalid');
INSERT INTO "transaction".case_state_history (case_id, from_state, to_state, action_code, actor_kind)
VALUES ('00000000-0000-0000-0000-00000000ca11','awaiting_supplement','returned','return','system');

-- -----------------------------------------------------------------------------
-- T66: hợp đồng dòng tiền và tích hợp (task T3.C1, đề xuất của tài liệu; identity V005, transaction V008,
-- land_parcel V013, reporting V004). Bộ đếm order_code toàn thành phố; căn cứ đóng tranh chấp tiền cọc;
-- gắn bên giao dịch; khoá dòng đối soát của hàng đợi e_treasury_ref; theo dõi tờ khai thuế; mã hồ sơ trong
-- nhật ký gọi kết nối; report_code mới. 10 lệnh BI CHAN. Chạy bằng siêu người dùng.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T66. (a) 93 ma quyen, 196 dong gan quyen; hai khoa cau hinh moi (fee_schedule_hdnd moi muc null)'
SELECT count(*) AS so_ma_quyen FROM identity.permission;
SELECT count(*) AS so_dong_gan FROM identity.role_permission;
SELECT key, value FROM "transaction".system_setting
 WHERE key IN ('escrow_release_due_working_days', 'fee_schedule_hdnd') ORDER BY key;
\echo ''
\echo '### T66. (b) bo dem payment_order 2026: lan 1 -> 1, lan 2 -> 2 (THANH CONG); code_kind la -> BI CHAN; nam 2024 -> BI CHAN'
INSERT INTO "transaction".business_code_sequence (code_kind, code_year) VALUES ('payment_order', 2026)
ON CONFLICT (code_kind, code_year) DO UPDATE SET last_value = business_code_sequence.last_value + 1
RETURNING last_value;
INSERT INTO "transaction".business_code_sequence (code_kind, code_year) VALUES ('payment_order', 2026)
ON CONFLICT (code_kind, code_year) DO UPDATE SET last_value = business_code_sequence.last_value + 1
RETURNING last_value;
INSERT INTO "transaction".business_code_sequence (code_kind, code_year) VALUES ('receipt', 2026);
INSERT INTO "transaction".business_code_sequence (code_kind, code_year) VALUES ('payment_order', 2024);
\echo ''
\echo '### T66. (c) dong tranh chap thieu so van ban -> BI CHAN; loai can cu la -> BI CHAN; du can cu -> THANH CONG (rollback)'
BEGIN;
INSERT INTO "transaction".escrow_deposit (id, case_id, depositor_party_id, amount_vnd, treasury_account, treasury_account_masked,
                                          status, deposited_at, hold_until, dispute_opened_at)
SELECT '00000000-0000-0000-0000-0000000e5c01', '00000000-0000-0000-0000-00000000ca11', p.id, 50000000, 'GL-TK-01', '•••• 0001',
       'disputed', '2026-12-10 09:00:00+07', '2027-01-09 09:00:00+07', '2026-12-11 09:00:00+07'
  FROM "transaction".case_party p WHERE p.case_id = '00000000-0000-0000-0000-00000000ca11' LIMIT 1;
SAVEPOINT t66c1;
UPDATE "transaction".escrow_deposit SET status = 'holding', dispute_closed_at = now(),
       dispute_resolution_kind = 'court_judgment', resolution_basis = 'Ban an gia lap',
       dispute_resolution_document_date = DATE '2026-12-12',
       dispute_resolution_document_sha256 = decode(repeat('ab', 32), 'hex')
 WHERE id = '00000000-0000-0000-0000-0000000e5c01';
ROLLBACK TO SAVEPOINT t66c1;
UPDATE "transaction".escrow_deposit SET dispute_resolution_kind = 'platform_ruling'
 WHERE id = '00000000-0000-0000-0000-0000000e5c01';
ROLLBACK TO SAVEPOINT t66c1;
UPDATE "transaction".escrow_deposit SET status = 'holding', dispute_closed_at = now(),
       dispute_resolution_kind = 'parties_agreement_notarized', resolution_basis = 'Thoa thuan gia lap',
       dispute_resolution_document_no = 'GL-VB-01', dispute_resolution_document_date = DATE '2026-12-12',
       dispute_resolution_document_sha256 = decode(repeat('ab', 32), 'hex')
 WHERE id = '00000000-0000-0000-0000-0000000e5c01';
SELECT status, dispute_resolution_kind FROM "transaction".escrow_deposit WHERE id = '00000000-0000-0000-0000-0000000e5c01';
ROLLBACK;
\echo ''
\echo '### T66. (d) gan ben giao dich: citizen_link_method khong co citizen_id -> BI CHAN; khong co citizen_linked_at -> BI CHAN'
UPDATE "transaction".case_party SET citizen_link_method = 'national_id_hash_match', citizen_linked_at = now()
 WHERE case_id = '00000000-0000-0000-0000-00000000ca12' AND role = 'donor';
UPDATE "transaction".case_party SET citizen_link_method = 'creator'
 WHERE case_id = '00000000-0000-0000-0000-00000000ca11' AND role = 'transferor';
\echo ''
\echo '### T66. (e) e_treasury_ref: hai dong doi soat khac nhau cung mo -> THANH CONG; trung dong doi soat -> BI CHAN; khoa doi soat o loi khac -> BI CHAN'
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, treasury_reconciliation_id)
VALUES ('treasury', 'e_treasury_ref', 'Gia lap T66 dong 1', '00000000-0000-0000-0000-0000000e6601'),
       ('treasury', 'e_treasury_ref', 'Gia lap T66 dong 2', '00000000-0000-0000-0000-0000000e6602');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, treasury_reconciliation_id)
VALUES ('treasury', 'e_treasury_ref', 'Gia lap T66 trung', '00000000-0000-0000-0000-0000000e6601');
INSERT INTO land_parcel.sync_error_queue (endpoint_code, error_code, error_message, ilis_parcel_id, treasury_reconciliation_id)
VALUES ('ilis', 'e_area_diff', 'Gia lap T66 sai loai', 'GL-ILIS-661', '00000000-0000-0000-0000-0000000e6603');
SELECT count(*) AS so_dong_e_treasury_ref FROM land_parcel.sync_error_queue WHERE treasury_reconciliation_id IS NOT NULL;
DELETE FROM land_parcel.sync_error_queue WHERE treasury_reconciliation_id IS NOT NULL;
\echo ''
\echo '### T66. (f) theo doi to khai: determined khong co ket qua -> BI CHAN; processing -> THANH CONG'
INSERT INTO land_parcel.tax_declaration_tracking (declaration_ref, case_id, case_code, status)
VALUES ('00000000-0000-0000-0000-0000000e6611', '00000000-0000-0000-0000-00000000ca11', 'CT-GL-911-001', 'determined');
INSERT INTO land_parcel.tax_declaration_tracking (declaration_ref, case_id, case_code)
VALUES ('00000000-0000-0000-0000-0000000e6612', '00000000-0000-0000-0000-00000000ca11', 'CT-GL-911-001');
DELETE FROM land_parcel.tax_declaration_tracking WHERE declaration_ref = '00000000-0000-0000-0000-0000000e6612';
\echo ''
\echo '### T66. (g) nhat ky goi ket noi: case_code sai dang -> BI CHAN; dung dang -> THANH CONG'
INSERT INTO land_parcel.integration_call_log (occurred_at, endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture, case_code)
VALUES ('2026-12-10 09:00:00+07','tax','submit_declaration','/tax/v1/declarations','ok',80,'tr-66a','outbound', true, 'none', 'ho-so-1');
INSERT INTO land_parcel.integration_call_log (occurred_at, endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture, case_code)
VALUES ('2026-12-10 09:00:00+07','tax','submit_declaration','/tax/v1/declarations','ok',80,'tr-66b','outbound', true, 'none', 'CT-GL-911-001');
\echo ''
\echo '### T66. (h) report_code integration_call_log, treasury_reconciliation co trong CHECK'
SELECT pg_get_constraintdef(oid) LIKE '%integration_call_log%treasury_reconciliation%' AS co_hai_ma_moi
  FROM pg_constraint WHERE conname = 'chk_export_report_code';

-- -----------------------------------------------------------------------------
-- T67: hợp đồng sau đợt 3a'/3b (task T3.C2, đề xuất của tài liệu; transaction V009). Chỉ mục duy nhất
-- case_party xét băm số định danh khi chưa gắn công dân; vai người nộp theo vai bên nộp; loại đơn nộp tiền;
-- số đăng ký thế chấp; trường mới của artboard ba hình thức. 7 lệnh BI CHAN. Chạy bằng siêu người dùng.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T67. (a) hai ben nhan tang cho chua gan cong dan, khac bam -> THANH CONG; trung bam -> BI CHAN;'
\echo '###        dong da gan va dong chua gan cung bam -> BI CHAN; hai dong khong dinh danh cung vai -> BI CHAN'
INSERT INTO "transaction".case_party (id, case_id, role, full_name, national_id_hash)
VALUES ('00000000-0000-0000-0000-0000000e6701','00000000-0000-0000-0000-00000000ca12','donee','Nguoi nhan gia lap 1', sha256('gl-cccd-1'::bytea)),
       ('00000000-0000-0000-0000-0000000e6702','00000000-0000-0000-0000-00000000ca12','donee','Nguoi nhan gia lap 2', sha256('gl-cccd-2'::bytea));
INSERT INTO "transaction".case_party (case_id, role, full_name, national_id_hash)
VALUES ('00000000-0000-0000-0000-00000000ca12','donee','Nguoi nhan gia lap 1 lap lai', sha256('gl-cccd-1'::bytea));
INSERT INTO "transaction".case_party (case_id, role, citizen_id, full_name, national_id_hash)
VALUES ('00000000-0000-0000-0000-00000000ca12','donee','00000000-0000-0000-0000-0000000c0e67','Nguoi nhan gia lap 2 da gan', sha256('gl-cccd-2'::bytea));
INSERT INTO "transaction".case_party (case_id, role, full_name)
VALUES ('00000000-0000-0000-0000-00000000ca12','donor','Nguoi gia lap khong dinh danh');
SELECT count(*) AS so_ben_nhan_tang_cho FROM "transaction".case_party
 WHERE case_id = '00000000-0000-0000-0000-00000000ca12' AND role = 'donee';
\echo ''
\echo '### T67. (b) fee_payer_role 9 gia tri, fee_type co mortgage_registration_fee; fee_schedule_hdnd co muc the chap (null)'
SELECT enum_range(NULL::"transaction".fee_payer_role) AS fee_payer_role;
SELECT 'mortgage_registration_fee' = ANY (enum_range(NULL::"transaction".fee_type)::text[]) AS co_phi_dang_ky_the_chap;
SELECT value ? 'mortgage_registration_fee_vnd' AS co_khoa, value -> 'mortgage_registration_fee_vnd' AS muc
  FROM "transaction".system_setting WHERE key = 'fee_schedule_hdnd';
\echo ''
\echo '### T67. (c) fee_item payer_role transferee cho ben nhan tang cho -> BI CHAN; donee -> THANH CONG'
INSERT INTO "transaction".fee_item (case_id, fee_type, name, amount_vnd, payer_role, payer_party_id)
VALUES ('00000000-0000-0000-0000-00000000ca12','registration_fee','Le phi truoc ba',1000000,'transferee','00000000-0000-0000-0000-0000000e6701');
INSERT INTO "transaction".fee_item (case_id, fee_type, name, amount_vnd, payer_role, payer_party_id)
VALUES ('00000000-0000-0000-0000-00000000ca12','registration_fee','Le phi truoc ba',1000000,'donee','00000000-0000-0000-0000-0000000e6701');
DELETE FROM "transaction".fee_item WHERE case_id = '00000000-0000-0000-0000-00000000ca12';
\echo ''
\echo '### T67. (d) payment_order order_kind la -> BI CHAN; mac dinh fee'
INSERT INTO "transaction".payment_order (order_code, case_id, payer_party_id, total_amount_vnd, method, beneficiary_name,
                                         beneficiary_account, idempotency_key, order_kind)
VALUES ('DN-2026-967001','00000000-0000-0000-0000-00000000ca12','00000000-0000-0000-0000-0000000e6701',1000000,'online_gateway',
        'Kho bac gia lap','GL-TK-67','gl-t67-1','refund');
SELECT column_default FROM information_schema.columns
 WHERE table_schema = 'transaction' AND table_name = 'payment_order' AND column_name = 'order_kind';
\echo ''
\echo '### T67. (e) the chap: registered_at khong co registration_no -> BI CHAN; co so -> THANH CONG (rollback)'
BEGIN;
INSERT INTO "transaction".case_party (id, case_id, role, party_kind, full_name)
VALUES ('00000000-0000-0000-0000-0000000e6711','00000000-0000-0000-0000-00000000ca13','mortgagee','organization','To chuc tin dung gia lap');
INSERT INTO "transaction".case_mortgage_detail (id, case_id, mortgagee_party_id, credit_institution_name, secured_amount_vnd, term_from)
VALUES ('00000000-0000-0000-0000-0000000e6712','00000000-0000-0000-0000-00000000ca13','00000000-0000-0000-0000-0000000e6711',
        'To chuc tin dung gia lap', 500000000, DATE '2027-01-01');
SAVEPOINT t67e;
UPDATE "transaction".case_mortgage_detail SET registered_at = now() WHERE id = '00000000-0000-0000-0000-0000000e6712';
ROLLBACK TO SAVEPOINT t67e;
UPDATE "transaction".case_mortgage_detail SET registered_at = now(), registration_no = 'DKTC-GL-67'
 WHERE id = '00000000-0000-0000-0000-0000000e6712';
ROLLBACK;
DELETE FROM "transaction".case_party WHERE id IN ('00000000-0000-0000-0000-0000000e6701', '00000000-0000-0000-0000-0000000e6702');
\echo ''
\echo '### T67. (f) ca nhan co ma so doanh nghiep -> BI CHAN; lease_rent_cycle co semiannual giua quarterly va yearly'
INSERT INTO "transaction".case_party (case_id, role, full_name, national_id_hash, tax_code)
VALUES ('00000000-0000-0000-0000-00000000ca13','lessee','Nguoi thue gia lap', sha256('gl-cccd-67f'::bytea), '1800000000');
SELECT enum_range(NULL::"transaction".lease_rent_cycle) AS lease_rent_cycle;

-- -----------------------------------------------------------------------------
-- T68 (task T3.C3, đề xuất của tài liệu; shared V005): Giấy chứng nhận hiện có lúc lập hồ sơ.
-- new_certificate_id không được trùng current_certificate_id (chk_case_new_certificate_differs);
-- current_certificate_id đã ghi thì không đổi, không xoá (trg_case_current_certificate_immutable_upd).
-- Dữ liệu giả lập, cuộn lại toàn bộ.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T68. (a) hoan tat voi new_certificate_id trung giay hien co -> BI CHAN; giay khac -> THANH CONG'
BEGIN;
INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, land_type_code, area_m2, term_type)
VALUES ('00000000-0000-0000-0000-00000000a068','GIA-LAP-68','968','001','92','ODT',150.00,'indefinite');
INSERT INTO shared.transaction_case (id, case_code, case_type, state, parcel_id, admin_unit_code, publish_listing,
                                     current_certificate_id)
VALUES ('00000000-0000-0000-0000-00000000c068','TC-GL-968-001','gift','received','00000000-0000-0000-0000-00000000a068','92',
        false, '00000000-0000-0000-0000-0000000ce681');
SAVEPOINT t68a;
UPDATE shared.transaction_case SET new_certificate_id = '00000000-0000-0000-0000-0000000ce681'
 WHERE id = '00000000-0000-0000-0000-00000000c068';
ROLLBACK TO SAVEPOINT t68a;
UPDATE shared.transaction_case SET new_certificate_id = '00000000-0000-0000-0000-0000000ce682'
 WHERE id = '00000000-0000-0000-0000-00000000c068';
\echo ''
\echo '### T68. (b) doi current_certificate_id da ghi -> BI CHAN; xoa ve null -> BI CHAN'
SAVEPOINT t68b;
UPDATE shared.transaction_case SET current_certificate_id = '00000000-0000-0000-0000-0000000ce683'
 WHERE id = '00000000-0000-0000-0000-00000000c068';
ROLLBACK TO SAVEPOINT t68b;
UPDATE shared.transaction_case SET current_certificate_id = NULL
 WHERE id = '00000000-0000-0000-0000-00000000c068';
ROLLBACK TO SAVEPOINT t68b;
\echo ''
\echo '### T68. (c) ho so chua co giay hien co (null): ghi lan dau -> THANH CONG; new_certificate_id bat ky -> THANH CONG'
INSERT INTO shared.transaction_case (id, case_code, case_type, state, parcel_id, admin_unit_code, publish_listing)
VALUES ('00000000-0000-0000-0000-00000000c069','TC-GL-968-002','lease','draft','00000000-0000-0000-0000-00000000a068','92',
        false);
UPDATE shared.transaction_case SET new_certificate_id = '00000000-0000-0000-0000-0000000ce681'
 WHERE id = '00000000-0000-0000-0000-00000000c069';
UPDATE shared.transaction_case SET current_certificate_id = '00000000-0000-0000-0000-0000000ce684'
 WHERE id = '00000000-0000-0000-0000-00000000c069';
SELECT case_code, current_certificate_id IS NOT NULL AS co_giay_hien_co, new_certificate_id IS NOT NULL AS co_giay_moi
  FROM shared.transaction_case WHERE parcel_id = '00000000-0000-0000-0000-00000000a068' ORDER BY case_code;
ROLLBACK;

-- -----------------------------------------------------------------------------
-- T69 (task T3.C4, từ báo cáo V3 ghi nhận G-02): tổng phần nhận thừa kế (BR-081).
-- Hai lớp chặn: check_case_submit_requirements (trigger trg_case_submit_requirements, schema
-- shared) ở bước draft -> submitted với chia theo tỷ lệ; check_heir_share_total (ba trigger
-- trg_heir_share_total_ins, _upd, _del trên transaction.case_party) mỗi khi đổi bên nhận của
-- hồ sơ đã gửi, theo tỷ lệ và theo diện tích. Hồ sơ draft được khai dần, không bị chặn.
-- Dữ liệu giả lập, cuộn lại toàn bộ.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T69. (a) draft: khai hai nguoi nhan 60 + 30 -> THANH CONG; gui ho so khi tong 90 -> BI CHAN'
BEGIN;
INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, land_type_code, area_m2, term_type)
VALUES ('00000000-0000-0000-0000-00000000a069','GIA-LAP-69','969','001','92','ODT',300.00,'indefinite'),
       ('00000000-0000-0000-0000-00000000a070','GIA-LAP-70','969','002','92','ODT',300.00,'indefinite');
INSERT INTO shared.transaction_case (id, case_code, case_type, state, parcel_id, admin_unit_code, publish_listing)
VALUES ('00000000-0000-0000-0000-00000000c691','TK-GL-969-001','inheritance','draft','00000000-0000-0000-0000-00000000a069','92', false),
       ('00000000-0000-0000-0000-00000000c692','TK-GL-969-002','inheritance','draft','00000000-0000-0000-0000-00000000a070','92', false);
INSERT INTO "transaction".case_party (id, case_id, role, full_name, national_id_hash, share_pct, share_area_m2)
VALUES ('00000000-0000-0000-0000-0000000e6900','00000000-0000-0000-0000-00000000c691','decedent','Nguoi de lai gia lap', sha256('gl-cccd-690'::bytea), NULL, NULL),
       ('00000000-0000-0000-0000-0000000e6901','00000000-0000-0000-0000-00000000c691','heir','Nguoi nhan gia lap 1', sha256('gl-cccd-691'::bytea), 60, NULL),
       ('00000000-0000-0000-0000-0000000e6902','00000000-0000-0000-0000-00000000c691','heir','Nguoi nhan gia lap 2', sha256('gl-cccd-692'::bytea), 30, NULL),
       ('00000000-0000-0000-0000-0000000e6910','00000000-0000-0000-0000-00000000c692','decedent','Nguoi de lai gia lap', sha256('gl-cccd-690'::bytea), NULL, NULL),
       ('00000000-0000-0000-0000-0000000e6911','00000000-0000-0000-0000-00000000c692','heir','Nguoi nhan gia lap 1', sha256('gl-cccd-691'::bytea), NULL, 100.00),
       ('00000000-0000-0000-0000-0000000e6912','00000000-0000-0000-0000-00000000c692','heir','Nguoi nhan gia lap 2', sha256('gl-cccd-692'::bytea), NULL, 200.00);
INSERT INTO "transaction".case_inheritance_detail (case_id, decedent_party_id, basis, share_mode)
VALUES ('00000000-0000-0000-0000-00000000c691','00000000-0000-0000-0000-0000000e6900','law','percentage'),
       ('00000000-0000-0000-0000-00000000c692','00000000-0000-0000-0000-0000000e6910','law','area');
SAVEPOINT t69a;
UPDATE shared.transaction_case SET state = 'submitted' WHERE id = '00000000-0000-0000-0000-00000000c691';
ROLLBACK TO SAVEPOINT t69a;
\echo ''
\echo '### T69. (b) sua 30 -> 40 khi con draft roi gui ho so -> THANH CONG'
UPDATE "transaction".case_party SET share_pct = 40 WHERE id = '00000000-0000-0000-0000-0000000e6902';
UPDATE shared.transaction_case SET state = 'submitted' WHERE id = '00000000-0000-0000-0000-00000000c691';
\echo ''
\echo '### T69. (c) ho so da gui: sua 40 -> 30 -> BI CHAN (_upd); xoa mot nguoi nhan -> BI CHAN (_del); them nguoi nhan 10 -> BI CHAN (_ins)'
SAVEPOINT t69c;
UPDATE "transaction".case_party SET share_pct = 30 WHERE id = '00000000-0000-0000-0000-0000000e6902';
ROLLBACK TO SAVEPOINT t69c;
DELETE FROM "transaction".case_party WHERE id = '00000000-0000-0000-0000-0000000e6902';
ROLLBACK TO SAVEPOINT t69c;
INSERT INTO "transaction".case_party (case_id, role, full_name, national_id_hash, share_pct)
VALUES ('00000000-0000-0000-0000-00000000c691','heir','Nguoi nhan gia lap 3', sha256('gl-cccd-693'::bytea), 10);
ROLLBACK TO SAVEPOINT t69c;
\echo ''
\echo '### T69. (d) chia lai trong mot cau lenh (60/40 -> 50/50) -> THANH CONG'
UPDATE "transaction".case_party SET share_pct = 50
 WHERE id IN ('00000000-0000-0000-0000-0000000e6901','00000000-0000-0000-0000-0000000e6902');
\echo ''
\echo '### T69. (e) chia theo dien tich, ho so da gui: tong 300 = dien tich thua -> THANH CONG; sua thanh tong 250 -> BI CHAN'
UPDATE shared.transaction_case SET state = 'submitted' WHERE id = '00000000-0000-0000-0000-00000000c692';
SAVEPOINT t69e;
UPDATE "transaction".case_party SET share_area_m2 = 150.00 WHERE id = '00000000-0000-0000-0000-0000000e6912';
ROLLBACK TO SAVEPOINT t69e;
SELECT tc.case_code, cid.share_mode, sum(cp.share_pct) AS tong_ty_le, sum(cp.share_area_m2) AS tong_dien_tich
  FROM shared.transaction_case tc
  JOIN "transaction".case_inheritance_detail cid ON cid.case_id = tc.id
  JOIN "transaction".case_party cp ON cp.case_id = tc.id AND cp.role = 'heir'
 WHERE tc.parcel_id IN ('00000000-0000-0000-0000-00000000a069','00000000-0000-0000-0000-00000000a070')
 GROUP BY tc.case_code, cid.share_mode ORDER BY tc.case_code;
ROLLBACK;

-- -----------------------------------------------------------------------------
-- T70 (task T4.C0, đề xuất của tài liệu; land_parcel V014): bản chiếu hồ sơ đang mở của thửa
-- land_parcel.parcel_open_case, nguồn MyParcel.open_case (docs/04 QT-P7). Chạy dưới svc_land_parcel,
-- phiên system toàn thành phố (như lời gọi gRPC SetParcelCaseHold). Dữ liệu giả lập, cuộn lại toàn bộ.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T70. (a) svc_land_parcel, phien system: them dong -> THANH CONG; (b) trung (parcel_id, case_id), case_code rong, case_code co khoang trang hai dau, UPDATE -> 4 lenh BI CHAN; (c) DELETE -> THANH CONG; (d) cong dan khong dung ten thua doc 0 dong'
BEGIN;
INSERT INTO shared.land_parcel (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, land_type_code, area_m2, term_type)
VALUES ('00000000-0000-0000-0000-00000000a071','GIA-LAP-71','971','001','92','ODT',200.00,'indefinite');
SET SESSION AUTHORIZATION svc_land_parcel;
SET LOCAL app.actor_kind = 'system';
SET LOCAL app.city_wide = 'on';
INSERT INTO land_parcel.parcel_open_case (parcel_id, case_id, case_code)
VALUES ('00000000-0000-0000-0000-00000000a071','00000000-0000-0000-0000-00000000c711','CT-GL-971-001');
SAVEPOINT t70b;
INSERT INTO land_parcel.parcel_open_case (parcel_id, case_id, case_code)
VALUES ('00000000-0000-0000-0000-00000000a071','00000000-0000-0000-0000-00000000c711','CT-GL-971-001');
ROLLBACK TO SAVEPOINT t70b;
INSERT INTO land_parcel.parcel_open_case (parcel_id, case_id, case_code)
VALUES ('00000000-0000-0000-0000-00000000a071','00000000-0000-0000-0000-00000000c712','');
ROLLBACK TO SAVEPOINT t70b;
INSERT INTO land_parcel.parcel_open_case (parcel_id, case_id, case_code)
VALUES ('00000000-0000-0000-0000-00000000a071','00000000-0000-0000-0000-00000000c713',' CT-GL-971-003');
ROLLBACK TO SAVEPOINT t70b;
UPDATE land_parcel.parcel_open_case SET held_at = now()
 WHERE parcel_id = '00000000-0000-0000-0000-00000000a071';
ROLLBACK TO SAVEPOINT t70b;
SELECT case_code FROM land_parcel.parcel_open_case
 WHERE parcel_id = '00000000-0000-0000-0000-00000000a071' ORDER BY held_at DESC LIMIT 1;
\echo '### T70. (d) cong dan khong dung ten thua doc 0 dong'
SET LOCAL app.actor_kind = 'citizen';
SET LOCAL app.actor_id = '00000000-0000-0000-0000-0000000c7001';
SELECT count(*) AS cong_dan_khac_thay FROM land_parcel.parcel_open_case;
\echo '### T70. (c) DELETE -> THANH CONG'
SET LOCAL app.actor_kind = 'system';
DELETE FROM land_parcel.parcel_open_case
 WHERE parcel_id = '00000000-0000-0000-0000-00000000a071' AND case_id = '00000000-0000-0000-0000-00000000c711';
SELECT count(*) AS con_lai FROM land_parcel.parcel_open_case
 WHERE parcel_id = '00000000-0000-0000-0000-00000000a071';
ROLLBACK;
RESET SESSION AUTHORIZATION;
RESET ALL;

-- -----------------------------------------------------------------------------
-- T71 (task T4.C1, đề xuất của tài liệu; document V007): lịch sử phiên bản danh mục thời hạn, cờ giữ lại vì lý do
-- pháp lý mức hồ sơ, dấu đã tiêu huỷ trên giấy tờ, chính sách hàng của retention_due_item. Dữ liệu giả lập,
-- cuộn lại toàn bộ. Chín lệnh BI CHAN.
-- -----------------------------------------------------------------------------
\echo ''
\echo '### T71. (a) sua retention_policy khong tang version -> BI CHAN; tang version -> THANH CONG, lich su 2 dong; (b) DELETE retention_policy -> BI CHAN; (c) UPDATE retention_policy_history -> BI CHAN'
BEGIN;
INSERT INTO document.retention_policy (code, name, document_group, retention_months, is_permanent,
  start_event, action_on_expiry, legal_basis, effective_from)
VALUES ('gia_lap_t71', 'Nhóm giả lập T71', 'Giấy tờ giả lập', 12, false,
  'case_completed', 'destroy', 'Căn cứ giả lập T71', DATE '2026-01-01');
SAVEPOINT t71a;
UPDATE document.retention_policy SET retention_months = 6 WHERE code = 'gia_lap_t71';
ROLLBACK TO SAVEPOINT t71a;
UPDATE document.retention_policy SET retention_months = 24, version = version + 1 WHERE code = 'gia_lap_t71';
SELECT policy_version, operation, retention_months FROM document.retention_policy_history
 WHERE policy_code = 'gia_lap_t71' ORDER BY policy_version;
SAVEPOINT t71b;
DELETE FROM document.retention_policy WHERE code = 'gia_lap_t71';
ROLLBACK TO SAVEPOINT t71b;
UPDATE document.retention_policy_history SET retention_months = 1 WHERE policy_code = 'gia_lap_t71';
ROLLBACK TO SAVEPOINT t71b;
\echo '### T71. (d) co thu hai dang hieu luc cho cung ho so -> BI CHAN; (e) xac nhan tieu huy giay to cua ho so dang co co -> BI CHAN; (f) go co khong ly do -> BI CHAN; go co co ly do -> THANH CONG; xac nhan -> THANH CONG'
INSERT INTO document.case_document (id, case_id, document_type_code, file_name, storage_key, mime_type, size_bytes, sha256)
VALUES ('00000000-0000-0000-0000-0000000d7101', '00000000-0000-0000-0000-00000000c714', 'certificate_scan',
  'gia-lap.pdf', 'gia-lap/t71.pdf', 'application/pdf', 10, decode(repeat('ab', 32), 'hex'));
INSERT INTO document.retention_legal_hold (id, case_id, case_code, admin_unit_code, reason, set_by_officer_id)
VALUES ('00000000-0000-0000-0000-0000000e7101', '00000000-0000-0000-0000-00000000c714', 'CT-GL-971-014', '92',
  'Toà án thụ lý vụ án giả lập', '00000000-0000-0000-0000-0000000f7101');
SAVEPOINT t71d;
INSERT INTO document.retention_legal_hold (case_id, case_code, admin_unit_code, reason, set_by_officer_id)
VALUES ('00000000-0000-0000-0000-00000000c714', 'CT-GL-971-014', '92', 'Lần hai', '00000000-0000-0000-0000-0000000f7101');
ROLLBACK TO SAVEPOINT t71d;
INSERT INTO document.retention_due_item (id, policy_code, policy_version, target_type, target_id, target_label, admin_unit_code,
  retention_started_at, retention_expired_at)
VALUES ('00000000-0000-0000-0000-0000000d7102', 'gia_lap_t71', 2, 'case_document', '00000000-0000-0000-0000-0000000d7101',
  'Giấy tờ giả lập', '92', DATE '2024-01-01', DATE '2026-01-01');
SAVEPOINT t71e;
UPDATE document.retention_due_item
   SET status = 'confirmed', confirmed_by_officer_id = '00000000-0000-0000-0000-0000000f7101', confirmed_at = now(),
       decision_document_no = 'QĐ-GL-71', destruction_reason = 'Hết hạn giả lập'
 WHERE id = '00000000-0000-0000-0000-0000000d7102';
ROLLBACK TO SAVEPOINT t71e;
UPDATE document.retention_legal_hold SET released_at = now(), released_by_officer_id = '00000000-0000-0000-0000-0000000f7101'
 WHERE id = '00000000-0000-0000-0000-0000000e7101';
ROLLBACK TO SAVEPOINT t71e;
UPDATE document.retention_legal_hold SET released_at = now(), released_by_officer_id = '00000000-0000-0000-0000-0000000f7101',
       release_reason = 'Toà án đình chỉ giả lập'
 WHERE id = '00000000-0000-0000-0000-0000000e7101';
UPDATE document.retention_due_item
   SET status = 'confirmed', confirmed_by_officer_id = '00000000-0000-0000-0000-0000000f7101', confirmed_at = now(),
       decision_document_no = 'QĐ-GL-71', destruction_reason = 'Hết hạn giả lập'
 WHERE id = '00000000-0000-0000-0000-0000000d7102';
SELECT status FROM document.retention_due_item WHERE id = '00000000-0000-0000-0000-0000000d7102';
\echo '### T71. (g) sua co da go -> BI CHAN; (h) go co cua muc ma thieu ly do go -> BI CHAN; (i) bo dau tieu huy -> BI CHAN'
SAVEPOINT t71g;
UPDATE document.retention_legal_hold SET release_reason = 'Đổi lý do' WHERE id = '00000000-0000-0000-0000-0000000e7101';
ROLLBACK TO SAVEPOINT t71g;
UPDATE document.retention_due_item SET legal_hold_released_at = now(),
       legal_hold_released_by = '00000000-0000-0000-0000-0000000f7101'
 WHERE id = '00000000-0000-0000-0000-0000000d7102';
ROLLBACK TO SAVEPOINT t71g;
UPDATE document.case_document SET destroyed_at = now(), destroyed_by_due_item_id = '00000000-0000-0000-0000-0000000d7102'
 WHERE id = '00000000-0000-0000-0000-0000000d7101';
UPDATE document.case_document SET destroyed_at = NULL, destroyed_by_due_item_id = NULL
 WHERE id = '00000000-0000-0000-0000-0000000d7101';
ROLLBACK TO SAVEPOINT t71g;
\echo '### T71. (j) chinh sach hang: can bo phuong khac 0 dong, quan tri he thong 0 dong, can bo cung phuong 1 dong, tien trinh nen 1 dong'
SET SESSION AUTHORIZATION svc_document;
SET LOCAL app.actor_kind = 'officer';
SET LOCAL app.actor_id = '00000000-0000-0000-0000-0000000f7102';
SET LOCAL app.roles = '{unit_leader}';
SET LOCAL app.admin_unit_codes = '{93}';
SELECT count(*) AS can_bo_phuong_khac FROM document.retention_due_item WHERE policy_code = 'gia_lap_t71';
SET LOCAL app.roles = '{system_admin}';
SET LOCAL app.city_wide = 'on';
SELECT count(*) AS quan_tri_he_thong FROM document.retention_due_item WHERE policy_code = 'gia_lap_t71';
SELECT count(*) AS quan_tri_he_thong_co FROM document.retention_legal_hold WHERE case_code = 'CT-GL-971-014';
SET LOCAL app.city_wide = 'off';
SET LOCAL app.roles = '{unit_leader}';
SET LOCAL app.admin_unit_codes = '{92}';
SELECT count(*) AS can_bo_cung_phuong FROM document.retention_due_item WHERE policy_code = 'gia_lap_t71';
SET LOCAL app.actor_kind = 'system';
SELECT count(*) AS tien_trinh_nen FROM document.retention_due_item WHERE policy_code = 'gia_lap_t71';
ROLLBACK;
RESET SESSION AUTHORIZATION;
RESET ALL;
\echo ''
\echo '### T72. (T4.C2) Phe duyet cau hinh: de nghi -> THANH CONG; de nghi thieu nguoi de nghi, tu phe duyet, phe duyet thieu proposal_id, tu choi thieu ly do, phe duyet dong applied, quyet dinh lan hai, change_kind la, sua lich su -> BI CHAN (8); phe duyet boi nguoi khac -> THANH CONG; bo dem complaint -> THANH CONG; ledger_record_type moi -> THANH CONG'
BEGIN;
INSERT INTO "transaction".system_setting_history (id, setting_key, old_value, new_value, change_note,
  changed_by_officer_id, changed_by_label, change_kind)
VALUES ('00000000-0000-0000-0000-0000000e7201', 'ledger_secondary_network', '"none"', '"besu"',
  'Đề nghị giả lập T72', '00000000-0000-0000-0000-0000000f7201', 'Cán bộ giả lập A', 'proposed');
INSERT INTO "transaction".system_setting_history (id, setting_key, old_value, new_value, change_note, changed_by_label)
VALUES ('00000000-0000-0000-0000-0000000e7202', 'ledger_secondary_network', '"none"', '"none"',
  'Dòng áp dụng giả lập T72', 'migration');
SAVEPOINT t72a;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_label, change_kind)
VALUES ('ledger_secondary_network', '"besu"', 'Hệ thống', 'proposed');
ROLLBACK TO SAVEPOINT t72a;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_officer_id, changed_by_label,
  approved_by_officer_id, change_kind, proposal_id)
VALUES ('ledger_secondary_network', '"besu"', '00000000-0000-0000-0000-0000000f7201', 'Cán bộ giả lập A',
  '00000000-0000-0000-0000-0000000f7201', 'approved', '00000000-0000-0000-0000-0000000e7201');
ROLLBACK TO SAVEPOINT t72a;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_label,
  approved_by_officer_id, change_kind)
VALUES ('ledger_secondary_network', '"besu"', 'Cán bộ giả lập A', '00000000-0000-0000-0000-0000000f7202', 'approved');
ROLLBACK TO SAVEPOINT t72a;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_label,
  rejected_by_officer_id, change_kind, proposal_id)
VALUES ('ledger_secondary_network', '"besu"', 'Cán bộ giả lập A', '00000000-0000-0000-0000-0000000f7202', 'rejected',
  '00000000-0000-0000-0000-0000000e7201');
ROLLBACK TO SAVEPOINT t72a;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_label,
  approved_by_officer_id, change_kind, proposal_id)
VALUES ('ledger_secondary_network', '"none"', 'Hệ thống', '00000000-0000-0000-0000-0000000f7202', 'approved',
  '00000000-0000-0000-0000-0000000e7202');
ROLLBACK TO SAVEPOINT t72a;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_officer_id, changed_by_label,
  approved_by_officer_id, change_kind, proposal_id)
VALUES ('ledger_secondary_network', '"besu"', '00000000-0000-0000-0000-0000000f7201', 'Cán bộ giả lập A',
  '00000000-0000-0000-0000-0000000f7202', 'approved', '00000000-0000-0000-0000-0000000e7201');
SAVEPOINT t72b;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_label,
  rejected_by_officer_id, change_kind, proposal_id, decision_note)
VALUES ('ledger_secondary_network', '"besu"', 'Cán bộ giả lập A', '00000000-0000-0000-0000-0000000f7203', 'rejected',
  '00000000-0000-0000-0000-0000000e7201', 'Từ chối lần hai giả lập');
ROLLBACK TO SAVEPOINT t72b;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_label, change_kind)
VALUES ('ledger_secondary_network', '"besu"', 'Hệ thống', 'pending');
ROLLBACK TO SAVEPOINT t72b;
UPDATE "transaction".system_setting_history SET change_kind = 'applied' WHERE id = '00000000-0000-0000-0000-0000000e7201';
ROLLBACK TO SAVEPOINT t72b;
SELECT change_kind, count(*) AS so_dong FROM "transaction".system_setting_history
 WHERE setting_key = 'ledger_secondary_network' AND changed_by_label <> 'migration' GROUP BY change_kind ORDER BY change_kind;
INSERT INTO "transaction".business_code_sequence (code_kind, code_year) VALUES ('complaint', 2026)
ON CONFLICT (code_kind, code_year) DO UPDATE SET last_value = business_code_sequence.last_value + 1
RETURNING code_kind, last_value;
SELECT 'setting_change'::blockchain.ledger_record_type AS loai_moi_1, 'complaint_response'::blockchain.ledger_record_type AS loai_moi_2;
ROLLBACK;

\echo '### T73. (T4.C3) Ghim tin theo phien ban: tin nhap ghim, tin phat hanh lech ghim phien ban, tin thu hoi ghim, doi ghim phien ban da phat hanh -> BI CHAN (4); tao tin, phat hanh co ghim, thu hoi bo ghim -> THANH CONG'
BEGIN;
INSERT INTO notification.news_article (id, slug, category, current_version_no, is_pinned)
VALUES ('00000000-0000-0000-0000-0000000e7301', 'tin-gia-lap-t73', 'announcement', 1, false);
INSERT INTO notification.news_article_version (article_id, version_no, title, summary, body, is_pinned,
  drafted_by_officer_id)
VALUES ('00000000-0000-0000-0000-0000000e7301', 1, 'Tin giả lập T73', 'Tóm tắt giả lập', 'Nội dung giả lập', true,
  '00000000-0000-0000-0000-0000000f7301');
SAVEPOINT t73a;
UPDATE notification.news_article SET is_pinned = true WHERE id = '00000000-0000-0000-0000-0000000e7301';
ROLLBACK TO SAVEPOINT t73a;
UPDATE notification.news_article_version SET status = 'published',
  published_by_officer_id = '00000000-0000-0000-0000-0000000f7302', published_at = now()
 WHERE article_id = '00000000-0000-0000-0000-0000000e7301' AND version_no = 1;
SAVEPOINT t73b;
UPDATE notification.news_article SET status = 'published', published_version_no = 1, published_at = now(),
  is_pinned = false WHERE id = '00000000-0000-0000-0000-0000000e7301';
ROLLBACK TO SAVEPOINT t73b;
UPDATE notification.news_article SET status = 'published', published_version_no = 1, published_at = now(),
  is_pinned = true WHERE id = '00000000-0000-0000-0000-0000000e7301';
SAVEPOINT t73c;
UPDATE notification.news_article_version SET is_pinned = false
 WHERE article_id = '00000000-0000-0000-0000-0000000e7301' AND version_no = 1;
ROLLBACK TO SAVEPOINT t73c;
UPDATE notification.news_article SET status = 'withdrawn', withdrawn_at = now()
 WHERE id = '00000000-0000-0000-0000-0000000e7301';
ROLLBACK TO SAVEPOINT t73c;
UPDATE notification.news_article SET status = 'withdrawn', withdrawn_at = now(), is_pinned = false
 WHERE id = '00000000-0000-0000-0000-0000000e7301';
SELECT status, is_pinned FROM notification.news_article WHERE id = '00000000-0000-0000-0000-0000000e7301';
ROLLBACK;

\echo '### T74. (T4.C4) Thu tu ghi seq do CSDL cap: INSERT kem seq, UPDATE seq -> BI CHAN (2); svc_transaction ghi hai dong khong kem seq, seq tang -> THANH CONG; bon bang co seq identity ALWAYS, NOT NULL'
BEGIN;
SAVEPOINT t74a;
INSERT INTO "transaction".system_setting_history (setting_key, new_value, changed_by_label, seq)
VALUES ('ledger_secondary_network', '"none"', 'Hệ thống', 1);
ROLLBACK TO SAVEPOINT t74a;
UPDATE "transaction".case_assignment SET seq = 1 WHERE false;
ROLLBACK TO SAVEPOINT t74a;
SET LOCAL ROLE svc_transaction;
INSERT INTO "transaction".system_setting_history (id, setting_key, new_value, changed_by_label)
VALUES ('00000000-0000-0000-0000-0000000e7401', 'ledger_secondary_network', '"none"', 'Dòng giả lập T74 thứ nhất');
INSERT INTO "transaction".system_setting_history (id, setting_key, new_value, changed_by_label)
VALUES ('00000000-0000-0000-0000-0000000e7402', 'ledger_secondary_network', '"none"', 'Dòng giả lập T74 thứ hai');
SELECT (b.seq > a.seq) AS seq_tang_theo_thu_tu_ghi
  FROM "transaction".system_setting_history a, "transaction".system_setting_history b
 WHERE a.id = '00000000-0000-0000-0000-0000000e7401' AND b.id = '00000000-0000-0000-0000-0000000e7402';
RESET ROLE;
SELECT table_name, is_identity, identity_generation, is_nullable
  FROM information_schema.columns
 WHERE table_schema = 'transaction' AND column_name = 'seq'
 ORDER BY table_name;
ROLLBACK;

\echo ''
\echo '### T75. (T4.C6) G-03/NB-04: two_level_approval_vnd không có giá trị khởi tạo (JSON null); JSON null chỉ được cho khoá này, khoá khác -> BI CHAN; đặt số cho khoá này -> THANH CONG (rollback)'
SELECT key, value, jsonb_typeof(value) AS kieu_that
  FROM "transaction".system_setting WHERE key = 'two_level_approval_vnd';
BEGIN;
SAVEPOINT t75a;
UPDATE "transaction".system_setting SET value = 'null'::jsonb WHERE key = 'sla_step2_receive_days';
ROLLBACK TO SAVEPOINT t75a;
UPDATE "transaction".system_setting SET value = '123'::jsonb WHERE key = 'two_level_approval_vnd';
SELECT key, value FROM "transaction".system_setting WHERE key = 'two_level_approval_vnd';
ROLLBACK;

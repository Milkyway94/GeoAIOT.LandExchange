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

\echo ''
\echo '### T6. Nhat ky ket noi tu nhan CHUA che -> phai BI CHAN'
INSERT INTO land_parcel.integration_call_log (endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture)
VALUES ('ilis','get_parcel','/api/parcel/***','ok',120,'tr-1','outbound', false, 'none');
\echo ''
\echo '### T7. Nhat ky ket noi DA che -> phai THANH CONG'
INSERT INTO land_parcel.integration_call_log (endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture)
VALUES ('ilis','get_parcel','/api/parcel/***','ok',120,'tr-2','outbound', true, 'none');
\echo ''
\echo '### T8. Luu noi dung thong diep ma khong co cua so go loi -> phai BI CHAN'
INSERT INTO land_parcel.integration_call_log (endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture, payload_ref)
VALUES ('ilis','get_parcel','/api/parcel/***','ok',120,'tr-3','outbound', true, 'none', 's3://x.json');
\echo ''
SELECT trace_id, masking_applied, payload_capture FROM land_parcel.integration_call_log ORDER BY trace_id;

\echo ''
\echo '### T9. Tai khoan can bo platform_db khong co mat khau -> phai BI CHAN (chk_officer_credential)'
INSERT INTO identity.officer (username, full_name, email, unit_name, identity_source)
VALUES ('cb-9001','Tran Thi B','cb9001@example.invalid','Chi nhanh khu vuc I','platform_db');
\echo ''
\echo '### T10. Thieu mot tham so Argon2id (hash_len) -> phai BI CHAN (chk_officer_password_params)'
INSERT INTO identity.officer (username, full_name, email, unit_name, identity_source, password_hash, password_algo, password_params)
VALUES ('cb-9002','Le Van C','cb9002@example.invalid','Chi nhanh khu vuc I','platform_db','$argon2id$gia-lap','argon2id',
        '{"memory_kib":65536,"iterations":3,"parallelism":4,"salt_len":16}');
\echo ''
\echo '### T11. Du nam tham so Argon2id -> phai THANH CONG, must_change_password = true'
INSERT INTO identity.officer (username, full_name, email, unit_name, identity_source, password_hash, password_algo, password_params)
VALUES ('cb-9003','Pham Thi D','cb9003@example.invalid','Chi nhanh khu vuc I','platform_db','$argon2id$gia-lap','argon2id',
        '{"memory_kib":65536,"iterations":3,"parallelism":4,"salt_len":16,"hash_len":32}');
SELECT username, identity_source, must_change_password FROM identity.officer WHERE username LIKE 'cb-90%' ORDER BY username;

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

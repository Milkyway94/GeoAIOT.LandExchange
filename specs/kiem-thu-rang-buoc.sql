\pset pager off
\set ON_ERROR_STOP off
INSERT INTO citizen (vneid_subject_id, full_name, national_id_enc, national_id_hash, national_id_masked)
VALUES ('vneid-9001','Nguyen Van A','enc', digest('092000000001','sha256'), '0920•••••001');

\echo '### T1. Yeu cau xoa — truyen deadline_hours=120 va due_at xa 500 gio'
INSERT INTO data_subject_request (request_code, citizen_id, request_type, subject_scope, request_text, due_at, due_basis, deadline_hours)
SELECT 'YC-9001', id, 'deletion','Toan bo','Yeu cau xoa', now() + interval '500 hours','khoan_5_dieu_16_nd_13_2023',120
FROM citizen WHERE vneid_subject_id='vneid-9001';
SELECT request_code, deadline_hours, (due_at-received_at) AS khoang_cach,
       (due_at-received_at)=interval '72 hours' AS dung_72_gio, deadline_counts_calendar_hours AS gio_lien_tuc
FROM data_subject_request WHERE request_code='YC-9001';

\echo ''
\echo '### T2. UPDATE noi them 48 gio -> phai BI CHAN'
UPDATE data_subject_request SET due_at = due_at + interval '48 hours' WHERE request_code='YC-9001';
\echo ''
\echo '### T3. UPDATE deadline_hours=168 -> phai BI CHAN'
UPDATE data_subject_request SET deadline_hours = 168 WHERE request_code='YC-9001';
\echo ''
\echo '### T4. UPDATE gio_lien_tuc=false -> phai BI CHAN'
UPDATE data_subject_request SET deadline_counts_calendar_hours = false WHERE request_code='YC-9001';
\echo ''
\echo '### T5. UPDATE trang thai sang processing -> phai THANH CONG'
UPDATE data_subject_request SET status='processing' WHERE request_code='YC-9001';
SELECT request_code, status, deadline_hours, (due_at-received_at) AS van_la_72h FROM data_subject_request WHERE request_code='YC-9001';

\echo ''
\echo '### T6. Nhat ky ket noi tu nhan CHUA che -> phai BI CHAN'
INSERT INTO integration_call_log (endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture)
VALUES ('ilis','get_parcel','/api/parcel/***','ok',120,'tr-1','outbound', false, 'none');
\echo ''
\echo '### T7. Nhat ky ket noi DA che -> phai THANH CONG'
INSERT INTO integration_call_log (endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture)
VALUES ('ilis','get_parcel','/api/parcel/***','ok',120,'tr-2','outbound', true, 'none');
\echo ''
\echo '### T8. Luu noi dung thong diep ma khong co cua so go loi -> phai BI CHAN'
INSERT INTO integration_call_log (endpoint_code, operation, request_path_masked, result_code, latency_ms, trace_id, direction, masking_applied, payload_capture, payload_ref)
VALUES ('ilis','get_parcel','/api/parcel/***','ok',120,'tr-3','outbound', true, 'none', 's3://x.json');
\echo ''
SELECT trace_id, masking_applied, payload_capture FROM integration_call_log ORDER BY trace_id;

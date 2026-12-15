-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V007__cdc_branch_sync_error.sql
--
-- Task T4.C2 phần D (gom "Cần sửa hợp đồng" của T4.1 reporting-service). ĐỀ XUẤT của tài liệu, không phải bản
-- chốt; danh sách bảng CDC vẫn CẦN CHỐT: T1.C5-CDC-TABLES (CC-125).
--
-- Thêm hai bảng vào publication gddd_cdc_publication (định nghĩa ở common V003):
--   identity.registry_branch     tên, địa chỉ, số điện thoại cơ quan của 28 chi nhánh (dữ liệu tổ chức, không phải
--                                dữ liệu cá nhân) cho báo cáo theo chi nhánh (docs/03 mục 14.2).
--   land_parcel.sync_error_queue nguồn đọc của /admin/data-quality/issues, /summary (docs/04 QT-DQ2, QT-DQ7). Chỉ
--                                công bố DANH SÁCH CỘT (publication column list, PostgreSQL 15+) không chứa nội dung có
--                                thể có dữ liệu cá nhân: bỏ error_message, platform_value, external_value,
--                                resolution_note, admin_unit_candidate_codes, ilis_parcel_id, reconcile_request_id,
--                                requested_by_citizen_id, request_payload_sha256, resolution_audit_log_id (quy tắc
--                                cdc_no_pii_topics, docs/05 mục 5.15). Quyền SELECT cũng cấp theo cột để bản chụp
--                                ban đầu của Debezium không đọc được cột ngoài danh sách.
-- Ghi (xử lý bản ghi lệch) không đi qua CDC: reporting-service không ghi bảng của service khác (QT-DQ7).
-- Debezium phải thêm hai bảng vào table.include.list (infra/etl/debezium/gddd-postgres.json, việc của platform-infra).
--
-- PHẢI CHẠY BẰNG SIÊU NGƯỜI DÙNG, sau common V003 và các migration tạo cột của sync_error_queue (land_parcel V013).
-- Chạy lại không lỗi.
-- =============================================================================

SET search_path TO common, public;

GRANT SELECT ON identity.registry_branch TO gddd_cdc;
GRANT SELECT (id, endpoint_code, sync_job_id, error_code, parcel_id, case_id, payment_transaction_id,
              occurrence_count, first_seen_at, last_seen_at, status, resolution_action, resolved_by, resolved_at,
              locked_parcel, created_at, updated_at, version, admin_unit_code, treasury_reconciliation_id)
  ON land_parcel.sync_error_queue TO gddd_cdc;

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_publication_tables
                  WHERE pubname = 'gddd_cdc_publication' AND schemaname = 'identity' AND tablename = 'registry_branch') THEN
    ALTER PUBLICATION gddd_cdc_publication ADD TABLE identity.registry_branch;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_publication_tables
                  WHERE pubname = 'gddd_cdc_publication' AND schemaname = 'land_parcel' AND tablename = 'sync_error_queue') THEN
    ALTER PUBLICATION gddd_cdc_publication ADD TABLE land_parcel.sync_error_queue
      (id, endpoint_code, sync_job_id, error_code, parcel_id, case_id, payment_transaction_id,
       occurrence_count, first_seen_at, last_seen_at, status, resolution_action, resolved_by, resolved_at,
       locked_parcel, created_at, updated_at, version, admin_unit_code, treasury_reconciliation_id);
  END IF;
END;
$$;

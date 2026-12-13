-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V003__export_case_list.sql
--
-- Task T2.C5 (gom "Cần sửa hợp đồng" của T2.13: nút "Xuất danh sách" của A-02). ĐỀ XUẤT của tài
-- liệu, không phải bản chốt.
--
-- chk_export_report_code thêm 'case_list' (danh sách hồ sơ theo bộ lọc của A-02). Danh sách hồ sơ
-- có dữ liệu cá nhân (tên các bên) nên reporting-service đặt includes_personal_data = true; người
-- yêu cầu cần case.list trong phạm vi và export.small hoặc export.large (docs/06 mục 2), quá
-- export_approval_records thì chờ phê duyệt (QT-RP3). Quản trị hệ thống không kết xuất được
-- (ràng buộc 9). reporting-service thuộc Mốc 4 (T4.1): tới khi đó nút xuất của A-02 chưa có nơi xử lý.
-- Phụ thuộc: reporting V001, V002.
-- =============================================================================

SET search_path TO reporting, common, public;

ALTER TABLE report_export_request DROP CONSTRAINT chk_export_report_code;
ALTER TABLE report_export_request ADD CONSTRAINT chk_export_report_code CHECK (report_code IN
  ('case_volume', 'case_by_admin_unit', 'case_by_type', 'article55_pass_rate',
   'revenue_by_fee_type', 'escrow_balance', 'audit_trail', 'case_list'));

CALL common.transfer_schema_ownership('reporting');

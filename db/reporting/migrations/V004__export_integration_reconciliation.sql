-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V004__export_integration_reconciliation.sql
--
-- Task T3.C1 (gom "Cần sửa hợp đồng" của T3.1, T3.3). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- chk_export_report_code thêm hai mã cho luồng kết xuất có phê duyệt POST /api/v1/admin/exports:
--   integration_call_log      nhật ký gọi kết nối (QT-IL7). Chỉ siêu dữ liệu, không có nội dung thông
--                             điệp (QT-IL4) và không có dữ liệu cá nhân (includes_personal_data = false).
--                             Quyền integration.log.export. Dưới ngưỡng export_approval_records,
--                             integration-gateway trả thẳng ở POST /admin/integrations/api-calls/export;
--                             vượt ngưỡng thì 422 EXPORT_APPROVAL_REQUIRED và màn A-14 tạo yêu cầu ở đây.
--   treasury_reconciliation   bảng đối soát Kho bạc (A-07). Có nội dung chuyển khoản nguyên văn, có thể
--                             chứa số định danh đã che: includes_personal_data = true. Quyền
--                             treasury.reconcile.read cộng export.small hoặc export.large; quản trị hệ
--                             thống không tạo được (ràng buộc 9).
-- reporting-service thuộc Mốc 4 (T4.1): tới khi đó hai mã chưa có nơi xử lý.
-- Phụ thuộc: reporting V001, V002, V003.
-- =============================================================================

SET search_path TO reporting, common, public;

ALTER TABLE report_export_request DROP CONSTRAINT chk_export_report_code;
ALTER TABLE report_export_request ADD CONSTRAINT chk_export_report_code CHECK (report_code IN
  ('case_volume', 'case_by_admin_unit', 'case_by_type', 'article55_pass_rate',
   'revenue_by_fee_type', 'escrow_balance', 'audit_trail', 'case_list',
   'integration_call_log', 'treasury_reconciliation'));

CALL common.transfer_schema_ownership('reporting');

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V005__finance_permissions.sql
--
-- Task T3.C1 (hợp đồng dòng tiền và tích hợp sau đợt 3a). ĐỀ XUẤT của tài liệu, không phải bản chốt:
-- ba mã quyền thay ba mã tạm mà hiện thực T3.1, T3.2 đang mượn (docs/06 mục 2.3, 2.5, 2.8):
--   case.register          Hoàn tất đăng ký biến động (bước 7: bắt đầu và hoàn tất đăng ký). Thay
--                          case.approve mà T3.2 mượn (CẦN CHỐT T3.2-PERM-REGISTRATION). Duyệt hồ sơ
--                          (bước 3) và đăng ký biến động (bước 7) là hai quyết định khác nhau.
--   escrow.dispute.record  Ghi nhận mở và đóng tranh chấp tiền cọc. Thay escrow.release_order mà T3.2
--                          mượn (CẦN CHỐT T3.2-PERM-DISPUTE). Chỉ GHI NHẬN: sàn không phán quyết tranh
--                          chấp (CLAUDE.md ràng buộc 5); đóng tranh chấp phải kèm thoả thuận của hai
--                          bên hoặc phán quyết của toà và chữ ký số.
--   integration.read       Xem danh sách, cấu hình, trạng thái đầu nối (/admin/integrations). Thay
--                          integration.log.read mà T3.1 mượn (CẦN CHỐT T3.1-INTEGRATIONS-READ-PERMISSION).
-- Gán vai trò theo docs/06 mục 2.3 và 2.5 (đề xuất): case.register, escrow.dispute.record cho cán bộ
-- xác thực và lãnh đạo đơn vị (phạm vi địa bàn); integration.read cho lãnh đạo đơn vị và quản trị hệ
-- thống (không chứa nội dung hồ sơ, ràng buộc 9 không bị chạm).
-- Ba mã cũ GIỮ NGUYÊN, không đổi nghĩa. Bỏ mượn mã ở service là việc của task service (báo cáo T3.C1).
-- Phụ thuộc: identity V001, V002 (quyền DELETE của role_permission không đổi).
-- =============================================================================

SET search_path TO identity, common, public;

INSERT INTO permission (code, name, module, is_sensitive) VALUES
  ('case.register',               'Hoàn tất đăng ký biến động',               'case',      true),
  ('escrow.dispute.record',       'Ghi nhận tranh chấp tiền cọc',             'payment',   true),
  ('integration.read',            'Xem cấu hình và trạng thái đầu nối',       'settings',  false);

INSERT INTO role_permission (role_code, permission_code) VALUES
  ('verification_officer', 'case.register'),
  ('verification_officer', 'escrow.dispute.record'),
  ('unit_leader', 'case.register'),
  ('unit_leader', 'escrow.dispute.record'),
  ('unit_leader', 'integration.read'),
  ('system_admin', 'integration.read');

CALL common.transfer_schema_ownership('identity');

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V002__access.sql
--
-- Quyền của tài khoản svc_identity trên schema identity (task T1.C1, ADR-001 hệ quả 1).
-- Không service nào khác có quyền trên schema này: dữ liệu cán bộ, công dân, phạm vi
-- đọc qua gRPC AccessService, không đọc thẳng bảng.
-- Chưa bật chính sách hàng ở schema này (docs/06 mục 3.2 không nêu bảng nào của
-- identity); xem db/README.md mục "Chính sách hàng".
-- Phụ thuộc: common V002 (vai trò), identity V001.
-- =============================================================================

SET search_path TO identity, common, public;

GRANT USAGE ON SCHEMA identity TO svc_identity;

GRANT SELECT, INSERT, UPDATE ON
  registry_branch, registry_branch_coverage, organization, citizen, role, permission,
  officer, role_permission, officer_role, officer_data_scope, consent, delegation,
  officer_second_factor, officer_session, officer_assigned_case_type, admin_ip_allowlist,
  data_subject_request, personal_data_field_catalog, outbox_event
  TO svc_identity;

-- Bảng bất biến (trigger forbid_update_delete): chỉ đọc và thêm.
GRANT SELECT, INSERT ON admin_ip_allowlist_history, data_subject_request_action TO svc_identity;

-- DELETE chỉ nơi nghiệp vụ cần: bỏ quyền khỏi vai trò, bỏ một dòng phạm vi dữ liệu,
-- bỏ một hình thức giao dịch được giao (docs/06 mục 1.4), bỏ một xã khỏi địa bàn chi nhánh.
GRANT DELETE ON role_permission, officer_data_scope, officer_assigned_case_type,
  registry_branch_coverage TO svc_identity;

CALL common.transfer_schema_ownership('identity');

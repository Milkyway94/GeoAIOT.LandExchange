-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V003__access.sql
--
-- Quyền trên schema land_parcel và chính sách hàng cho certificate, parcel_owner,
-- parcel_restriction (task T1.C1; docs/06 mục 3.2 lớp 2; CLAUDE.md ràng buộc 9, 10).
--
-- Hai tài khoản dùng schema này (db/README.md mục "Bảng của integration-gateway"):
--   svc_land_parcel           bảng của land-parcel-service; chỉ ĐỌC sync_error_queue (màn
--                             hình chất lượng dữ liệu).
--   svc_integration_gateway   đúng sáu bảng tích hợp và integration_outbox_event, cấp theo
--                             bảng; không bảng nào khác.
--
-- Chính sách hàng: ba bảng con của thửa đất thừa hưởng phạm vi của shared.land_parcel qua
-- EXISTS (câu con chịu chính sách của shared.land_parcel), cộng điều kiện loại phiên:
-- chính sách công khai của shared.land_parcel KHÔNG mở ba bảng này.
-- Phụ thuộc: common V002, land_parcel V001, V002, shared V001.
-- =============================================================================

SET search_path TO land_parcel, common, public;

GRANT USAGE ON SCHEMA land_parcel TO svc_land_parcel, svc_integration_gateway;

GRANT SELECT, INSERT, UPDATE ON admin_unit, admin_unit_mapping, land_type, parcel_geometry,
  certificate, parcel_owner, parcel_restriction, outbox_event
  TO svc_land_parcel;
GRANT SELECT ON sync_error_queue TO svc_land_parcel;

GRANT SELECT, INSERT, UPDATE ON integration_endpoint, sync_job, sync_error_queue,
  integration_verbose_window, integration_outbox_event
  TO svc_integration_gateway;
-- Nhật ký gọi kết nối chỉ thêm, không sửa.
GRANT SELECT, INSERT ON integration_call_log TO svc_integration_gateway;

-- -----------------------------------------------------------------------------
-- Chính sách hàng
-- -----------------------------------------------------------------------------

ALTER TABLE certificate        ENABLE ROW LEVEL SECURITY;
ALTER TABLE certificate        FORCE ROW LEVEL SECURITY;
ALTER TABLE parcel_owner       ENABLE ROW LEVEL SECURITY;
ALTER TABLE parcel_owner       FORCE ROW LEVEL SECURITY;
ALTER TABLE parcel_restriction ENABLE ROW LEVEL SECURITY;
ALTER TABLE parcel_restriction FORCE ROW LEVEL SECURITY;

-- Chủ sử dụng là dữ liệu cá nhân: cán bộ phải được xem nội dung hồ sơ (docs/06 AC-003).
CREATE POLICY p_parcel_owner_scope ON parcel_owner
  USING (common.app_content_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_owner.parcel_id))
  WITH CHECK (common.app_content_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_owner.parcel_id));
-- Công dân đọc dòng chủ sử dụng của chính mình.
CREATE POLICY p_parcel_owner_citizen ON parcel_owner FOR SELECT
  USING (citizen_id = common.app_citizen_id());

CREATE POLICY p_certificate_scope ON certificate
  USING (common.app_scope_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = certificate.parcel_id))
  WITH CHECK (common.app_scope_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = certificate.parcel_id));
CREATE POLICY p_certificate_citizen ON certificate FOR SELECT
  USING (EXISTS (SELECT 1 FROM parcel_owner o
                  WHERE o.parcel_id = certificate.parcel_id
                    AND o.citizen_id = common.app_citizen_id()
                    AND o.valid_to IS NULL));

CREATE POLICY p_parcel_restriction_scope ON parcel_restriction
  USING (common.app_scope_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_restriction.parcel_id))
  WITH CHECK (common.app_scope_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_restriction.parcel_id));
CREATE POLICY p_parcel_restriction_citizen ON parcel_restriction FOR SELECT
  USING (EXISTS (SELECT 1 FROM parcel_owner o
                  WHERE o.parcel_id = parcel_restriction.parcel_id
                    AND o.citizen_id = common.app_citizen_id()
                    AND o.valid_to IS NULL));

CALL common.transfer_schema_ownership('land_parcel');

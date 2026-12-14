-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V008__sync_error_scope.sql
--
-- Task T2.C2, từ báo cáo T2.10 (CẦN CHỐT T2.10-SYNC-ERROR-SCOPE). ĐỀ XUẤT của tài liệu, không phải
-- bản chốt; phần chính sách hàng thực thi ràng buộc 9 và 10 (CLAUDE.md) đã chốt.
--
-- sync_error_queue chứa giá trị theo sàn và theo iLIS, gồm tên chủ sử dụng (dữ liệu cá nhân), nhưng
-- không có cột địa bàn và chưa bật row level security: phạm vi phường xã chỉ lọc ở lớp 1 của
-- integration-gateway, đọc từ platform_value (jsonb). Sửa:
--   1. Cột admin_unit_code (nơi có thửa đất, AC-001) và admin_unit_candidate_codes (lỗi
--      e_addr_unresolved: mọi đơn vị ứng viên, AC-002). Rỗng khi chưa biết (thửa chưa có trên sàn):
--      chỉ cán bộ có phạm vi toàn thành phố thấy. integration-gateway ghi hai cột khi phát hiện
--      lệch; dòng đã có lấy từ platform_value.admin_unit_code, platform_value.candidate_admin_unit_codes
--      (khoá T2.10 đang ghi).
--   2. ENABLE và FORCE ROW LEVEL SECURITY, hai chính sách:
--      p_sync_error_scope   cán bộ theo phạm vi qua common.app_case_unit_in_scope (loại phiên mang
--                           system_admin, ràng buộc 9; địa bàn tạm như hồ sơ, AC-002);
--      p_sync_error_system  tiến trình nền của service (app.actor_kind = system): bộ đồng bộ, bộ đối
--                           soát, bộ tiêu thụ khoá thửa của integration-gateway và tiến trình nền của
--                           land-parcel-service ghi, đọc không theo địa bàn. Phiên system không đặt
--                           app.city_wide (integration-gateway đặt off) nên không dựa vào
--                           app_case_unit_in_scope được.
--   Quyền không đổi: svc_integration_gateway S I U, svc_land_parcel S (V003).
-- Phụ thuộc: common V002, land_parcel V005.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE sync_error_queue ADD COLUMN IF NOT EXISTS admin_unit_code text;  -- tham chiếu land_parcel.admin_unit(code), không khoá ngoại để không chặn ghi lỗi đồng bộ
ALTER TABLE sync_error_queue ADD COLUMN IF NOT EXISTS admin_unit_candidate_codes text[] NOT NULL DEFAULT '{}';
COMMENT ON COLUMN sync_error_queue.admin_unit_code IS
  'Phường, xã của thửa (AC-001); rỗng khi chưa biết, khi đó chỉ cán bộ toàn thành phố thấy (T2.C2).';
COMMENT ON COLUMN sync_error_queue.admin_unit_candidate_codes IS
  'Đơn vị ứng viên khi địa chỉ cũ chưa giải được (e_addr_unresolved, AC-002): cán bộ của mọi đơn vị ứng viên đều thấy (T2.C2).';

UPDATE sync_error_queue
   SET admin_unit_code = nullif(btrim(platform_value->>'admin_unit_code'), '')
 WHERE admin_unit_code IS NULL AND platform_value ? 'admin_unit_code';
UPDATE sync_error_queue
   SET admin_unit_candidate_codes = ARRAY(SELECT jsonb_array_elements_text(platform_value->'candidate_admin_unit_codes'))
 WHERE cardinality(admin_unit_candidate_codes) = 0
   AND jsonb_typeof(platform_value->'candidate_admin_unit_codes') = 'array';

CREATE INDEX IF NOT EXISTS idx_sync_error_unit ON sync_error_queue (admin_unit_code, status);

ALTER TABLE sync_error_queue ENABLE ROW LEVEL SECURITY;
ALTER TABLE sync_error_queue FORCE ROW LEVEL SECURITY;

CREATE POLICY p_sync_error_scope ON sync_error_queue
  USING (common.app_case_unit_in_scope(admin_unit_code,
                                       cardinality(admin_unit_candidate_codes) > 0,
                                       admin_unit_candidate_codes))
  WITH CHECK (common.app_case_unit_in_scope(admin_unit_code,
                                            cardinality(admin_unit_candidate_codes) > 0,
                                            admin_unit_candidate_codes));

CREATE POLICY p_sync_error_system ON sync_error_queue
  USING (common.app_actor_kind() = 'system')
  WITH CHECK (common.app_actor_kind() = 'system');

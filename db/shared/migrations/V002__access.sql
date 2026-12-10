-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V002__access.sql
--
-- Quyền trên vùng dùng chung shared, chính sách hàng cho land_parcel và transaction_case,
-- view công khai, hàm kiểm ràng buộc chạy bằng quyền gddd_integrity (task T1.C1;
-- ADR-001 hệ quả 1 và 2; docs/06 mục 3.2 lớp 2, AC-002, AC-004, mục 4; CLAUDE.md ràng
-- buộc 9, 10).
--
-- Chỉ svc_transaction và svc_land_parcel có quyền trên shared (ADR-001 hệ quả 2):
--   svc_land_parcel   ghi land_parcel; không đọc hồ sơ.
--   svc_transaction   ghi transaction_case, transaction_type_compatibility; ĐỌC land_parcel
--                     (thửa của hồ sơ, cùng vùng dùng chung).
-- Phụ thuộc: common V002, shared V001, transaction V001 (hàm đọc transaction.case_party).
-- =============================================================================

SET search_path TO shared, common, public;

GRANT USAGE ON SCHEMA shared TO svc_transaction, svc_land_parcel, gddd_integrity, gddd_public_read;

GRANT SELECT, INSERT, UPDATE ON land_parcel TO svc_land_parcel;
GRANT SELECT ON land_parcel TO svc_transaction;
GRANT SELECT, INSERT, UPDATE ON transaction_case, transaction_type_compatibility TO svc_transaction;

-- -----------------------------------------------------------------------------
-- Hàm kiểm ràng buộc liên dòng: SECURITY DEFINER, chủ là gddd_integrity (BYPASSRLS).
-- Ma trận tương thích phải thấy MỌI hồ sơ mở trên cùng thửa, kể cả hồ sơ ngoài phạm vi
-- của phiên đang ghi (ví dụ phiên công dân chỉ thấy hồ sơ của mình). Nếu hàm chạy với
-- quyền phiên gọi thì chính sách hàng làm câu đọc rỗng và ma trận bị lách.
-- -----------------------------------------------------------------------------
GRANT SELECT ON land_parcel, transaction_case, transaction_type_compatibility TO gddd_integrity;
-- check_case_type_compatibility khoá dòng thửa bằng FOR UPDATE: cần quyền UPDATE trên ít nhất
-- một cột. Hàm không ghi gì.
GRANT UPDATE (version) ON land_parcel TO gddd_integrity;

ALTER FUNCTION check_case_type_compatibility() SECURITY DEFINER;
ALTER FUNCTION check_case_type_compatibility() OWNER TO gddd_integrity;
ALTER FUNCTION check_case_submit_requirements() SECURITY DEFINER;
ALTER FUNCTION check_case_submit_requirements() OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION check_case_type_compatibility() FROM PUBLIC;
REVOKE ALL ON FUNCTION check_case_submit_requirements() FROM PUBLIC;

-- Công dân có là một bên của hồ sơ không. Chính sách của transaction_case gọi hàm này;
-- đọc thẳng transaction.case_party trong chính sách sẽ đệ quy vì chính sách của
-- case_party lại đọc transaction_case.
CREATE OR REPLACE FUNCTION is_case_party(p_case_id uuid, p_citizen_id uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = "transaction", common, public
AS $$
  SELECT p_citizen_id IS NOT NULL
         AND EXISTS (SELECT 1 FROM case_party WHERE case_id = p_case_id AND citizen_id = p_citizen_id)
$$;
ALTER FUNCTION is_case_party(uuid, uuid) OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION is_case_party(uuid, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION is_case_party(uuid, uuid) TO svc_transaction;

-- -----------------------------------------------------------------------------
-- Chính sách hàng
-- -----------------------------------------------------------------------------

ALTER TABLE land_parcel      ENABLE ROW LEVEL SECURITY;
ALTER TABLE land_parcel      FORCE ROW LEVEL SECURITY;
ALTER TABLE transaction_case ENABLE ROW LEVEL SECURITY;
ALTER TABLE transaction_case FORCE ROW LEVEL SECURITY;

-- Thửa đất: cán bộ và tiến trình nền theo phạm vi địa bàn (giống bộ lọc lớp 1 của
-- Gddd.DataScope: thửa không phải nội dung hồ sơ).
CREATE POLICY p_land_parcel_scope ON land_parcel
  USING (common.app_unit_in_scope(admin_unit_code))
  WITH CHECK (common.app_unit_in_scope(admin_unit_code));
-- Tra cứu công khai và công dân: chỉ đọc. Cột công khai lấy qua view public_land_parcel
-- dưới vai trò gddd_public_read (đề xuất, CẦN CHỐT: T1.C1-PUBLIC-COLUMNS).
CREATE POLICY p_land_parcel_public ON land_parcel FOR SELECT
  USING (common.app_actor_kind() IN ('public', 'citizen'));

-- Hồ sơ: nội dung hồ sơ, theo phạm vi, kể cả địa bàn tạm (AC-002).
CREATE POLICY p_transaction_case_scope ON transaction_case
  USING (common.app_content_reader()
         AND common.app_case_unit_in_scope(admin_unit_code, admin_unit_provisional, admin_unit_candidate_codes))
  WITH CHECK (common.app_content_reader()
              AND common.app_case_unit_in_scope(admin_unit_code, admin_unit_provisional, admin_unit_candidate_codes));
-- Công dân: hồ sơ mình lập (kể cả lập thay theo uỷ quyền) hoặc mình là một bên. Chỉ áp cho
-- svc_transaction: đường công khai (view, quyền chủ view) không cần và không được gọi
-- is_case_party (hàm chỉ cấp EXECUTE cho svc_transaction).
CREATE POLICY p_transaction_case_citizen ON transaction_case TO svc_transaction
  USING (created_by_citizen_id = common.app_citizen_id()
         OR is_case_party(id, common.app_citizen_id()))
  WITH CHECK (created_by_citizen_id = common.app_citizen_id()
              OR is_case_party(id, common.app_citizen_id()));

-- -----------------------------------------------------------------------------
-- View công khai (docs/06 AC-004). Chạy bằng quyền chủ view (gddd_owner), chủ bảng cũng
-- chịu chính sách hàng (FORCE), nên dòng lộ ra là dòng chính sách p_land_parcel_public cho
-- phép với app.actor_kind = public. security_barrier: điều kiện của người gọi không chạy
-- trước điều kiện của view.
-- Danh sách cột là đề xuất tối thiểu của tài liệu. CẦN CHỐT: T1.C1-PUBLIC-COLUMNS — những
-- cột thửa đất nào được công khai cho tra cứu không đăng nhập. Người trả lời: Văn phòng
-- Đăng ký đất đai thành phố.
-- -----------------------------------------------------------------------------
CREATE VIEW public_land_parcel WITH (security_barrier = true) AS
  SELECT id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text,
         land_type_code, area_m2, term_type, planning_status, trade_status
    FROM land_parcel;
COMMENT ON VIEW public_land_parcel IS 'Cột thửa đất công khai cho tra cứu không đăng nhập; đọc dưới vai trò gddd_public_read.';
GRANT SELECT ON public_land_parcel TO gddd_public_read;

CALL common.transfer_schema_ownership('shared');

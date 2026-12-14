-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V007__retention_hold_history.sql
--
-- Task T4.C1 (hợp đồng sau T4.3 document-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- docs/04 mục 3.22 QT-RT5, QT-RT7–QT-RT12; docs/03 mục 10.14, 10.14a, 10.15, 10.15a; docs/09 mục 9.11.
--
-- 1. document_type.retention_policy_code: loại giấy tờ áp dòng danh mục thời hạn nào (thay ánh xạ trong cấu
--    hình của T4.3, CẦN CHỐT T4.3-RETENTION-MAPPING). Rỗng = loại giấy tờ chưa được gắn thời hạn, tiến trình
--    nền không lập mục đến hạn nào cho loại đó (QT-RT6: Sở chưa trả lời thời hạn).
-- 2. retention_policy_history: lịch sử phiên bản của danh mục, mỗi lần thêm hoặc sửa một dòng ghi một bản
--    chụp (trigger AFTER INSERT và AFTER UPDATE tách riêng). Bảng chỉ thêm. retention_policy không xoá được,
--    không đổi mã, và mỗi lần sửa phải tăng version (QT-RT5: biết mục nào đã tính theo phiên bản nào).
--    retention_due_item.policy_version ghi phiên bản đã dùng để tính hạn.
-- 3. retention_legal_hold: cờ giữ lại vì lý do pháp lý đặt ở MỨC HỒ SƠ (docs/07 A-18: lan sang toàn bộ giấy tờ
--    của hồ sơ), đặt và gỡ có lý do, người quyết định; mỗi hồ sơ tối đa một cờ đang hiệu lực. Chỉ một chuyển:
--    đang hiệu lực -> đã gỡ; không xoá. retention_due_item thêm lý do gỡ và mã cờ đã giữ mục.
--    Không xác nhận tiêu huỷ được giấy tờ của hồ sơ đang có cờ (trigger trg_rdi_hold_blocks_destroy, hàm
--    SECURITY DEFINER chủ gddd_integrity để không phụ thuộc phạm vi địa bàn của phiên).
-- 4. case_document.destroyed_at, destroyed_by_due_item_id: dấu "đã tiêu huỷ" (tệp đã xoá khỏi kho đối tượng,
--    dòng giữ lại làm dấu vết). Đã đặt thì không bỏ, không đổi. Đường tải giấy tờ đã tiêu huỷ trả
--    410 DOCUMENT_DESTROYED (docs/04 mục 1.5).
-- 5. Chính sách hàng cho retention_due_item và retention_legal_hold theo admin_unit_code (CLAUDE.md ràng buộc
--    10): cán bộ trong phạm vi, tiến trình nền (system). Quản trị hệ thống không thấy dòng nào (ràng buộc 9,
--    app_scope_reader loại system_admin).
-- Trigger tách theo sự kiện (INSERT, UPDATE, DELETE riêng).
-- Phụ thuộc: common V001 (forbid_update_delete), V002 (hàm ngữ cảnh phiên, gddd_integrity), document V001–V003.
-- =============================================================================

SET search_path TO document, common, public;

-- -----------------------------------------------------------------------------
-- 1. Nối loại giấy tờ với dòng danh mục thời hạn
-- -----------------------------------------------------------------------------
ALTER TABLE document_type ADD COLUMN IF NOT EXISTS retention_policy_code text REFERENCES retention_policy(code);
COMMENT ON COLUMN document_type.retention_policy_code IS
  'Dòng danh mục thời hạn lưu trữ áp cho loại giấy tờ (T4.C1, đề xuất). Rỗng: chưa gắn, không lập mục đến hạn (QT-RT6).';

-- -----------------------------------------------------------------------------
-- 2. Lịch sử phiên bản danh mục thời hạn
-- -----------------------------------------------------------------------------
CREATE TABLE retention_policy_history (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  policy_code         text NOT NULL REFERENCES retention_policy(code),
  policy_version      integer NOT NULL,
  operation           text NOT NULL,
  name                text NOT NULL,
  document_group      text NOT NULL,
  retention_months    integer,
  is_permanent        boolean NOT NULL,
  start_event         retention_start_event NOT NULL,
  action_on_expiry    retention_expiry_action NOT NULL,
  legal_basis         text NOT NULL,
  effective_from      date NOT NULL,
  effective_to        date,
  changed_by          uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  changed_at          timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_rph_version UNIQUE (policy_code, policy_version),
  CONSTRAINT chk_rph_operation CHECK (operation IN ('insert', 'update'))
);
COMMENT ON TABLE retention_policy_history IS
  'Bản chụp mỗi phiên bản của retention_policy (QT-RT5, T4.C1, đề xuất). Chỉ thêm, ghi bằng trigger.';

CREATE OR REPLACE FUNCTION record_retention_policy_history() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  INSERT INTO document.retention_policy_history (
    policy_code, policy_version, operation, name, document_group, retention_months, is_permanent,
    start_event, action_on_expiry, legal_basis, effective_from, effective_to, changed_by)
  VALUES (
    NEW.code, NEW.version, lower(TG_OP), NEW.name, NEW.document_group, NEW.retention_months, NEW.is_permanent,
    NEW.start_event, NEW.action_on_expiry, NEW.legal_basis, NEW.effective_from, NEW.effective_to, NEW.updated_by);
  RETURN NULL;
END;
$$;
CREATE TRIGGER trg_retention_policy_history_ins AFTER INSERT ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION record_retention_policy_history();
CREATE TRIGGER trg_retention_policy_history_upd AFTER UPDATE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION record_retention_policy_history();

CREATE TRIGGER trg_rph_no_update BEFORE UPDATE ON retention_policy_history
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();
CREATE TRIGGER trg_rph_no_delete BEFORE DELETE ON retention_policy_history
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- Sửa một dòng danh mục: không đổi mã, phải tăng version (mỗi phiên bản một bản chụp).
CREATE OR REPLACE FUNCTION guard_retention_policy_update() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.code IS DISTINCT FROM OLD.code THEN
    RAISE EXCEPTION 'retention_policy %: khong doi ma dong danh muc', OLD.code
      USING ERRCODE = 'check_violation';
  END IF;
  IF NEW.version <= OLD.version THEN
    RAISE EXCEPTION 'retention_policy %: moi lan sua phai tang version (QT-RT5)', OLD.code
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_retention_policy_guard_upd BEFORE UPDATE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION guard_retention_policy_update();
CREATE TRIGGER trg_retention_policy_no_delete BEFORE DELETE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- Dòng đã có trước migration này: ghi bản chụp phiên bản hiện tại (cơ sở dữ liệu trống thì không có dòng nào).
INSERT INTO retention_policy_history (
  policy_code, policy_version, operation, name, document_group, retention_months, is_permanent,
  start_event, action_on_expiry, legal_basis, effective_from, effective_to, changed_by)
SELECT code, version, 'insert', name, document_group, retention_months, is_permanent,
       start_event, action_on_expiry, legal_basis, effective_from, effective_to, updated_by
  FROM retention_policy;

ALTER TABLE retention_due_item ADD COLUMN IF NOT EXISTS policy_version integer;
COMMENT ON COLUMN retention_due_item.policy_version IS
  'Phiên bản retention_policy đã dùng để tính hạn (retention_policy_history). Hạn đã tính giữ nguyên khi danh mục đổi (QT-RT5).';

-- -----------------------------------------------------------------------------
-- 3. Cờ giữ lại vì lý do pháp lý, mức hồ sơ
-- -----------------------------------------------------------------------------
CREATE TABLE retention_legal_hold (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                 uuid NOT NULL,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  case_code               text NOT NULL,
  admin_unit_code         text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code); lấy từ CaseAccessService lúc đặt cờ
  reason                  text NOT NULL,
  basis_document_no       text,
  set_by_officer_id       uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  set_at                  timestamptz NOT NULL DEFAULT now(),
  released_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  released_at             timestamptz,
  release_reason          text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_rlh_reason CHECK (btrim(reason) <> ''),
  CONSTRAINT chk_rlh_case_code CHECK (btrim(case_code) <> ''),
  CONSTRAINT chk_rlh_basis CHECK (basis_document_no IS NULL OR btrim(basis_document_no) <> ''),
  CONSTRAINT chk_rlh_release CHECK (
    (released_at IS NULL AND released_by_officer_id IS NULL AND release_reason IS NULL)
    OR (released_at IS NOT NULL AND released_by_officer_id IS NOT NULL
        AND release_reason IS NOT NULL AND btrim(release_reason) <> '')),
  CONSTRAINT chk_rlh_release_after CHECK (released_at IS NULL OR released_at >= set_at)
);
COMMENT ON TABLE retention_legal_hold IS
  'Cờ giữ lại vì lý do pháp lý ở mức hồ sơ (docs/09 mục 9.11, docs/07 A-18; T4.C1, đề xuất). Lan sang mọi giấy tờ của hồ sơ.';
-- Mỗi hồ sơ tối đa một cờ đang hiệu lực.
CREATE UNIQUE INDEX uq_rlh_active_case ON retention_legal_hold (case_id) WHERE released_at IS NULL;
CREATE INDEX idx_rlh_unit ON retention_legal_hold (admin_unit_code, released_at);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON retention_legal_hold
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Chỉ một chuyển: đang hiệu lực -> đã gỡ. Cột lúc đặt cờ không đổi.
CREATE OR REPLACE FUNCTION guard_retention_legal_hold_update() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.released_at IS NOT NULL THEN
    RAISE EXCEPTION 'retention_legal_hold %: co da go, khong sua', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  IF NEW.case_id IS DISTINCT FROM OLD.case_id OR NEW.case_code IS DISTINCT FROM OLD.case_code
     OR NEW.admin_unit_code IS DISTINCT FROM OLD.admin_unit_code OR NEW.reason IS DISTINCT FROM OLD.reason
     OR NEW.basis_document_no IS DISTINCT FROM OLD.basis_document_no
     OR NEW.set_by_officer_id IS DISTINCT FROM OLD.set_by_officer_id OR NEW.set_at IS DISTINCT FROM OLD.set_at THEN
    RAISE EXCEPTION 'retention_legal_hold %: chi ghi duoc cot go co', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_rlh_guard_upd BEFORE UPDATE ON retention_legal_hold
  FOR EACH ROW EXECUTE FUNCTION guard_retention_legal_hold_update();
CREATE TRIGGER trg_rlh_no_delete BEFORE DELETE ON retention_legal_hold
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

ALTER TABLE retention_due_item ADD COLUMN IF NOT EXISTS legal_hold_id uuid REFERENCES retention_legal_hold(id);
ALTER TABLE retention_due_item ADD COLUMN IF NOT EXISTS legal_hold_release_reason text;
ALTER TABLE retention_due_item ADD CONSTRAINT chk_rdi_hold_release CHECK (
  legal_hold_released_at IS NULL
  OR (legal_hold_released_by IS NOT NULL AND legal_hold_release_reason IS NOT NULL
      AND btrim(legal_hold_release_reason) <> ''));
COMMENT ON COLUMN retention_due_item.legal_hold_id IS
  'Cờ mức hồ sơ (retention_legal_hold) đang hoặc đã giữ mục này (T4.C1, đề xuất).';

-- -----------------------------------------------------------------------------
-- 4. Dấu "đã tiêu huỷ" trên giấy tờ
-- -----------------------------------------------------------------------------
ALTER TABLE case_document ADD COLUMN IF NOT EXISTS destroyed_at timestamptz;
ALTER TABLE case_document ADD COLUMN IF NOT EXISTS destroyed_by_due_item_id uuid REFERENCES retention_due_item(id);
ALTER TABLE case_document ADD CONSTRAINT chk_doc_destroyed CHECK (
  (destroyed_at IS NULL) = (destroyed_by_due_item_id IS NULL));
COMMENT ON COLUMN case_document.destroyed_at IS
  'Thời điểm tệp bị tiêu huỷ theo quyết định ở retention_due_item (T4.C1, đề xuất). Dòng giữ lại; đường tải trả 410 DOCUMENT_DESTROYED.';

CREATE OR REPLACE FUNCTION guard_case_document_destroyed() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.destroyed_at IS NOT NULL
     AND (NEW.destroyed_at IS DISTINCT FROM OLD.destroyed_at
          OR NEW.destroyed_by_due_item_id IS DISTINCT FROM OLD.destroyed_by_due_item_id) THEN
    RAISE EXCEPTION 'Giấy tờ % đã tiêu huỷ: không bỏ, không đổi dấu tiêu huỷ', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_case_document_destroyed BEFORE UPDATE OF destroyed_at, destroyed_by_due_item_id
  ON case_document FOR EACH ROW EXECUTE FUNCTION guard_case_document_destroyed();

-- -----------------------------------------------------------------------------
-- 5. Không xác nhận tiêu huỷ giấy tờ của hồ sơ đang có cờ giữ lại
-- -----------------------------------------------------------------------------
GRANT USAGE ON SCHEMA document TO gddd_integrity;
GRANT SELECT (id, case_id) ON case_document TO gddd_integrity;
GRANT SELECT (case_id, released_at) ON retention_legal_hold TO gddd_integrity;

CREATE OR REPLACE FUNCTION retention_case_on_hold(p_target_type text, p_target_id uuid) RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = document, pg_catalog
AS $$
  SELECT p_target_type = 'case_document'
     AND EXISTS (SELECT 1
                   FROM case_document d
                   JOIN retention_legal_hold h ON h.case_id = d.case_id AND h.released_at IS NULL
                  WHERE d.id = p_target_id)
$$;
COMMENT ON FUNCTION retention_case_on_hold(text, uuid) IS
  'Đối tượng thuộc hồ sơ đang có cờ giữ lại vì lý do pháp lý; không lọc theo phạm vi phiên (T4.C1). Chủ gddd_integrity.';

CREATE OR REPLACE FUNCTION guard_retention_due_item_hold() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.status IN ('confirmed', 'destroyed') AND NEW.status IS DISTINCT FROM OLD.status
     AND document.retention_case_on_hold(NEW.target_type, NEW.target_id) THEN
    RAISE EXCEPTION 'retention_due_item %: ho so dang co co giu lai vi ly do phap ly, khong tieu huy', NEW.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_rdi_hold_blocks_destroy BEFORE UPDATE OF status ON retention_due_item
  FOR EACH ROW EXECUTE FUNCTION guard_retention_due_item_hold();

-- -----------------------------------------------------------------------------
-- 6. Quyền và chính sách hàng
-- -----------------------------------------------------------------------------
GRANT SELECT, INSERT ON retention_policy_history TO svc_document;
GRANT SELECT, INSERT, UPDATE ON retention_legal_hold TO svc_document;

ALTER TABLE retention_due_item ENABLE ROW LEVEL SECURITY;
ALTER TABLE retention_due_item FORCE ROW LEVEL SECURITY;
CREATE POLICY p_rdi_scope ON retention_due_item
  USING (common.app_unit_in_scope(admin_unit_code))
  WITH CHECK (common.app_unit_in_scope(admin_unit_code));
CREATE POLICY p_rdi_system ON retention_due_item
  USING (common.app_actor_kind() = 'system')
  WITH CHECK (common.app_actor_kind() = 'system');

ALTER TABLE retention_legal_hold ENABLE ROW LEVEL SECURITY;
ALTER TABLE retention_legal_hold FORCE ROW LEVEL SECURITY;
CREATE POLICY p_rlh_scope ON retention_legal_hold
  USING (common.app_unit_in_scope(admin_unit_code))
  WITH CHECK (common.app_unit_in_scope(admin_unit_code));
CREATE POLICY p_rlh_system ON retention_legal_hold
  USING (common.app_actor_kind() = 'system')
  WITH CHECK (common.app_actor_kind() = 'system');

CALL common.transfer_schema_ownership('document');

-- Sau khi chuyển chủ: hàm kiểm cờ thuộc gddd_integrity (không chịu chính sách hàng), chỉ svc_document và chủ
-- trigger gọi được.
ALTER FUNCTION retention_case_on_hold(text, uuid) OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION retention_case_on_hold(text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION retention_case_on_hold(text, uuid) TO svc_document, gddd_owner;

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V005__reject_template_checks.sql
--
-- Task T2.C3, gom "Cần sửa hợp đồng" của T2.6, T2.9. Bốn thay đổi (mục 1 gồm cả giá trị
-- action_code 'note' cho ghi chú của cán bộ), đều là ĐỀ XUẤT của tài liệu
-- (không phải bản chốt của chủ đầu tư), trừ mục 1 là thực thi ràng buộc đã chốt:
--
--   1. CLAUDE.md ràng buộc 7 (đã chốt): từ chối hồ sơ chỉ theo lý do mẫu kèm căn cứ pháp lý, không
--      cho nhập lý do tự do. Thân POST /admin/cases/{id}/reject bỏ reason_text (task T2.C3, báo cáo
--      T2.9); ở đây chặn luôn tầng CSDL: dòng case_state_history có action_code = 'reject' không được
--      có reason_text. Áp cho cả lãnh đạo từ chối ở bước duyệt hai cấp (cùng action_code 'reject').
--   2. BR-015 (docs/01 mục 6.2): mỗi lần kiểm điều kiện sinh một bản ghi verification_check mới, không
--      ghi đè. uq_verification_check (case_id, condition_code, is_preliminary) buộc ghi đè (báo cáo
--      T2.6). Thay bằng: cột superseded_at, superseded_by; chỉ mục duy nhất một phần trên bản ghi
--      hiện hành (superseded_at IS NULL); trigger chỉ cho UPDATE đặt superseded_at, superseded_by một
--      lần, không sửa nội dung, không xoá.
--   3. Kiểm bổ sung thứ năm "không bị hạn chế quyền" (docs/04 mục 3.7, QT-V55-2): enum riêng
--      supplementary_check_code và bảng riêng supplementary_check, KHÔNG thêm giá trị thứ năm vào
--      verification_condition_code (Điều 55 đúng 4 khoản, CLAUDE.md). Cùng quy tắc BR-015.
--      Kiểm bổ sung chặn hay chỉ cảnh báo: CẦN CHỐT CC-167.
-- Phụ thuộc: transaction V001, V002.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- -----------------------------------------------------------------------------
-- 1. Từ chối không có lý do tự do
-- -----------------------------------------------------------------------------

ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_reject_no_free_text CHECK (action_code <> 'reject' OR reason_text IS NULL);
COMMENT ON CONSTRAINT chk_csh_reject_no_free_text ON case_state_history IS
  'CLAUDE.md rang buoc 7: tu choi chi theo ly do mau (reject_reason_code) kem can cu phap ly, khong ly do tu do (T2.C3).';

-- Ghi chú của cán bộ (POST /admin/cases/{id}/notes, case.internal_note): một dòng case_state_history
-- action_code = 'note', from_state = to_state, không đổi trạng thái hồ sơ. chk_csh_action thay bằng chk_csh_action_code (đổi tên để bản gộp chỉ có một định nghĩa hiện hành của tập giá trị). Trước đây chk_csh_action
-- không có giá trị nào cho ghi chú (báo cáo T2.9, CẦN CHỐT T2.9-NOTE-BODY). Đề xuất của tài liệu.
ALTER TABLE case_state_history DROP CONSTRAINT chk_csh_action;
ALTER TABLE case_state_history ADD CONSTRAINT chk_csh_action_code CHECK (action_code IN
    ('submit', 'receive', 'assign', 'approve', 'reject', 'request_supplement',
     'fulfil_supplement', 'suspend', 'resume', 'return', 'cancel', 'publish',
     'deposit', 'notarize', 'register', 'complete', 'leader_approve', 'data_edit', 'note'));
ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_note CHECK (action_code <> 'note'
    OR (from_state = to_state AND reason_text IS NOT NULL AND length(btrim(reason_text)) > 0
        AND (NOT is_internal_note OR NOT visible_to_citizen)));

-- -----------------------------------------------------------------------------
-- 2. verification_check: chỉ thêm, không ghi đè (BR-015)
-- -----------------------------------------------------------------------------

ALTER TABLE verification_check DROP CONSTRAINT uq_verification_check;
ALTER TABLE verification_check
  ADD COLUMN superseded_at timestamptz,
  ADD COLUMN superseded_by uuid REFERENCES verification_check(id) DEFERRABLE INITIALLY DEFERRED,
  ADD CONSTRAINT chk_verification_superseded CHECK ((superseded_at IS NULL) = (superseded_by IS NULL)),
  ADD CONSTRAINT chk_verification_not_self CHECK (superseded_by IS DISTINCT FROM id);
COMMENT ON COLUMN verification_check.superseded_at IS
  'Thoi diem ban ghi bi thay boi lan kiem moi (BR-015). NULL la ban ghi hien hanh.';
-- Mỗi điều kiện có đúng một bản ghi hiện hành cho mỗi loại (sơ bộ, chính thức).
CREATE UNIQUE INDEX uq_verification_check_current
  ON verification_check (case_id, condition_code, is_preliminary) WHERE superseded_at IS NULL;

-- Hàm chung cho hai bảng kiểm: UPDATE chỉ được đặt superseded_at, superseded_by từ NULL sang có giá
-- trị (cùng lúc set_updated_at đổi updated_at, service tăng version); mọi cột khác giữ nguyên.
CREATE OR REPLACE FUNCTION guard_check_append_only() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  movable CONSTANT text[] := ARRAY['superseded_at', 'superseded_by', 'updated_at', 'version'];
BEGIN
  IF TG_OP = 'DELETE' THEN
    RAISE EXCEPTION '%: khong duoc xoa ban ghi kiem (BR-015)', TG_TABLE_NAME
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF OLD.superseded_at IS NOT NULL THEN
    RAISE EXCEPTION '% %: ban ghi da bi thay, khong sua duoc (BR-015)', TG_TABLE_NAME, OLD.id
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.superseded_at IS NULL THEN
    RAISE EXCEPTION '% %: chi duoc dat superseded_at, superseded_by; ket qua moi phai la ban ghi moi (BR-015)',
      TG_TABLE_NAME, OLD.id
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF (to_jsonb(NEW) - movable) IS DISTINCT FROM (to_jsonb(OLD) - movable) THEN
    RAISE EXCEPTION '% %: khong duoc sua noi dung ban ghi kiem (BR-015)', TG_TABLE_NAME, OLD.id
      USING ERRCODE = 'restrict_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_verification_check_append_only
  BEFORE UPDATE OR DELETE ON verification_check
  FOR EACH ROW EXECUTE FUNCTION guard_check_append_only();

-- -----------------------------------------------------------------------------
-- 3. Kiểm bổ sung thứ năm, tách khỏi Điều 55
-- -----------------------------------------------------------------------------

-- Đúng một giá trị. Không gộp vào verification_condition_code.
CREATE TYPE supplementary_check_code AS ENUM ('no_right_restriction');

CREATE TABLE supplementary_check (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL REFERENCES shared.transaction_case(id),
  check_code                supplementary_check_code NOT NULL,
  legal_clause              text NOT NULL,
  result                    verification_result NOT NULL DEFAULT 'pending',
  is_preliminary            boolean NOT NULL DEFAULT true,
  data_source               verification_data_source NOT NULL,
  source_reference          text,
  source_snapshot           jsonb,
  evidence_note             text,
  related_restriction_id    uuid,  -- tham chiếu land_parcel.parcel_restriction(id), đồng bộ qua sự kiện, không khoá ngoại
  checked_by                uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  checked_at                timestamptz,
  superseded_at             timestamptz,
  superseded_by             uuid REFERENCES supplementary_check(id) DEFERRABLE INITIALLY DEFERRED,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_supplementary_official CHECK (is_preliminary = true OR checked_by IS NOT NULL),
  CONSTRAINT chk_supplementary_superseded CHECK ((superseded_at IS NULL) = (superseded_by IS NULL)),
  CONSTRAINT chk_supplementary_not_self CHECK (superseded_by IS DISTINCT FROM id),
  -- QT-V55-3: căn cứ của kiểm bổ sung không viện dẫn một khoản nào của Điều 55.
  CONSTRAINT chk_supplementary_not_article55 CHECK (
    legal_clause !~* 'kho[aả]n[[:space:]]+[0-9]+[[:space:]]+(đ|d)i[eềê]u[[:space:]]+55')
);
COMMENT ON TABLE supplementary_check IS
  'Kiem bo sung ngoai Dieu 55 (khong bi han che quyen, Luat Dat dai 2024). Khong cong vao passed_count (QT-V55-1, QT-V55-2). Chi them, khong ghi de (BR-015).';
CREATE UNIQUE INDEX uq_supplementary_check_current
  ON supplementary_check (case_id, check_code, is_preliminary) WHERE superseded_at IS NULL;
CREATE INDEX idx_supplementary_case ON supplementary_check (case_id, check_code);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON supplementary_check
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();
CREATE TRIGGER trg_supplementary_check_append_only
  BEFORE UPDATE OR DELETE ON supplementary_check
  FOR EACH ROW EXECUTE FUNCTION guard_check_append_only();

GRANT SELECT, INSERT, UPDATE ON supplementary_check TO svc_transaction;
ALTER TABLE supplementary_check ENABLE ROW LEVEL SECURITY;
ALTER TABLE supplementary_check FORCE ROW LEVEL SECURITY;
CREATE POLICY p_supplementary_check_case ON supplementary_check
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplementary_check.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplementary_check.case_id));

CALL common.transfer_schema_ownership('transaction');

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V012__setting_approval_complaint_code.sql
--
-- Task T4.C2 (hợp đồng sau T4.5 transaction-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Phê duyệt đề nghị thay đổi cấu hình (docs/04 QT-S3, QT-S6–QT-S9). system_setting_history vẫn chỉ INSERT;
--    mỗi dòng là một sự kiện, phân loại bằng cột mới change_kind:
--      applied   thay đổi có hiệu lực ngay (khoá không cần lãnh đạo duyệt, hoặc hệ thống, migration);
--      proposed  đề nghị chờ lãnh đạo duyệt, giá trị chưa đổi;
--      approved  lãnh đạo phê duyệt một đề nghị (proposal_id), giá trị được áp dụng;
--      rejected  lãnh đạo từ chối một đề nghị (proposal_id), giá trị không đổi, bắt buộc decision_note.
--    Đề nghị còn chờ = dòng proposed mới nhất của khoá, chưa có dòng approved hoặc rejected trỏ tới, và không có
--    dòng applied hoặc approved nào ghi sau nó (đề nghị mới thay đề nghị cũ). Người phê duyệt, từ chối khác người
--    đề nghị (docs/06 mục 2.5), chặn ở trigger. Mỗi đề nghị nhiều nhất một quyết định (uq_ssh_decision).
--    Tương thích ngược: mặc định change_kind = 'applied', nên mã T4.5 chưa ghi cột mới vẫn chạy (dòng đề nghị của nó
--    được ghi là applied, approved_by rỗng); transaction-service phải ghi đúng change_kind ở task sau.
--    Dòng có sẵn được phân loại lại theo quy ước T4.5 (IsProposal): khoá requires_leader_approval, có người đề nghị,
--    chưa có người duyệt là proposed; dòng có approved_by_officer_id mà tìm được đề nghị cùng khoá, cùng new_value,
--    ghi trước nó là approved. Cập nhật dòng cũ phải tạm tắt trigger chỉ-INSERT trong giao dịch của migration.
-- 2. business_code_sequence.chk_bcs_kind thêm 'complaint': một bộ đếm theo năm dùng chung cho mã văn bản
--    PA-/KN-/TC-yyyy-nnnnn và số giấy biên nhận BN-yyyy-nnnnn (cùng số thứ tự, docs/04 QT-K5, BR-070). Một loại
--    chứ không hai vì biên nhận mang đúng số của văn bản; hai bộ đếm sẽ lệch nhau. CẦN CHỐT: BR-070.
-- Phụ thuộc: transaction V001, V008.
-- =============================================================================

SET search_path TO transaction, common, public;

-- 1. system_setting_history --------------------------------------------------------
ALTER TABLE system_setting_history
  ADD COLUMN change_kind             text NOT NULL DEFAULT 'applied',
  ADD COLUMN proposal_id             uuid REFERENCES system_setting_history(id),
  ADD COLUMN rejected_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  ADD COLUMN decision_note           text;

COMMENT ON COLUMN system_setting_history.change_kind IS
  'applied, proposed, approved, rejected (T4.C2, đề xuất; docs/04 QT-S6).';
COMMENT ON COLUMN system_setting_history.proposal_id IS
  'Dòng proposed mà dòng approved hoặc rejected quyết định. Rỗng với applied, proposed.';
COMMENT ON COLUMN system_setting_history.decision_note IS
  'Ghi chú phê duyệt (tuỳ chọn) hoặc lý do từ chối (bắt buộc với rejected).';

ALTER TABLE system_setting_history DISABLE TRIGGER trg_setting_history_immutable;

UPDATE system_setting_history h
   SET change_kind = 'proposed'
  FROM system_setting s
 WHERE s.key = h.setting_key
   AND s.requires_leader_approval
   AND h.changed_by_officer_id IS NOT NULL
   AND h.approved_by_officer_id IS NULL;

WITH pair AS (
  SELECT a.id AS approval_id,
         (SELECT q.id FROM system_setting_history q
           WHERE q.setting_key = a.setting_key
             AND q.change_kind = 'proposed'
             AND q.new_value = a.new_value
             AND q.created_at <= a.created_at
             AND q.id <> a.id
           ORDER BY q.created_at DESC, q.id DESC
           LIMIT 1) AS proposal_id
    FROM system_setting_history a
   WHERE a.approved_by_officer_id IS NOT NULL
)
UPDATE system_setting_history h
   SET change_kind = 'approved',
       proposal_id = pair.proposal_id
  FROM pair
 WHERE h.id = pair.approval_id
   AND pair.proposal_id IS NOT NULL;

ALTER TABLE system_setting_history ENABLE TRIGGER trg_setting_history_immutable;

ALTER TABLE system_setting_history
  ADD CONSTRAINT chk_ssh_change_kind CHECK (change_kind IN ('applied', 'proposed', 'approved', 'rejected')),
  ADD CONSTRAINT chk_ssh_proposal_link CHECK (
    (change_kind IN ('approved', 'rejected')) = (proposal_id IS NOT NULL)),
  ADD CONSTRAINT chk_ssh_proposed CHECK (
    change_kind <> 'proposed'
    OR (changed_by_officer_id IS NOT NULL AND approved_by_officer_id IS NULL AND rejected_by_officer_id IS NULL)),
  ADD CONSTRAINT chk_ssh_approved CHECK (
    change_kind <> 'approved'
    OR (approved_by_officer_id IS NOT NULL AND rejected_by_officer_id IS NULL)),
  ADD CONSTRAINT chk_ssh_rejected CHECK (
    change_kind <> 'rejected'
    OR (rejected_by_officer_id IS NOT NULL AND approved_by_officer_id IS NULL
        AND decision_note IS NOT NULL AND length(btrim(decision_note)) > 0)),
  ADD CONSTRAINT chk_ssh_rejected_by_only_rejected CHECK (
    rejected_by_officer_id IS NULL OR change_kind = 'rejected');

CREATE UNIQUE INDEX uq_ssh_decision ON system_setting_history (proposal_id) WHERE proposal_id IS NOT NULL;

-- Dòng quyết định phải trỏ tới một đề nghị cùng khoá, và người quyết định khác người đề nghị.
-- Chỉ INSERT (bảng không cho UPDATE, DELETE), nên một trigger BEFORE INSERT.
CREATE OR REPLACE FUNCTION guard_setting_history_decision() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  p "transaction".system_setting_history%ROWTYPE;
  decider uuid;
BEGIN
  IF NEW.change_kind NOT IN ('approved', 'rejected') THEN
    RETURN NEW;
  END IF;
  SELECT * INTO p FROM "transaction".system_setting_history WHERE id = NEW.proposal_id;
  IF NOT FOUND OR p.change_kind <> 'proposed' OR p.setting_key <> NEW.setting_key THEN
    RAISE EXCEPTION 'system_setting_history %: proposal_id phai tro toi mot de nghi (proposed) cung khoa', NEW.setting_key
      USING ERRCODE = 'check_violation';
  END IF;
  decider := COALESCE(NEW.approved_by_officer_id, NEW.rejected_by_officer_id);
  IF decider = p.changed_by_officer_id THEN
    RAISE EXCEPTION 'system_setting_history %: nguoi de nghi khong tu phe duyet hay tu choi de nghi cua minh', NEW.setting_key
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_ssh_decision_ins BEFORE INSERT ON system_setting_history
  FOR EACH ROW EXECUTE FUNCTION guard_setting_history_decision();

-- 2. business_code_sequence ---------------------------------------------------------
ALTER TABLE business_code_sequence DROP CONSTRAINT chk_bcs_kind;
ALTER TABLE business_code_sequence
  ADD CONSTRAINT chk_bcs_kind CHECK (code_kind IN ('payment_order', 'complaint'));
COMMENT ON TABLE business_code_sequence IS
  'Bo dem ma nghiep vu toan thanh pho theo nam: payment_order (order_code DN-<nam>-<6 chu so>, CC-200); complaint (complaint_code PA/KN/TC-<nam>-<5 chu so> va receipt_no BN-<nam>-<5 chu so> cung so thu tu, T4.C2, BR-070). De xuat.';

CALL common.transfer_schema_ownership('transaction');

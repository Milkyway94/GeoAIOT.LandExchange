-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V007__reject_reason_not_return.sql
--
-- Task T2.C12, từ báo cáo V2 lần 3 lỗi L10. Thực thi luật đã chốt (CLAUDE.md, quy ước mã nguồn): phân biệt
-- `rejected` (từ chối về nội dung, công dân có quyền khiếu nại 30 ngày) với `returned` (trả lại vì quá hạn
-- bổ sung, công dân nộp hồ sơ mới). Cách chặn ở tầng CSDL dưới đây là ĐỀ XUẤT của tài liệu.
--
-- V001 nạp sẵn mẫu lý do từ chối 'supplement_expired' ("Quá hạn bổ sung hồ sơ"), nên cán bộ từ chối được
-- một hồ sơ quá hạn bổ sung và hồ sơ đó thành `rejected` có quyền khiếu nại — đúng điều luật cấm
-- (báo cáo V2 lần 3, L10, hồ sơ CT-GL-902-001). Quá hạn bổ sung chỉ đi đường hệ thống
-- `awaiting_supplement` -> `returned` (action_code 'return', docs/01 mục 3.2), không phải một lý do từ chối.
--
--   1. Ngừng dùng mẫu 'supplement_expired' (is_active = false), không xoá: case_state_history tham chiếu
--      reject_reason(code), và dòng lịch sử đã ghi (nếu có) giữ nguyên vì bảng bất biến. Không sửa V001.
--      chk_reject_not_return_group chặn bật lại mẫu này (kể cả qua PUT /admin/reject-reasons/{code}).
--   2. Trigger trên case_state_history: dòng 'reject' mới chỉ nhận mẫu lý do đang hiệu lực (is_active).
--      Áp cho mọi mẫu bị ngừng dùng sau này, không riêng 'supplement_expired'. Dòng đã ghi không bị kiểm lại.
--   3. Ràng buộc hình dạng giữa action_code và to_state: 'reject' chỉ dẫn tới `rejected`; 'return' chỉ dẫn
--      tới `returned`; dòng chuyển vào `returned` không mang reject_reason_code. NOT VALID như transaction
--      V006: lịch sử đã ghi trên máy phát triển trước migration này không bị kiểm lại.
-- Phụ thuộc: transaction V001, V002, V005.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- -----------------------------------------------------------------------------
-- 1. Ngừng dùng mẫu lý do "Quá hạn bổ sung hồ sơ"
-- -----------------------------------------------------------------------------

UPDATE reject_reason
   SET is_active = false,
       version = version + 1
 WHERE code = 'supplement_expired' AND is_active;

ALTER TABLE reject_reason
  ADD CONSTRAINT chk_reject_not_return_group CHECK (code <> 'supplement_expired' OR NOT is_active);
COMMENT ON CONSTRAINT chk_reject_not_return_group ON reject_reason IS
  'Qua han bo sung la tra lai (returned), khong phai tu choi (rejected); mau supplement_expired khong duoc bat lai (T2.C12, V2 lan 3 L10).';

-- -----------------------------------------------------------------------------
-- 2. Dòng 'reject' mới chỉ nhận mẫu lý do đang hiệu lực
-- -----------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION guard_reject_reason_active() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM "transaction".reject_reason r
                  WHERE r.code = NEW.reject_reason_code AND r.is_active) THEN
    RAISE EXCEPTION 'case_state_history: ly do tu choi % khong con hieu luc hoac thuoc nhom tra lai (returned)',
      NEW.reject_reason_code
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_csh_reject_reason_active
  BEFORE INSERT ON case_state_history
  FOR EACH ROW WHEN (NEW.action_code = 'reject')
  EXECUTE FUNCTION guard_reject_reason_active();

-- -----------------------------------------------------------------------------
-- 3. Hình dạng reject -> rejected, return -> returned
-- -----------------------------------------------------------------------------

ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_reject_to_rejected CHECK (action_code <> 'reject' OR to_state = 'rejected') NOT VALID;
ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_return_to_returned CHECK (action_code <> 'return' OR to_state = 'returned') NOT VALID;
ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_returned_not_reject CHECK (
    to_state <> 'returned' OR from_state IS NOT DISTINCT FROM 'returned'
    OR (action_code = 'return' AND reject_reason_code IS NULL)) NOT VALID;
COMMENT ON CONSTRAINT chk_csh_returned_not_reject ON case_state_history IS
  'Tra lai (returned) khong phai quyet dinh tu choi: chi action return, khong reject_reason_code (T2.C12).';

CALL common.transfer_schema_ownership('transaction');

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V005__verification_code.sql
--
-- Task T2.C10, từ báo cáo V2 (lỗi L1, CC-103). ĐỀ XUẤT MẶC ĐỊNH của tài liệu, không phải bản chốt:
-- CC-103 (nguồn của mã xác minh) vẫn mở; bảng này cho phép lập trình trong khi chờ trả lời
-- (CLAUDE.md "làm được bằng tham số hoá thì làm"). Xem docs/09 mục 9.6 "Mã xác minh và mã giao
-- dịch: hai thứ khác nhau", docs/04 mục 3.16 QT-VC3, QT-VC9, QT-VC10, docs/03 mục 10.2c.
--
-- Mã xác minh là KHOÁ TRA CỨU cho công dân, không phải bằng chứng kỹ thuật:
--   - sinh bằng bộ sinh số ngẫu nhiên an toàn, 16 byte (128 bit), mã hoá base64url không đệm, đúng
--     22 ký tự (QT-VC3); không suy ra được từ mã hồ sơ, id bản ghi hay thời điểm;
--   - một mã cho một bản ghi được ghi mốc (record_type, record_id), gán MỘT LẦN, CHỈ KHI bản ghi đã thuộc
--     một lô primary ở trạng thái confirmed (trigger trg_vc_guard). Chưa ghi mốc thì không có mã nào
--     (CLAUDE.md ràng buộc 6: không mã giả);
--   - không đổi khi chuyển pha (cutover chỉ đổi anchor_role): trạng thái toàn vẹn khi tra luôn tính lại
--     trên lớp đang là primary của lô (docs/03 mục 10.2a), nên mã giữ nguyên còn nguồn đối chiếu đổi.
-- Mã giao dịch trên sổ cái (blockchain_anchor.tx_hash, mắt chuỗi băm) là bằng chứng kỹ thuật, cán bộ
-- xem; KHÔNG dùng làm mã xác minh cho công dân.
--
-- Bảng bất biến (forbid_update_delete), svc_blockchain chỉ SELECT, INSERT như ba bảng bất biến khác của
-- schema (V002). Không chính sách hàng: schema blockchain không bật RLS ở bảng nào; endpoint tra cứu
-- công khai đọc qua blockchain-service, không trả cột nào của bảng ngoài bốn trường QT-VC8.
-- Phụ thuộc: common V001 (forbid_update_delete), blockchain V001, V002.
-- =============================================================================

SET search_path TO blockchain, common, public;

CREATE TABLE verification_code (
  id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  code         text NOT NULL,
  record_type  ledger_record_type NOT NULL,
  record_id    uuid NOT NULL,
  anchor_id    uuid NOT NULL REFERENCES blockchain_anchor(id),
  assigned_at  timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_vc_code   UNIQUE (code),
  CONSTRAINT uq_vc_record UNIQUE (record_type, record_id),
  -- base64url không đệm của đúng 16 byte: 22 ký tự, ký tự cuối chỉ mang 2 bit nên thuộc {A, Q, g, w}.
  -- Chặn mã ngắn, mã có tiền tố dễ đoán và mã không phải mã hoá chuẩn của 16 byte ngẫu nhiên.
  CONSTRAINT chk_vc_code_format CHECK (code ~ '^[A-Za-z0-9_-]{21}[AQgw]$')
);
COMMENT ON TABLE verification_code IS
  'Ma xac minh cua cong dan: khoa tra cuu ngau nhien 128 bit, gan mot lan khi ban ghi da thuoc lo primary confirmed. Bat bien (T2.C10, de xuat mac dinh, CC-103 con mo).';
COMMENT ON COLUMN verification_code.code IS
  'base64url khong dem cua 16 byte tu bo sinh so ngau nhien an toan, dung 22 ky tu (QT-VC3). Hien thi nguyen van.';
COMMENT ON COLUMN verification_code.anchor_id IS
  'Lo primary da confirmed tai thoi diem gan ma. Tra cuu van tinh trang thai tren lop dang la primary cua lo (anchor_group_id), khong tren cot nay.';

CREATE INDEX idx_vc_anchor ON verification_code (anchor_id);

-- Chỉ gán mã khi bản ghi đã nằm trong một lô primary đã confirmed. Không có cờ, cấu hình hay nhánh
-- nào gán mã sớm hơn (ràng buộc 6: không mã giả, không mã tạm).
CREATE OR REPLACE FUNCTION guard_verification_code() RETURNS trigger
LANGUAGE plpgsql
SET search_path = blockchain, common, public
AS $$
BEGIN
  IF NOT EXISTS (
    SELECT 1
      FROM blockchain_anchor a
      JOIN anchor_record_link l ON l.anchor_id = a.id
     WHERE a.id = NEW.anchor_id
       AND a.anchor_role = 'primary'
       AND a.status = 'confirmed'
       AND l.record_type = NEW.record_type
       AND l.record_id = NEW.record_id) THEN
    RAISE EXCEPTION
      'verification_code: chi gan ma khi ban ghi (%, %) thuoc lo primary da confirmed; lo % chua dat (rang buoc 6, khong ma gia)',
      NEW.record_type, NEW.record_id, NEW.anchor_id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
COMMENT ON FUNCTION guard_verification_code() IS
  'Chan gan ma xac minh cho ban ghi chua thuoc lo primary confirmed (T2.C10).';

CREATE TRIGGER trg_vc_guard
  BEFORE INSERT ON verification_code
  FOR EACH ROW EXECUTE FUNCTION guard_verification_code();

CREATE TRIGGER trg_vc_immutable
  BEFORE UPDATE OR DELETE ON verification_code
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

GRANT SELECT, INSERT ON verification_code TO svc_blockchain;

CALL common.transfer_schema_ownership('blockchain');

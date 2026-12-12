-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V003__chain_seq_audit_ledger.sql
--
-- Task T2.C2, từ báo cáo T2.3. Mục 1 sửa lỗi; mục 2–5 là ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Sửa lỗi: transaction_hash_chain.seq (IDENTITY) được cấp khi PostgreSQL tính giá trị mặc định,
--    TRƯỚC trigger BEFORE INSERT, tức trước khi trigger lấy khoá khuyến nghị 761001. Hai giao dịch
--    đồng thời có thể nhận seq theo một thứ tự rồi nối chuỗi theo thứ tự ngược lại: mắt có seq nhỏ
--    hơn lại trỏ prev_chain_hash vào mắt có seq lớn hơn, bộ kiểm toàn vẹn duyệt theo seq báo vỡ chuỗi.
--    Sửa: trigger cấp lại seq bằng nextval() SAU khi lấy khoá. Giá trị cấp trước trigger bị bỏ, để
--    lại khoảng trống trong seq (như khi giao dịch rollback); thứ tự seq và thứ tự nối chuỗi trùng
--    nhau vì khoá giữ tới hết giao dịch. Bên gọi đang tự lấy khoá 761001 trước INSERT
--    (blockchain-service, store.chainLockKey) vẫn đúng: khoá khuyến nghị cùng giao dịch lấy lại được.
--    svc_blockchain cần USAGE trên sequence để trigger (chạy bằng quyền người gọi) gọi nextval();
--    quyền này chỉ cho phép tạo khoảng trống, không đặt lại được giá trị (setval cần UPDATE).
-- 2. audit_log thêm ledger_record_type, ledger_record_id: bản ghi kiểm toán mang ledger_record nào
--    (khi có), để tra hai chiều giữa nhật ký và chuỗi băm mà không phải đọc details. Rỗng cả hai
--    hoặc có cả hai. Bảng bất biến: chỉ đặt lúc INSERT.
-- 3. blockchain_anchor thêm dấu thời gian RFC 3161 mức lô (tsa_token, tsa_authority, tsa_timestamp)
--    cho merkle_root của lô, cùng ràng buộc như transaction_hash_chain.chk_thc_tsa.
-- 4. audit_log có phân vùng DEFAULT và hàm bọc ensure_audit_log_partitions (common V005).
-- 5. Chỉ mục anchor_record_link (record_type, record_id) báo cáo T2.3 đề nghị: ĐÃ CÓ từ V001
--    (idx_arl_record), không thêm.
-- Cột lưu mã xác minh (băm) KHÔNG thêm: CC-103 chưa chốt nguồn của mã xác minh.
-- Phụ thuộc: common V005, blockchain V002.
-- =============================================================================

SET search_path TO blockchain, common, public;

-- 1. Cấp seq sau khi lấy khoá -------------------------------------------------
CREATE OR REPLACE FUNCTION enforce_hash_chain_link() RETURNS trigger
LANGUAGE plpgsql
SET search_path = blockchain, common, public
AS $$
DECLARE
  last_chain_hash bytea;
BEGIN
  PERFORM pg_advisory_xact_lock(761001);
  -- seq cấp trước trigger có thể nhỏ hơn seq của giao dịch vừa nối xong: cấp lại sau khoá.
  NEW.seq := nextval(pg_get_serial_sequence('blockchain.transaction_hash_chain', 'seq'));
  SELECT chain_hash INTO last_chain_hash
    FROM transaction_hash_chain
    ORDER BY seq DESC
    LIMIT 1;
  NEW.prev_chain_hash := COALESCE(last_chain_hash,
    '\x0000000000000000000000000000000000000000000000000000000000000000'::bytea);
  NEW.chain_hash := sha256(NEW.prev_chain_hash || NEW.record_hash || int8send(NEW.seq));
  RETURN NEW;
END;
$$;
COMMENT ON FUNCTION enforce_hash_chain_link() IS
  'Nối chuỗi băm: lấy khoá khuyến nghị 761001, cấp seq bằng nextval() sau khoá (T2.C2), tính prev_chain_hash, chain_hash.';

DO $$
BEGIN
  EXECUTE format('GRANT USAGE ON SEQUENCE %s TO svc_blockchain',
                 pg_get_serial_sequence('blockchain.transaction_hash_chain', 'seq'));
END;
$$;

-- 2. audit_log: bản ghi sổ cái đi kèm ------------------------------------------
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS ledger_record_type ledger_record_type;
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS ledger_record_id uuid;
ALTER TABLE audit_log ADD CONSTRAINT chk_audit_ledger_record CHECK (
  (ledger_record_type IS NULL) = (ledger_record_id IS NULL));
COMMENT ON COLUMN audit_log.ledger_record_type IS
  'ledger_record.record_type của sự kiện audit.entry_recorded; rỗng khi hành động không thuộc loại bắt buộc ghi mốc (T2.C2).';
COMMENT ON COLUMN audit_log.ledger_record_id IS
  'ledger_record.record_id; cùng ledger_record_type trỏ tới transaction_hash_chain (record_type, record_id) (T2.C2).';
CREATE INDEX IF NOT EXISTS idx_audit_ledger_record ON audit_log (ledger_record_type, ledger_record_id)
  WHERE ledger_record_id IS NOT NULL;

-- 3. Dấu thời gian TSA mức lô ---------------------------------------------------
ALTER TABLE blockchain_anchor ADD COLUMN IF NOT EXISTS tsa_token bytea;
ALTER TABLE blockchain_anchor ADD COLUMN IF NOT EXISTS tsa_authority text;
ALTER TABLE blockchain_anchor ADD COLUMN IF NOT EXISTS tsa_timestamp timestamptz;
ALTER TABLE blockchain_anchor ADD CONSTRAINT chk_anchor_tsa CHECK (
  tsa_token IS NULL OR (tsa_authority IS NOT NULL AND tsa_timestamp IS NOT NULL));
COMMENT ON COLUMN blockchain_anchor.tsa_token IS
  'Token RFC 3161 (TimeStampToken, DER) trên merkle_root của lô; rỗng khi chưa đóng dấu được (T2.C2, đề xuất).';

-- 4. Phân vùng DEFAULT và hàm bọc ------------------------------------------------
CREATE TABLE audit_log_default PARTITION OF audit_log DEFAULT;
COMMENT ON TABLE audit_log_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng để không mất nhật ký. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_audit_log_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('blockchain.audit_log'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_audit_log_partitions(integer) IS
  'blockchain-service gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế của audit_log (T2.C2).';
REVOKE ALL ON FUNCTION ensure_audit_log_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_audit_log_partitions(integer) TO svc_blockchain;

CALL common.transfer_schema_ownership('blockchain');

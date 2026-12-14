-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V008__finance_registration.sql
--
-- Task T3.C1 (hợp đồng dòng tiền và tích hợp sau đợt 3a, gom "Cần sửa hợp đồng" của T3.1, T3.2).
-- Mọi mục dưới đây là ĐỀ XUẤT của tài liệu, không phải bản chốt; mã CC ở docs/12.
--
-- 1. Khoá cấu hình:
--    escrow_release_due_working_days = 2  BR-041 "thực hiện trong 2 ngày làm việc" (docs/01 mục 10.3):
--                                         hạn đề nghị Kho bạc giải ngân sau khi công chứng xong. Con số
--                                         có sẵn trong nghiệp vụ, không đặt mới.
--    fee_schedule_hdnd                    Mức phí của Hội đồng nhân dân thành phố (phí đăng ký biến động,
--                                         phí thẩm định hồ sơ; docs/01 mục 10.4). Mọi mức để null: CHƯA
--                                         CÓ số hiệu nghị quyết và mức phí (CC-51). transaction-service gặp
--                                         null thì không sinh fee_item tương ứng và báo thiếu cấu hình,
--                                         không tự đặt số (T3.2-FEE-SCHEDULE). Sửa phải có lãnh đạo duyệt.
-- 2. Bộ đếm mã nghiệp vụ toàn thành phố business_code_sequence(code_kind, code_year, last_value) cho
--    order_code dạng DN-<năm>-<6 chữ số> (docs/03 mục 2.2). last_value là số ĐÃ CẤP gần nhất; lấy số mới
--    bằng một câu trong cùng giao dịch tạo đơn nộp (rollback thì không nhảy số, như case_code_sequence):
--      INSERT INTO business_code_sequence (code_kind, code_year) VALUES ('payment_order', <năm>)
--      ON CONFLICT (code_kind, code_year)
--      DO UPDATE SET last_value = business_code_sequence.last_value + 1
--      RETURNING last_value;
--    Năm là năm theo giờ Việt Nam của thời điểm tạo đơn. Không chính sách
--    hàng (bộ đếm không chứa dữ liệu hồ sơ; cùng cách case_code_sequence), chỉ svc_transaction có quyền.
--    Dạng mã của đơn nộp tiền cọc và có giữ một bộ đếm chung hay không: CC-200.
-- 3. Căn cứ đóng tranh chấp tiền cọc (BR-045): loại căn cứ (thoả thuận hai bên có công chứng, hoặc bản
--    án, quyết định của toà), số và ngày văn bản, SHA-256 tệp văn bản, thời điểm đóng. Sàn chỉ GHI NHẬN
--    văn bản do bên khác lập (CLAUDE.md ràng buộc 5). Cách đưa tệp văn bản lên: CC-202.
--    chk_escrow_dispute_closed: đủ bốn cột căn cứ khi có dispute_closed_at.
-- 4. Gắn bên giao dịch với tài khoản công dân (docs/01 mục 3.6, docs/04 QT-C19; CC-204): hai cột
--    citizen_linked_at, citizen_link_method và chỉ mục tìm dòng chưa gắn theo national_id_hash.
-- Quyền: bảng mới cấp cho svc_transaction; cột mới thuộc bảng đã cấp. Chính sách hàng không đổi.
-- Phụ thuộc: transaction V001, V002.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- 1. Khoá cấu hình ------------------------------------------------------------------
INSERT INTO system_setting (key, value, value_type, group_code, name, description, unit,
                            min_value, max_value, requires_leader_approval, is_editable) VALUES
  ('escrow_release_due_working_days', '2', 'integer', 'sla',
   'Thời hạn đề nghị giải ngân tiền cọc',
   'Từ khi ký hợp đồng công chứng thành công đến khi gửi đề nghị giải ngân sang Kho bạc (BR-041)',
   'ngày làm việc', 1, 10, false, true),
  ('fee_schedule_hdnd',
   '{"resolution_no": null, "issued_date": null, "change_registration_fee_vnd": null, "appraisal_fee_vnd": null}',
   'object', 'admin_catalog',
   'Mức phí theo nghị quyết của Hội đồng nhân dân thành phố',
   'Phí đăng ký biến động đất đai và phí thẩm định hồ sơ. Chưa có số liệu: chờ CC-51; không tự đặt số',
   'đồng', NULL, NULL, true, true);

-- 2. Bộ đếm mã nghiệp vụ toàn thành phố --------------------------------------------
CREATE TABLE business_code_sequence (
  code_kind     text NOT NULL,
  code_year     integer NOT NULL,
  last_value    bigint NOT NULL DEFAULT 1,
  updated_at    timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (code_kind, code_year),
  CONSTRAINT chk_bcs_kind CHECK (code_kind IN ('payment_order')),
  CONSTRAINT chk_bcs_year CHECK (code_year BETWEEN 2025 AND 2999),
  CONSTRAINT chk_bcs_positive CHECK (last_value > 0)
);
COMMENT ON TABLE business_code_sequence IS
  'Bo dem ma nghiep vu toan thanh pho theo nam (order_code DN-<nam>-<6 chu so>, docs/03 muc 2.2). T3.C1, de xuat; CC-200.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON business_code_sequence
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

GRANT SELECT, INSERT, UPDATE ON business_code_sequence TO svc_transaction;

-- 3. Căn cứ đóng tranh chấp tiền cọc ---------------------------------------------
ALTER TABLE escrow_deposit
  ADD COLUMN dispute_closed_at                  timestamptz,
  ADD COLUMN dispute_resolution_kind            text,
  ADD COLUMN dispute_resolution_document_no     text,
  ADD COLUMN dispute_resolution_document_date   date,
  ADD COLUMN dispute_resolution_document_sha256 bytea;
ALTER TABLE escrow_deposit
  ADD CONSTRAINT chk_escrow_dispute_kind CHECK (dispute_resolution_kind IS NULL
    OR dispute_resolution_kind IN ('parties_agreement_notarized', 'court_judgment')),
  ADD CONSTRAINT chk_escrow_dispute_doc_sha CHECK (dispute_resolution_document_sha256 IS NULL
    OR octet_length(dispute_resolution_document_sha256) = 32),
  ADD CONSTRAINT chk_escrow_dispute_closed CHECK (dispute_closed_at IS NULL
    OR (dispute_resolution_kind IS NOT NULL
        AND dispute_resolution_document_no IS NOT NULL
        AND btrim(dispute_resolution_document_no) <> ''
        AND dispute_resolution_document_date IS NOT NULL
        AND dispute_resolution_document_sha256 IS NOT NULL
        AND resolution_basis IS NOT NULL));
COMMENT ON COLUMN escrow_deposit.dispute_resolution_kind IS
  'Căn cứ ra khỏi disputed (BR-045): parties_agreement_notarized hoặc court_judgment. Sàn chỉ ghi nhận, không phán quyết.';
COMMENT ON COLUMN escrow_deposit.dispute_resolution_document_sha256 IS
  'SHA-256 tệp văn bản thoả thuận hoặc bản án, 32 byte. Cách lưu tệp: CC-202.';

-- 4. Gắn bên giao dịch với tài khoản công dân ----------------------------------------
ALTER TABLE case_party
  ADD COLUMN citizen_linked_at    timestamptz,
  ADD COLUMN citizen_link_method  text;
ALTER TABLE case_party
  ADD CONSTRAINT chk_party_link_method CHECK (citizen_link_method IS NULL
    OR citizen_link_method IN ('creator', 'national_id_hash_match')),
  ADD CONSTRAINT chk_party_link_pair CHECK ((citizen_link_method IS NULL) = (citizen_linked_at IS NULL)),
  ADD CONSTRAINT chk_party_link_citizen CHECK (citizen_link_method IS NULL OR citizen_id IS NOT NULL);
COMMENT ON COLUMN case_party.citizen_link_method IS
  'Cách citizen_id được gắn: creator (người lập hồ sơ tự là bên này) hoặc national_id_hash_match (công dân đăng nhập VNeID có băm số định danh khớp, docs/04 QT-C19). Dòng gắn trước T3.C1 để rỗng. CC-204.';
CREATE INDEX idx_party_unlinked_hash ON case_party (national_id_hash)
  WHERE citizen_id IS NULL AND national_id_hash IS NOT NULL;

CALL common.transfer_schema_ownership('transaction');

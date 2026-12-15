-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V013__complaint_code_counter_seed.sql
--
-- Task T4.C3 (từ báo cáo T4.16). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Trước T4.16, transaction-service cấp complaint_code PA/KN/TC-yyyy-nnnnn bằng cách đọc số lớn nhất đã có trong
-- bảng complaint; từ T4.16 số thứ tự lấy từ business_code_sequence (code_kind = 'complaint', transaction V012,
-- docs/04 QT-K9). Bộ đếm chưa có dòng cho năm đã có văn bản thì lần cấp đầu trả 1 và trùng mã cũ (complaint_code
-- UNIQUE). Migration này đặt last_value của từng năm bằng số thứ tự lớn nhất đã cấp trong năm đó, lấy từ cả
-- complaint_code và receipt_no BN-yyyy-nnnnn (hai mã mang cùng số, docs/04 QT-K5). Năm đọc từ chính mã (cùng năm
-- service dùng khi cấp, giờ Asia/Ho_Chi_Minh).
-- Idempotent: chạy lại không lùi bộ đếm (GREATEST với giá trị đang có), không đụng năm chưa có văn bản.
-- Phụ thuộc: transaction V001, V008, V012.
-- =============================================================================

SET search_path TO transaction, common, public;

WITH issued AS (
  SELECT substring(complaint_code FROM '^(?:PA|KN|TC)-([0-9]{4})-[0-9]{5}$')::integer AS code_year,
         substring(complaint_code FROM '^(?:PA|KN|TC)-[0-9]{4}-([0-9]{5})$')::bigint  AS seq
    FROM complaint
  UNION ALL
  SELECT substring(receipt_no FROM '^BN-([0-9]{4})-[0-9]{5}$')::integer,
         substring(receipt_no FROM '^BN-[0-9]{4}-([0-9]{5})$')::bigint
    FROM complaint
   WHERE receipt_no IS NOT NULL
), per_year AS (
  SELECT code_year, max(seq) AS max_seq
    FROM issued
   WHERE code_year BETWEEN 2025 AND 2999
     AND seq > 0
   GROUP BY code_year
)
INSERT INTO business_code_sequence (code_kind, code_year, last_value)
SELECT 'complaint', code_year, max_seq FROM per_year
ON CONFLICT (code_kind, code_year)
DO UPDATE SET last_value = GREATEST(business_code_sequence.last_value, EXCLUDED.last_value)
 WHERE business_code_sequence.last_value < EXCLUDED.last_value;

CALL common.transfer_schema_ownership('transaction');

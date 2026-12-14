-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V006__case_code_sheet_group.sql
--
-- Task T2.C10, từ báo cáo V2 (ghi nhận G3, CẦN CHỐT T2.6-MAP-SHEET-FORMAT). ĐỀ XUẤT của tài liệu,
-- không phải bản chốt. Quy tắc ở docs/03 mục 2.2 ("Nhóm thứ 3 lấy từ số tờ bản đồ như thế nào") và
-- docs/04 QT-C4a.
--
-- case_code_sequence.map_sheet_no lưu NHÓM THỨ 3 ĐÃ CHUẨN HOÁ của mã hồ sơ (đúng 3 chữ số), không lưu
-- nguyên văn land_parcel.map_sheet_no của iLIS. Lý do: hai cách viết cùng một tờ ('25' và '025') cho cùng
-- nhóm '025' nhưng hai bộ đếm riêng nếu khoá theo nguyên văn, nên số thứ tự lặp lại và mã hồ sơ trùng
-- (UNIQUE case_code chặn, giao dịch tạo hồ sơ lỗi). land_parcel.map_sheet_no KHÔNG bị ràng buộc: đó là
-- dữ liệu của iLIS (ràng buộc 3), sàn không từ chối đồng bộ vì dạng số tờ.
--
-- NOT VALID: dòng bộ đếm đã ghi theo nguyên văn trước migration này (máy phát triển) có thể vi phạm.
-- Phụ thuộc: transaction V001.
-- =============================================================================

SET search_path TO transaction, common, public;

ALTER TABLE case_code_sequence ADD CONSTRAINT chk_case_seq_sheet_group CHECK (
  map_sheet_no ~ '^[0-9]{3}$') NOT VALID;
COMMENT ON COLUMN case_code_sequence.map_sheet_no IS
  'Nhom thu 3 da chuan hoa cua ma ho so (3 chu so, dem 0), khong phai nguyen van so to ban do cua iLIS (T2.C10).';

CALL common.transfer_schema_ownership('transaction');

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V005__case_current_certificate.sql
--
-- Task T3.C3 (hợp đồng sau đợt 3c, từ báo cáo T3.7). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- transaction_case.current_certificate_id: Giấy chứng nhận hiện có của thửa lúc lập hồ sơ (land_parcel.certificate.id,
-- status = issued). docs/04 QT-F15a đòi new_certificate_id của complete-registration "khác Giấy chứng nhận hiện có
-- lúc lập hồ sơ" (details issue same_as_current) nhưng trước migration này không lưu được giấy đó: đọc lại danh sách
-- certificates lúc hoàn tất thì giấy cũ có thể đã chuyển replaced, giấy mới đã issued, không biết giấy nào là cũ.
--
-- 1. Cột current_certificate_id uuid, null được. transaction-service ghi một lần khi tạo hồ sơ (POST /cases), lấy
--    từ LandParcelService.GetParcel (certificates status = issued). Thửa có nhiều giấy issued hoặc không có giấy issued:
--    để null (docs/04 QT-F15a). Tham chiếu land_parcel.certificate(id), không khoá ngoại (khác schema, như
--    new_certificate_id).
-- 2. chk_case_new_certificate_differs: new_certificate_id khác current_certificate_id khi cả hai có giá trị. Hồ sơ
--    lập trước migration này có current_certificate_id null: không bị kiểm (service cũng bỏ kiểm same_as_current).
-- 3. trg_case_current_certificate_immutable_upd: đã ghi thì không đổi, không xoá về null (giấy "hiện có lúc lập hồ
--    sơ" là sự kiện quá khứ). Chỉ trigger UPDATE: INSERT ghi tuỳ ý, DELETE không áp dụng.
-- Không backfill: chỉ dữ liệu máy phát triển, chưa có môi trường vận hành.
-- Quyền: cột mới của bảng đã cấp SELECT, INSERT, UPDATE cho svc_transaction (shared V002). Chính sách hàng không đổi.
-- Phụ thuộc: shared V001, V002.
-- =============================================================================

SET search_path TO shared, common, public;

ALTER TABLE transaction_case ADD COLUMN current_certificate_id uuid;  -- tham chiếu land_parcel.certificate(id), đồng bộ qua sự kiện, không khoá ngoại
COMMENT ON COLUMN transaction_case.current_certificate_id IS
  'Giấy chứng nhận hiện có (status issued) của thửa lúc lập hồ sơ; null khi thửa không có đúng một giấy issued hoặc hồ sơ lập trước T3.C3. Ghi một lần, không đổi. Kiểm same_as_current của QT-F15a. T3.C3, đề xuất.';

ALTER TABLE transaction_case
  ADD CONSTRAINT chk_case_new_certificate_differs CHECK (
    new_certificate_id IS NULL OR current_certificate_id IS NULL
    OR new_certificate_id <> current_certificate_id);

CREATE OR REPLACE FUNCTION check_case_current_certificate_immutable() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.current_certificate_id IS NOT NULL
     AND NEW.current_certificate_id IS DISTINCT FROM OLD.current_certificate_id THEN
    RAISE EXCEPTION
      'transaction_case: current_certificate_id da ghi luc lap ho so, khong doi duoc (ho so %)', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
COMMENT ON FUNCTION check_case_current_certificate_immutable() IS
  'current_certificate_id đã ghi thì không đổi, không xoá (T3.C3, đề xuất).';
CREATE TRIGGER trg_case_current_certificate_immutable_upd
  BEFORE UPDATE OF current_certificate_id ON transaction_case
  FOR EACH ROW EXECUTE FUNCTION check_case_current_certificate_immutable();

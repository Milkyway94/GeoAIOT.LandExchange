-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V014__parcel_open_case.sql
--
-- Task T4.C0 (mở Mốc 4, hợp đồng treo sau V3). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Nguồn của MyParcel.open_case ở GET /me/parcels, GET /me/parcels/{parcel_code}
-- (land-parcel-service, docs/04 QT-P7). land-parcel-service không đọc hồ sơ (docs/04 QT-R8) và
-- không gọi ngược transaction-service; nó giữ bản chiếu các hồ sơ đang mở của từng thửa, ghi khi
-- nhận gRPC LandParcelService.SetParcelCaseHold có case_id, case_code và case_ended (proto thêm
-- ở cùng task):
--   case_ended = false  -> thêm dòng (parcel_id, case_id) nếu chưa có (ON CONFLICT DO NOTHING);
--   case_ended = true   -> xoá dòng (parcel_id, case_id);
--   has_open_case = false -> xoá mọi dòng của thửa;
--   case_ended vắng     -> không đổi bảng này (lời gọi cũ, lời gọi sau restriction.released).
-- Chỉ có khoá và mã hồ sơ: không có trạng thái, bước, các bên hay dữ liệu cá nhân. Mã hồ sơ đã
-- hiện trong trade_status_reason của thửa, nên bảng không mở thêm thông tin nào cho công dân.
-- Xoá dòng ở đây là xoá bản chiếu, không phải xoá dữ liệu nghiệp vụ (hồ sơ vẫn ở transaction_case).
--
-- Không khoá ngoại tới shared.transaction_case: bảng đó thuộc transaction-service (ADR-001 hệ quả 1),
-- như cột treasury_reconciliation_id ở V013.
--
-- Quyền: svc_land_parcel S I D (không U: dòng chỉ thêm hoặc xoá). Chính sách hàng như certificate:
-- phiên cán bộ, phiên system theo phạm vi của shared.land_parcel; công dân đọc dòng của thửa mình
-- đang đứng tên.
-- Phụ thuộc: common V002, land_parcel V003, shared V001, V002.
-- =============================================================================

SET search_path TO land_parcel, common, public;

CREATE TABLE parcel_open_case (
  parcel_id   uuid        NOT NULL REFERENCES shared.land_parcel (id),
  case_id     uuid        NOT NULL,  -- shared.transaction_case.id, không khoá ngoại (khác chủ)
  case_code   text        NOT NULL,
  held_at     timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (parcel_id, case_id),
  CONSTRAINT chk_poc_case_code CHECK (length(btrim(case_code)) > 0 AND case_code = btrim(case_code))
);

COMMENT ON TABLE parcel_open_case IS
  'Bản chiếu hồ sơ đang mở của thửa, ghi qua SetParcelCaseHold (T4.C0, đề xuất). Nguồn MyParcel.open_case.';
COMMENT ON COLUMN parcel_open_case.case_id IS 'shared.transaction_case.id, không khoá ngoại.';
COMMENT ON COLUMN parcel_open_case.case_code IS 'transaction_case.case_code tại thời điểm mở hồ sơ.';
COMMENT ON COLUMN parcel_open_case.held_at IS 'Thời điểm land-parcel-service nhận lời gọi mở.';

CREATE INDEX idx_poc_parcel_held ON parcel_open_case (parcel_id, held_at DESC);

GRANT SELECT, INSERT, DELETE ON parcel_open_case TO svc_land_parcel;

ALTER TABLE parcel_open_case ENABLE ROW LEVEL SECURITY;
ALTER TABLE parcel_open_case FORCE ROW LEVEL SECURITY;

CREATE POLICY p_parcel_open_case_scope ON parcel_open_case
  USING (common.app_scope_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_open_case.parcel_id))
  WITH CHECK (common.app_scope_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_open_case.parcel_id));
CREATE POLICY p_parcel_open_case_citizen ON parcel_open_case FOR SELECT
  USING (EXISTS (SELECT 1 FROM parcel_owner o
                  WHERE o.parcel_id = parcel_open_case.parcel_id
                    AND o.citizen_id = common.app_citizen_id()
                    AND o.valid_to IS NULL));

CALL common.transfer_schema_ownership('land_parcel');

-- =============================================================================
-- CÔNG DÂN MẪU ĐĂNG NHẬP VNeID GIẢ LẬP CHO BẢN DEMO CÔ TÔ
--
-- DỮ LIỆU MẪU PHỤC VỤ TRÌNH DIỄN. Ba công dân dưới đây là nhân vật giả định (số định danh
-- giả 9991xxxxxxxx, không phải người thật), trùng danh sách của infra/mocks/vneid
-- (sub vneid-ct-0001..0003). Mỗi người được gán một số thửa đất Cô Tô chưa có chủ sử dụng
-- trong seed để luồng "Thửa đất của tôi" có dữ liệu khi đăng nhập bằng VNeID giả lập.
-- Không ghi đè chủ sử dụng hiện có; chạy lại an toàn (ON CONFLICT DO NOTHING).
-- Liên kết parcel_owner.citizen_id do land-parcel-service tự gắn khi công dân gọi API
-- (QT-P1a) nhờ national_id_hash khớp identity.citizen.national_id_hash.
-- =============================================================================
BEGIN;
SET LOCAL search_path = shared, land_parcel, identity, common, public;

WITH demo(parcel_code, full_name, personal_id, masked_id) AS (VALUES
  ('CT-195-1',   'Phạm Văn An',   '999100000001', '9991•••••001'),
  ('CT-195-10',  'Phạm Văn An',   '999100000001', '9991•••••001'),
  ('CT-195-11',  'Phạm Văn An',   '999100000001', '9991•••••001'),
  ('CT-195-102', 'Hoàng Thị Bình','999100000002', '9991•••••002'),
  ('CT-195-103', 'Hoàng Thị Bình','999100000002', '9991•••••002'),
  ('CT-195-104', 'Hoàng Thị Bình','999100000002', '9991•••••002'),
  ('CT-195-105', 'Vũ Quốc Cường', '999100000003', '9991•••••003'),
  ('CT-195-106', 'Vũ Quốc Cường', '999100000003', '9991•••••003'),
  ('CT-195-107', 'Vũ Quốc Cường', '999100000003', '9991•••••003')
)
INSERT INTO land_parcel.parcel_owner
  (id, parcel_id, owner_kind, full_name, national_id_masked, national_id_hash,
   is_primary, valid_from, match_status, synced_at)
SELECT md5('coto-vneid-owner:' || d.parcel_code)::uuid, p.id, 'citizen'::party_kind,
       d.full_name, d.masked_id,
       sha256(convert_to(d.personal_id || :'national_id_pepper', 'UTF8')),
       true, DATE '2025-07-01', 'matched', now()
  FROM demo d
  JOIN shared.land_parcel p ON p.parcel_code = d.parcel_code
 WHERE NOT EXISTS (
   SELECT 1 FROM land_parcel.parcel_owner o
    WHERE o.parcel_id = p.id AND o.valid_to IS NULL
 )
ON CONFLICT (id) DO NOTHING;

COMMIT;

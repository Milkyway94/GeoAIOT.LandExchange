-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V002__parcel.sql
--
-- Schema land_parcel, phần 2, sở hữu: land-parcel-service.
-- Bản sao đọc từ VNPT iLIS: hình học thửa, Giấy chứng nhận, chủ sử dụng, văn bản
-- ngăn chặn. Sàn không ghi về iLIS; khi lệch dữ liệu thì tạm khoá giao dịch thửa
-- đất (shared.land_parcel.trade_status = 'locked'), không tự ghi đè.
-- Phụ thuộc: common, shared (khoá ngoại tới shared.land_parcel).
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS land_parcel;
SET search_path TO land_parcel, common, public;

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 5.2 Hình học thửa đất. Tách bảng vì hình học nặng và được geo-tile đọc trên replica.
CREATE TABLE parcel_geometry (
  parcel_id           uuid PRIMARY KEY REFERENCES shared.land_parcel(id) ON DELETE CASCADE,
  geom                geometry(MultiPolygon, 4326) NOT NULL,
  geom_3405           geometry(MultiPolygon, 3405),
  centroid            geometry(Point, 4326),
  computed_area_m2    numeric(14,2),
  source_srid         integer,
  synced_at           timestamptz,
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  version             integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_parcel_geom_valid CHECK (ST_IsValid(geom))
);
COMMENT ON COLUMN parcel_geometry.geom_3405 IS 'Bản chiếu VN-2000 dùng để tính diện tích và khoảng cách.';
CREATE INDEX idx_parcel_geom ON parcel_geometry USING GIST (geom);
CREATE INDEX idx_parcel_centroid ON parcel_geometry USING GIST (centroid);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON parcel_geometry
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 5.3 Giấy chứng nhận quyền sử dụng đất
CREATE TABLE certificate (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parcel_id                 uuid NOT NULL REFERENCES shared.land_parcel(id),
  certificate_no            text NOT NULL,
  issued_date               date,
  issued_by                 text,
  status                    certificate_status NOT NULL DEFAULT 'issued',
  issued_address_text       text,
  issued_admin_unit_code    text REFERENCES admin_unit(code),
  area_m2                   numeric(14,2),
  term_type                 land_use_term_type,
  term_end_date             date,
  replaced_by_id            uuid REFERENCES certificate(id),
  ilis_certificate_id       text,
  synced_at                 timestamptz,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_certificate_no_parcel UNIQUE (certificate_no, parcel_id)
);
COMMENT ON COLUMN certificate.issued_address_text IS 'Địa chỉ đúng như ghi trên Giấy chứng nhận, giữ nguyên văn, không chuẩn hoá.';
CREATE INDEX idx_certificate_parcel ON certificate (parcel_id, status);
CREATE INDEX idx_certificate_no ON certificate (certificate_no);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON certificate
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 5.4 Chủ sử dụng thửa đất
CREATE TABLE parcel_owner (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parcel_id             uuid NOT NULL REFERENCES shared.land_parcel(id),
  certificate_id        uuid REFERENCES certificate(id),
  owner_kind            party_kind NOT NULL DEFAULT 'citizen',
  full_name             text NOT NULL,
  national_id_enc       bytea,
  national_id_hash      bytea,
  national_id_masked    text,
  tax_code_enc          bytea,
  citizen_id            uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  organization_id       uuid,  -- tham chiếu identity.organization(id), đồng bộ qua sự kiện, không khoá ngoại
  share_ratio           numeric(6,4),
  is_primary            boolean NOT NULL DEFAULT true,
  valid_from            date,
  valid_to              date,
  match_status          text NOT NULL DEFAULT 'matched',
  synced_at             timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_owner_match_status CHECK (match_status IN
    ('matched', 'name_mismatch', 'not_in_population_db')),
  CONSTRAINT chk_owner_share CHECK (share_ratio IS NULL OR (share_ratio > 0 AND share_ratio <= 1))
);
CREATE INDEX idx_owner_nid_current
  ON parcel_owner (national_id_hash) WHERE valid_to IS NULL;
CREATE INDEX idx_owner_citizen_current
  ON parcel_owner (citizen_id) WHERE valid_to IS NULL;
CREATE INDEX idx_owner_parcel ON parcel_owner (parcel_id, is_primary);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON parcel_owner
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 5.5 Văn bản ngăn chặn và hạn chế quyền.
-- Căn cứ xác định điều kiện 3 và 4 theo Điều 55. Nguồn Toà án nhân dân chưa
-- liên thông nên phải nhập tay kèm bản scan văn bản giấy.
-- Hết hiệu lực KHÔNG tự gỡ chặn: cán bộ phải xác nhận (released_by).
CREATE TABLE parcel_restriction (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parcel_id               uuid NOT NULL REFERENCES shared.land_parcel(id),
  document_no             text NOT NULL,
  restriction_type        restriction_type NOT NULL,
  issuing_authority       text NOT NULL,
  issued_date             date,
  effective_from          date NOT NULL,
  effective_to            date,
  effective_to_note       text,
  status                  restriction_status NOT NULL DEFAULT 'active',
  impact                  restriction_impact NOT NULL DEFAULT 'block_all',
  affected_area_m2        numeric(14,2),
  affects_condition       verification_condition_code[] NOT NULL DEFAULT '{}',
  source                  restriction_source NOT NULL,
  entered_by              uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  scanned_document_key    text,
  released_by             uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  released_at             timestamptz,
  release_note            text,
  last_checked_at         timestamptz,
  synced_at               timestamptz,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_restriction_doc_parcel UNIQUE (document_no, parcel_id),
  CONSTRAINT chk_restriction_effective CHECK (effective_to IS NULL OR effective_to >= effective_from),
  CONSTRAINT chk_restriction_manual_entry CHECK (
    source NOT IN ('court_manual', 'bank_manual', 'officer_manual')
    OR (entered_by IS NOT NULL AND scanned_document_key IS NOT NULL)),
  CONSTRAINT chk_restriction_released CHECK (
    status <> 'released' OR (released_by IS NOT NULL AND released_at IS NOT NULL)),
  CONSTRAINT chk_restriction_partial CHECK (
    impact <> 'partial_limit' OR affected_area_m2 IS NOT NULL)
);
CREATE INDEX idx_restriction_active
  ON parcel_restriction (parcel_id, status) WHERE status = 'active';
CREATE INDEX idx_restriction_expiring
  ON parcel_restriction (effective_to) WHERE status IN ('active', 'expiring');
CREATE INDEX idx_restriction_type_authority
  ON parcel_restriction (restriction_type, issuing_authority);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON parcel_restriction
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- -----------------------------------------------------------------------------
-- REPLICA IDENTITY FULL cho bảng nguồn CDC đẩy sang ClickHouse
-- -----------------------------------------------------------------------------

ALTER TABLE parcel_restriction   REPLICA IDENTITY FULL;

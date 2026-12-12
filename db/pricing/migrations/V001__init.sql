-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/pricing/migrations/V001__init.sql
--
-- Schema pricing, sở hữu: pricing-service.
-- Vùng giá trị, bảng giá đất, hệ số K. Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS pricing;
SET search_path TO pricing, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE land_price_position AS ENUM ('position_1', 'position_2', 'position_3', 'position_4');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.4 Vùng giá trị. Bảng giá hiện hành có 486 vùng.
CREATE TABLE land_price_zone (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  zone_code         text NOT NULL,
  name              text NOT NULL,
  admin_unit_code   text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  street_name       text,
  segment_desc      text,
  geom              geometry(MultiPolygon, 4326),
  price_period_id   uuid NOT NULL,
  is_active         boolean NOT NULL DEFAULT true,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_land_price_zone UNIQUE (zone_code, price_period_id)
);
COMMENT ON TABLE land_price_zone IS 'Vùng giá trị của bảng giá đất, dùng cho lớp bản đồ giá theo vùng.';
CREATE INDEX idx_lpz_admin_unit ON land_price_zone (admin_unit_code);
CREATE INDEX idx_lpz_geom ON land_price_zone USING GIST (geom);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON land_price_zone
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3.5 Bảng giá đất. Kỳ hiện hành áp dụng từ 01/01/2026.
-- Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường.
CREATE TABLE land_price_table (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  period_id         uuid NOT NULL,
  period_name       text NOT NULL,
  zone_id           uuid NOT NULL REFERENCES land_price_zone(id),
  land_type_code    text NOT NULL,  -- tham chiếu land_parcel.land_type(code), đồng bộ qua sự kiện, không khoá ngoại
  position_code     land_price_position NOT NULL,
  position_desc     text,
  price_per_m2      numeric(18,0) NOT NULL,
  valid_from        date NOT NULL,
  valid_to          date,
  legal_basis       text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_land_price_table UNIQUE (zone_id, land_type_code, position_code, valid_from),
  CONSTRAINT chk_land_price_positive CHECK (price_per_m2 > 0),
  CONSTRAINT chk_land_price_validity CHECK (valid_to IS NULL OR valid_to > valid_from)
);
COMMENT ON COLUMN land_price_table.price_per_m2 IS 'Giá bảng, đồng trên mét vuông.';
CREATE INDEX idx_lpt_lookup ON land_price_table (zone_id, land_type_code, valid_from DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON land_price_table
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3.6 Hệ số điều chỉnh giá đất. Hiện hành: đất ở tại đô thị 1,15; đất nông nghiệp 1,00.
CREATE TABLE k_coefficient (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  land_type_code    text NOT NULL,  -- tham chiếu land_parcel.land_type(code), đồng bộ qua sự kiện, không khoá ngoại
  admin_unit_code   text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  coefficient       numeric(6,4) NOT NULL,
  valid_from        date NOT NULL,
  valid_to          date,
  legal_basis       text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_k_positive CHECK (coefficient > 0),
  CONSTRAINT chk_k_validity CHECK (valid_to IS NULL OR valid_to > valid_from)
);
COMMENT ON COLUMN k_coefficient.admin_unit_code IS 'NULL nghĩa là áp dụng toàn thành phố.';
CREATE UNIQUE INDEX uq_k_coefficient
  ON k_coefficient (land_type_code, COALESCE(admin_unit_code, ''), valid_from);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON k_coefficient
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Hộp thư ra (transactional outbox) của pricing-service. Service ghi vào đây trong
-- cùng giao dịch cơ sở dữ liệu với hành động nghiệp vụ; một job của chính service đọc
-- và phát lên Kafka (sự kiện nghiệp vụ, kể cả sự kiện audit.entry_recorded mang bản ghi
-- kiểm toán cho blockchain-service, docs/13 mục 13.2). Cột khớp vỏ chung
-- contracts/events/common/envelope.v1.schema.json: id = event_id; actor_kind,
-- actor_id, actor_label = actor. aggregate_id là text (EV-06): uuid ghi ở dạng chuẩn
-- 36 ký tự, bản ghi gốc khoá text (integration_endpoint.code, system_setting.key) ghi
-- nguyên khoá. Không có cột, cờ hay trạng thái nào bỏ qua việc phát.
CREATE TABLE outbox_event (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  event_name        text NOT NULL,
  event_version     smallint NOT NULL DEFAULT 1,
  aggregate_type    text NOT NULL,
  aggregate_id      text NOT NULL,
  occurred_at       timestamptz NOT NULL,
  actor_kind        text NOT NULL,
  actor_id          uuid,
  actor_label       text NOT NULL,
  request_id        text,
  traceparent       text,  -- ngữ cảnh truy vết W3C của yêu cầu gốc (docs/10 mục 10.6); rỗng khi do tác vụ nền không có ngữ cảnh
  payload           jsonb NOT NULL,
  published_at      timestamptz,
  publish_attempts  smallint NOT NULL DEFAULT 0,
  last_error        text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_outbox_event_version CHECK (event_version >= 1),
  CONSTRAINT chk_outbox_traceparent CHECK (traceparent IS NULL OR traceparent ~ '^[0-9a-f]{2}-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}(-.*)?$'),
  CONSTRAINT chk_outbox_aggregate_id CHECK (btrim(aggregate_id) <> ''),
  CONSTRAINT chk_outbox_actor_kind CHECK (actor_kind IN ('officer', 'citizen', 'system', 'unknown')),
  CONSTRAINT chk_outbox_actor_id CHECK (actor_kind IN ('officer', 'citizen') OR actor_id IS NULL)
);
CREATE INDEX idx_outbox_unpublished ON outbox_event (created_at) WHERE published_at IS NULL;
CREATE INDEX idx_outbox_aggregate ON outbox_event (aggregate_type, aggregate_id);

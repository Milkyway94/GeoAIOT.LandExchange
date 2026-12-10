-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V001__init.sql
--
-- Schema blockchain, sở hữu: blockchain-service.
-- Lớp 1 của sổ cái (chuỗi băm nội bộ), lô ghi mốc, liên kết bản ghi với lô,
-- nhật ký kiểm toán bất biến. Không có cờ nào tắt được việc ghi mốc.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS blockchain;
SET search_path TO blockchain, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE audit_action_category AS ENUM (
  'auth', 'case_decision', 'data_edit', 'export',
  'config_change', 'permission_change', 'integration', 'data_access');
CREATE TYPE audit_result AS ENUM ('success', 'failure', 'needs_review');

CREATE TYPE anchor_mode AS ENUM ('batch', 'immediate');
CREATE TYPE anchor_status AS ENUM ('pending', 'submitted', 'confirmed', 'failed');

-- Sổ cái ghi mốc có ba lớp theo một lộ trình, không phải hai lớp (QĐ-7, xem
-- docs/09-bao-mat.md mục 9.6):
--   local_hash_chain  lớp 1, chuỗi băm nội bộ trong PostgreSQL (transaction_hash_chain),
--                     primary ở Phase 1 và Phase 2a, backup từ Phase 2b;
--   besu              lớp 2, mạng Hyperledger Besu riêng cấp tỉnh, 4 validator, IBFT 2.0,
--                     secondary ở Phase 2a, primary từ Phase 2b, archive từ Phase 3+;
--   ndachain          lớp 3, blockchain quốc gia, primary từ Phase 3+.
-- Mặc định là local_hash_chain vì đó là lớp primary của pha hiện tại.
CREATE TYPE anchor_network AS ENUM ('local_hash_chain', 'besu', 'ndachain');

-- Vai trò của một lớp trong một lô ghi mốc. Giai đoạn 2a ghi kép (dual-write):
-- cùng một anchor_group_id có một bản ghi primary và một bản ghi secondary.
CREATE TYPE anchor_role AS ENUM ('primary', 'secondary', 'archive');

-- Kết quả đối chiếu giữa lớp secondary và lớp primary của cùng một lô ghi mốc.
-- not_applicable dùng cho bản ghi primary và archive: không có gì để đối chiếu.
CREATE TYPE anchor_cross_check_status AS ENUM (
  'not_applicable', 'pending', 'matched', 'mismatched');

-- Loại bản ghi được ghi lên sổ cái. Danh sách đóng, đúng bằng danh sách hành vi
-- bắt buộc ghi mốc ở docs/09-bao-mat.md mục 9.6. Không có cấu hình nào tắt được
-- việc ghi mốc các loại này.
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 10.1a Chuỗi băm nội bộ — lớp 1 của sổ cái (QĐ-7, docs/09-bao-mat.md mục 9.6).
-- Đây là sổ cái primary của Phase 1 và Phase 2a, rồi thành backup từ Phase 2b.
-- Mỗi bản ghi chứa băm của bản ghi trước, nên sửa một bản ghi giữa chuỗi làm vỡ
-- toàn bộ phần chuỗi sau nó. Bảng bất biến: chỉ INSERT.
--
-- Bảo đảm chống sửa gồm bốn thứ, dùng đồng thời:
--   1. trigger trg_thc_immutable chặn UPDATE và DELETE;
--   2. trigger trg_thc_chain_link tự tính prev_chain_hash và chain_hash, ứng dụng
--      không đặt được hai giá trị này;
--   3. UNIQUE (prev_chain_hash) chặn chuỗi phân nhánh (hai bản ghi cùng nhận một
--      bản ghi trước);
--   4. WAL của PostgreSQL và tác vụ cron kiểm toàn vẹn định kỳ chạy lại toàn chuỗi.
-- Kết quả kiểm toàn vẹn của cron KHÔNG ghi lại vào bảng này (bảng bất biến), mà ghi
-- vào nhật ký giám sát.
CREATE TABLE transaction_hash_chain (
  id                       uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  seq                      bigint GENERATED ALWAYS AS IDENTITY,
  record_type              ledger_record_type NOT NULL,
  record_id                uuid NOT NULL,
  source_table             text NOT NULL,
  record_hash              bytea NOT NULL,
  prev_chain_hash          bytea NOT NULL,
  chain_hash               bytea NOT NULL,
  canonicalization_version smallint NOT NULL DEFAULT 1,
  decided_by_ref           text,
  occurred_at              timestamptz NOT NULL,
  pki_signature            bytea,
  pki_signature_info       jsonb,
  tsa_token                bytea,
  tsa_authority            text,
  tsa_timestamp            timestamptz,
  created_at               timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_thc_seq         UNIQUE (seq),
  CONSTRAINT uq_thc_chain_hash  UNIQUE (chain_hash),
  CONSTRAINT uq_thc_prev_hash   UNIQUE (prev_chain_hash),
  CONSTRAINT chk_thc_record_hash CHECK (octet_length(record_hash) = 32),
  CONSTRAINT chk_thc_prev_hash   CHECK (octet_length(prev_chain_hash) = 32),
  CONSTRAINT chk_thc_chain_hash  CHECK (octet_length(chain_hash) = 32),
  -- RFC 3161: có dấu thời gian thì phải biết tổ chức cấp và thời điểm trên dấu.
  CONSTRAINT chk_thc_tsa CHECK (
    tsa_token IS NULL
    OR (tsa_authority IS NOT NULL AND tsa_timestamp IS NOT NULL))
);
COMMENT ON TABLE transaction_hash_chain IS
  'Lớp 1 của sổ cái: chuỗi băm nội bộ trong PostgreSQL. Bất biến, chỉ INSERT.';
COMMENT ON COLUMN transaction_hash_chain.record_hash IS
  'sha256 của bản tuần tự hoá chuẩn của bản ghi nguồn. Là lá của cây Merkle khi gom lô.';
COMMENT ON COLUMN transaction_hash_chain.prev_chain_hash IS
  'chain_hash của bản ghi liền trước. Bản ghi đầu chuỗi dùng 32 byte 0x00.';
COMMENT ON COLUMN transaction_hash_chain.chain_hash IS
  'sha256(prev_chain_hash || record_hash || int8send(seq)). Trigger tính, ứng dụng không đặt.';
COMMENT ON COLUMN transaction_hash_chain.decided_by_ref IS
  'Mã người quyết định dạng không nhận dạng được từ bên ngoài: băm của officer.id kèm muối hệ thống.';

CREATE INDEX idx_thc_record    ON transaction_hash_chain (record_type, record_id);
CREATE INDEX idx_thc_occurred  ON transaction_hash_chain (occurred_at DESC);
CREATE INDEX idx_thc_seq_desc  ON transaction_hash_chain (seq DESC);

-- Tự nối chuỗi. Khoá khuyến nghị theo giao dịch để hai lần ghi đồng thời không cùng
-- nhận một bản ghi trước; UNIQUE (prev_chain_hash) là lớp chặn cuối cùng.
CREATE OR REPLACE FUNCTION enforce_hash_chain_link() RETURNS trigger
LANGUAGE plpgsql
SET search_path = blockchain, common, public
AS $$
DECLARE
  last_chain_hash bytea;
BEGIN
  PERFORM pg_advisory_xact_lock(761001);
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

CREATE TRIGGER trg_thc_chain_link
  BEFORE INSERT ON transaction_hash_chain
  FOR EACH ROW EXECUTE FUNCTION enforce_hash_chain_link();

CREATE TRIGGER trg_thc_immutable
  BEFORE UPDATE OR DELETE ON transaction_hash_chain
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 10.2 Ghi mốc lên sổ cái. Một bản ghi là một lô ghi mốc TRÊN MỘT LỚP.
-- Cùng một lô logic ghi lên nhiều lớp thì có nhiều bản ghi cùng anchor_group_id,
-- khác network, khác anchor_role. Đó là cách biểu diễn dual-write của Phase 2a:
-- local_hash_chain là primary, besu là secondary, đối chiếu bằng cross_check_status.
-- Cutover ở Phase 2b chỉ là đổi anchor_role và khoá cấu hình ledger_primary_network,
-- không phải sửa lược đồ.
-- Hành động nghiệp vụ không chờ anchor thành công.
CREATE TABLE blockchain_anchor (
  id                 uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  anchor_group_id    uuid NOT NULL DEFAULT gen_random_uuid(),
  anchor_mode        anchor_mode NOT NULL,
  network            anchor_network NOT NULL DEFAULT 'local_hash_chain',
  anchor_role        anchor_role NOT NULL DEFAULT 'primary',
  merkle_root        bytea NOT NULL,
  event_count        integer NOT NULL,
  window_from        timestamptz,
  window_to          timestamptz,
  chain_id           text,
  tx_hash            text,
  block_number       bigint,
  status             anchor_status NOT NULL DEFAULT 'pending',
  cross_check_status anchor_cross_check_status NOT NULL DEFAULT 'not_applicable',
  cross_checked_at   timestamptz,
  cross_check_note   text,
  submitted_at       timestamptz,
  confirmed_at       timestamptz,
  retry_count        smallint NOT NULL DEFAULT 0,
  last_error         text,
  created_at         timestamptz NOT NULL DEFAULT now(),
  updated_at         timestamptz NOT NULL DEFAULT now(),
  version            integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_anchor_event_count CHECK (event_count > 0),
  -- Chuỗi băm nội bộ không có số khối và không có chain ID: hai cột đó chỉ thuộc
  -- hai lớp EVM (besu, ndachain).
  CONSTRAINT chk_anchor_local_no_block CHECK (
    network <> 'local_hash_chain' OR (block_number IS NULL AND chain_id IS NULL)),
  -- Chỉ bản ghi secondary mới có gì để đối chiếu với lớp primary.
  CONSTRAINT chk_anchor_cross_check CHECK (
    anchor_role = 'secondary' OR cross_check_status = 'not_applicable'),
  CONSTRAINT chk_anchor_cross_checked_at CHECK (
    cross_check_status IN ('not_applicable', 'pending') OR cross_checked_at IS NOT NULL)
);
COMMENT ON TABLE blockchain_anchor IS
  'Một lô ghi mốc trên một lớp sổ cái. Ba lớp: local_hash_chain, besu, ndachain.';
COMMENT ON COLUMN blockchain_anchor.anchor_group_id IS
  'Mã lô logic. Các bản ghi của cùng một lô trên các lớp khác nhau dùng chung giá trị này.';
COMMENT ON COLUMN blockchain_anchor.anchor_role IS
  'Vai trò của lớp trong lô: primary là sổ cái đối chiếu của pha hiện tại.';
COMMENT ON COLUMN blockchain_anchor.chain_id IS
  'Chain ID của mạng EVM. Phase 3+ migrate Besu sang NDAChain chỉ đổi RPC endpoint và chain ID.';

-- Mã giao dịch chỉ duy nhất trong phạm vi một lớp, nên khoá duy nhất gồm cả network.
CREATE UNIQUE INDEX uq_anchor_tx_hash ON blockchain_anchor (network, tx_hash)
  WHERE tx_hash IS NOT NULL;
-- Một lô logic có nhiều nhất một bản ghi trên mỗi lớp.
CREATE UNIQUE INDEX uq_anchor_group_network ON blockchain_anchor (anchor_group_id, network);
-- Một lô logic có đúng một lớp primary. Đây là ràng buộc giữ cho "mã xác minh của
-- công dân" luôn giải được về một lớp duy nhất ở pha hiện tại.
CREATE UNIQUE INDEX uq_anchor_group_primary ON blockchain_anchor (anchor_group_id)
  WHERE anchor_role = 'primary';
CREATE INDEX idx_anchor_pending ON blockchain_anchor (status, created_at)
  WHERE status <> 'confirmed';
CREATE INDEX idx_anchor_cross_check ON blockchain_anchor (cross_check_status, created_at)
  WHERE cross_check_status IN ('pending', 'mismatched');
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON blockchain_anchor
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.2a Liên kết bản ghi nguồn với lô ghi mốc.
-- Cần một bảng riêng vì audit_log là bảng bất biến: trigger trg_audit_log_immutable
-- chặn UPDATE, nên hai cột audit_log.anchor_id và audit_log.merkle_proof chỉ đặt được
-- tại thời điểm INSERT. Ghi mốc là tác vụ bất đồng bộ sau commit, và dual-write cần
-- một bản ghi trỏ tới NHIỀU lô (một lô cho mỗi lớp), nên một cột vô hướng không đủ.
-- Bảng này là nguồn chuẩn để trả lời: bản ghi X đã ghi mốc ở lô nào, trên lớp nào.
-- Bảng bất biến: chỉ INSERT.
CREATE TABLE anchor_record_link (
  id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  anchor_id      uuid NOT NULL REFERENCES blockchain_anchor(id),
  record_type    ledger_record_type NOT NULL,
  record_id      uuid NOT NULL,
  record_hash    bytea NOT NULL,
  hash_chain_seq bigint REFERENCES transaction_hash_chain(seq),
  leaf_index     integer,
  merkle_proof   jsonb,
  created_at     timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_arl_anchor_record UNIQUE (anchor_id, record_type, record_id),
  CONSTRAINT chk_arl_record_hash CHECK (octet_length(record_hash) = 32),
  CONSTRAINT chk_arl_leaf_index CHECK (leaf_index IS NULL OR leaf_index >= 0)
);
COMMENT ON TABLE anchor_record_link IS
  'Bản ghi nguồn thuộc lô ghi mốc nào, trên lớp nào. Một bản ghi có một dòng cho mỗi lớp.';
COMMENT ON COLUMN anchor_record_link.hash_chain_seq IS
  'Vị trí trong chuỗi băm nội bộ, để đối chiếu được ba lớp với nhau.';

CREATE INDEX idx_arl_record ON anchor_record_link (record_type, record_id);
CREATE INDEX idx_arl_anchor ON anchor_record_link (anchor_id);

CREATE TRIGGER trg_arl_immutable
  BEFORE UPDATE OR DELETE ON anchor_record_link
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 10.1 Nhật ký kiểm toán. Bất biến, phân vùng theo tháng.
-- Một audit_log cho toàn hệ thống, chỉ blockchain-service ghi (quyết định 10/12/2026,
-- docs/13 mục 13.2). Service khác ghi bản ghi kiểm toán vào outbox_event của mình
-- trong cùng giao dịch với hành động nghiệp vụ, phát sự kiện audit.entry_recorded;
-- blockchain-service tiêu thụ, ghi dòng ở đây và, nếu sự kiện mang ledger_record
-- (loại bắt buộc ghi mốc), nối transaction_hash_chain trong cùng một giao dịch. Không cấp quyền ghi chéo schema. source_event_id khử trùng
-- khi nhận lại cùng sự kiện (QT-E1); rỗng với bản ghi blockchain-service tự ghi.
-- actor_officer_id và anchor_id không đặt khoá ngoài để bảng vẫn ghi được khi
-- tài khoản không tồn tại (đăng nhập thất bại) hoặc khi anchor chưa xong.
--
-- Lưu ý khi lập trình: bảng này bất biến, nên anchor_id và merkle_proof chỉ đặt
-- được tại thời điểm INSERT, tức chỉ dùng được với anchor_mode = 'immediate', khi
-- bản ghi blockchain_anchor đã tạo trước ở trạng thái pending. Với anchor_mode =
-- 'batch' hai cột này để rỗng và liên kết nằm ở anchor_record_link (mục 10.2a).
-- anchor_record_link là nguồn chuẩn cho câu hỏi "bản ghi này đã ghi mốc ở đâu",
-- vì chỉ nó biểu diễn được một bản ghi ghi lên nhiều lớp (dual-write Phase 2a).
CREATE TABLE audit_log (
  id                uuid NOT NULL DEFAULT gen_random_uuid(),
  occurred_at       timestamptz NOT NULL DEFAULT now(),
  category          audit_action_category NOT NULL,
  action_code       text NOT NULL,
  action_label      text NOT NULL,
  actor_kind        text NOT NULL,
  actor_officer_id  uuid,
  actor_citizen_id  uuid,
  actor_label       text NOT NULL,
  actor_role_code   text,
  target_type       text,
  target_id         uuid,
  target_label      text,
  result            audit_result NOT NULL DEFAULT 'success',
  admin_unit_code   text,
  client_ip         inet,
  user_agent        text,
  session_id        text,
  request_id        text,
  source_service    text NOT NULL DEFAULT 'blockchain-service',
  source_event_id   uuid,
  details           jsonb NOT NULL DEFAULT '{}'::jsonb,
  is_sensitive      boolean NOT NULL DEFAULT false,
  anchor_mode       anchor_mode NOT NULL DEFAULT 'batch',
  anchor_id         uuid,
  merkle_proof      jsonb,
  record_hash       bytea NOT NULL,
  PRIMARY KEY (id, occurred_at),
  CONSTRAINT chk_audit_actor_kind CHECK (actor_kind IN ('officer', 'citizen', 'system', 'unknown'))
) PARTITION BY RANGE (occurred_at);
COMMENT ON TABLE audit_log IS 'Nhật ký kiểm toán bất biến. Không có cấu hình tắt.';
COMMENT ON COLUMN audit_log.details IS 'Chi tiết sự kiện; dữ liệu cá nhân trong đây lưu dạng che một phần.';

CREATE TABLE audit_log_2026m12 PARTITION OF audit_log
  FOR VALUES FROM ('2026-12-01 00:00:00+07') TO ('2027-01-01 00:00:00+07');
CREATE TABLE audit_log_2027m01 PARTITION OF audit_log
  FOR VALUES FROM ('2027-01-01 00:00:00+07') TO ('2027-02-01 00:00:00+07');
CREATE TABLE audit_log_2027m02 PARTITION OF audit_log
  FOR VALUES FROM ('2027-02-01 00:00:00+07') TO ('2027-03-01 00:00:00+07');

CREATE INDEX idx_audit_occurred ON audit_log (occurred_at DESC);
CREATE INDEX idx_audit_officer ON audit_log (actor_officer_id, occurred_at DESC);
CREATE INDEX idx_audit_action ON audit_log (category, action_code, occurred_at DESC);
CREATE INDEX idx_audit_target ON audit_log (target_type, target_id, occurred_at DESC);
-- Hàng chờ ghi mốc của riêng nhánh immediate. Hàng chờ của nhánh batch lấy từ
-- transaction_hash_chain đối chiếu với anchor_record_link, không lấy từ chỉ mục này.
CREATE INDEX idx_audit_unanchored ON audit_log (occurred_at) WHERE anchor_id IS NULL;
CREATE INDEX idx_audit_details ON audit_log USING GIN (details);
-- Một sự kiện audit.entry_recorded sinh đúng một dòng, dù Kafka giao lại bao nhiêu lần.
-- occurred_at lấy từ vỏ sự kiện nên lần giao lại có cùng giá trị.
CREATE UNIQUE INDEX uq_audit_source_event ON audit_log (source_event_id, occurred_at);
CREATE TRIGGER trg_audit_log_immutable
  BEFORE UPDATE OR DELETE ON audit_log
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- Hộp thư ra (transactional outbox) của blockchain-service. Service ghi vào đây trong
-- cùng giao dịch cơ sở dữ liệu với hành động nghiệp vụ; một job của chính service đọc
-- và phát lên Kafka (audit.anchor_confirmed, audit.anchor_failed, security.alert_raised).
-- Bản ghi kiểm toán của chính blockchain-service ghi thẳng vào audit_log, không qua
-- đây. Cột khớp vỏ chung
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

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V003__cdc.sql
--
-- Quyền đọc và publication cho Debezium (CDC sang Kafka; task T1.C5). Căn cứ: docs/02
-- ADR-004 (theo bản chốt: Debezium đọc WAL → Kafka → Data Lake → ClickHouse); docs/05 mục
-- 5.15 (pgoutput, bốn quy tắc cdc_*); docs/03 mục 14.1–14.2 (bảng nguồn của ClickHouse).
--
-- PHẢI CHẠY BẰNG SIÊU NGƯỜI DÙNG, sau mọi tệp V<n>__access.sql (cần đủ bảng và chủ sở hữu
-- gddd_owner). Chạy lại không lỗi.
--
-- Danh sách bảng là ĐỀ XUẤT của tài liệu: đúng các bảng nguồn docs/03 mục 14.1–14.2 nêu tên,
-- trừ bảng có số định danh hoặc dữ liệu nhân thân nguyên bản (quy tắc cdc_no_pii_topics:
-- citizen, case_party, parcel_owner...) và mọi outbox_event (docs/05 mục 5.15: theo dõi
-- outbox bằng CDC là phát sự kiện hai lần). audit_log, blockchain_anchor chưa đưa vào (quy
-- tắc cdc_audit_read_only cho phép nhưng chưa có bảng ClickHouse nào đọc).
-- CẦN CHỐT: T1.C5-CDC-TABLES — danh sách bảng theo dõi bằng CDC. Người trả lời: kiến trúc
-- trưởng cùng người phụ trách bảo vệ dữ liệu cá nhân (docs/12 CC-125).
--
-- Thêm bảng: thêm vào CẢ câu GRANT lẫn câu publication dưới đây, trong một migration mới.
-- =============================================================================

SET search_path TO common, public;

GRANT USAGE ON SCHEMA land_parcel, shared, "transaction", identity TO gddd_cdc;

GRANT SELECT ON
  shared.land_parcel, shared.transaction_case,
  land_parcel.admin_unit, land_parcel.admin_unit_mapping, land_parcel.land_type,
  land_parcel.parcel_restriction,
  identity.registry_branch_coverage,
  "transaction".case_state_history, "transaction".verification_check,
  "transaction".case_risk_flag, "transaction".case_assignment, "transaction".listing,
  "transaction".fee_item, "transaction".payment_transaction,
  "transaction".escrow_deposit, "transaction".escrow_movement
  TO gddd_cdc;

-- Debezium cấu hình publication.name = gddd_cdc_publication và publication.autocreate.mode =
-- disabled: gddd_cdc không là chủ bảng nên không tự tạo được publication.
DO $$
DECLARE
  tables text := 'shared.land_parcel, shared.transaction_case, '
    'land_parcel.admin_unit, land_parcel.admin_unit_mapping, land_parcel.land_type, '
    'land_parcel.parcel_restriction, identity.registry_branch_coverage, '
    '"transaction".case_state_history, "transaction".verification_check, '
    '"transaction".case_risk_flag, "transaction".case_assignment, "transaction".listing, '
    '"transaction".fee_item, "transaction".payment_transaction, '
    '"transaction".escrow_deposit, "transaction".escrow_movement';
BEGIN
  IF EXISTS (SELECT 1 FROM pg_publication WHERE pubname = 'gddd_cdc_publication') THEN
    EXECUTE 'ALTER PUBLICATION gddd_cdc_publication SET TABLE ' || tables;
  ELSE
    -- wal_level = logical là cấu hình của cụm (docs/10); thiếu thì PostgreSQL chỉ cảnh báo.
    EXECUTE 'CREATE PUBLICATION gddd_cdc_publication FOR TABLE ' || tables;
  END IF;
END;
$$;
ALTER PUBLICATION gddd_cdc_publication OWNER TO gddd_owner;

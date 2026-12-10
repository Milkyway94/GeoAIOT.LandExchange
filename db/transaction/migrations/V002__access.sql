-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V002__access.sql
--
-- Quyền của svc_transaction trên schema transaction, chính sách hàng cho nội dung hồ sơ,
-- tin rao bán, tài chính, khiếu nại, view tin rao bán công khai (task T1.C1; ADR-001 hệ
-- quả 1; docs/06 mục 3.2 lớp 2, AC-004, mục 4; CLAUDE.md ràng buộc 6, 9, 10).
--
-- Bảng con của hồ sơ thừa hưởng phạm vi của shared.transaction_case qua EXISTS: câu con
-- chịu chính sách của transaction_case (cán bộ theo địa bàn, công dân theo hồ sơ của
-- mình), nên không phải lặp điều kiện địa bàn ở từng bảng.
-- Phụ thuộc: common V002, shared V001, V002, transaction V001.
-- =============================================================================

SET search_path TO "transaction", common, public;

GRANT USAGE ON SCHEMA "transaction" TO svc_transaction, gddd_integrity, gddd_public_read;

GRANT SELECT, INSERT, UPDATE ON
  reject_reason, case_code_sequence, case_party, case_mortgage_detail, case_lease_detail,
  case_inheritance_detail, supplement_request, case_assignment, verification_check,
  case_risk_flag, listing, listing_media, saved_listing, payment_order, fee_item,
  payment_transaction, escrow_deposit, treasury_reconciliation, complaint, complaint_response,
  system_setting, outbox_event
  TO svc_transaction;
-- Bảng bất biến (trigger forbid_update_delete) và nhật ký lượt xem: chỉ đọc và thêm.
GRANT SELECT, INSERT ON case_state_history, escrow_movement, system_setting_history, listing_view
  TO svc_transaction;
-- DELETE chỉ nơi nghiệp vụ cần: bỏ một bên khỏi hồ sơ nháp (trigger trg_heir_share_total_del
-- kiểm lại tổng phần nhận). Không cấp TRUNCATE ở đâu cả; system_setting không DELETE được.
GRANT DELETE ON case_party TO svc_transaction;

-- Hàm kiểm ràng buộc liên dòng chạy bằng quyền gddd_integrity (xem shared V002).
GRANT SELECT ON case_party, case_mortgage_detail, case_lease_detail, case_inheritance_detail
  TO gddd_integrity;
ALTER FUNCTION check_lease_within_parcel_term() SECURITY DEFINER;
ALTER FUNCTION check_lease_within_parcel_term() OWNER TO gddd_integrity;
ALTER FUNCTION check_heir_share_total() SECURITY DEFINER;
ALTER FUNCTION check_heir_share_total() OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION check_lease_within_parcel_term() FROM PUBLIC;
REVOKE ALL ON FUNCTION check_heir_share_total() FROM PUBLIC;

-- -----------------------------------------------------------------------------
-- Chính sách hàng
-- -----------------------------------------------------------------------------

DO $$
DECLARE
  t text;
BEGIN
  FOREACH t IN ARRAY ARRAY[
    'case_party', 'case_mortgage_detail', 'case_lease_detail', 'case_inheritance_detail',
    'supplement_request', 'case_state_history', 'case_assignment', 'verification_check',
    'case_risk_flag', 'listing', 'listing_media', 'saved_listing', 'payment_order', 'fee_item',
    'payment_transaction', 'escrow_deposit', 'escrow_movement', 'treasury_reconciliation',
    'complaint', 'complaint_response']
  LOOP
    EXECUTE format('ALTER TABLE "transaction".%I ENABLE ROW LEVEL SECURITY', t);
    EXECUTE format('ALTER TABLE "transaction".%I FORCE ROW LEVEL SECURITY', t);
  END LOOP;
END;
$$;

-- Nhóm 1: bảng con của hồ sơ, ai thấy hồ sơ thì thấy (cán bộ theo phạm vi, công dân của hồ sơ).
CREATE POLICY p_case_party_case ON case_party
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_party.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_party.case_id));
CREATE POLICY p_case_mortgage_detail_case ON case_mortgage_detail
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_mortgage_detail.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_mortgage_detail.case_id));
CREATE POLICY p_case_lease_detail_case ON case_lease_detail
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_lease_detail.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_lease_detail.case_id));
CREATE POLICY p_case_inheritance_detail_case ON case_inheritance_detail
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_inheritance_detail.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_inheritance_detail.case_id));
CREATE POLICY p_supplement_request_case ON supplement_request
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplement_request.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplement_request.case_id));
CREATE POLICY p_case_state_history_case ON case_state_history
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_state_history.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_state_history.case_id));
CREATE POLICY p_verification_check_case ON verification_check
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = verification_check.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = verification_check.case_id));
CREATE POLICY p_payment_order_case ON payment_order
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = payment_order.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = payment_order.case_id));
CREATE POLICY p_fee_item_case ON fee_item
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = fee_item.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = fee_item.case_id));
CREATE POLICY p_escrow_deposit_case ON escrow_deposit
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = escrow_deposit.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = escrow_deposit.case_id));
CREATE POLICY p_payment_transaction_order ON payment_transaction
  USING (EXISTS (SELECT 1 FROM payment_order o WHERE o.id = payment_transaction.payment_order_id))
  WITH CHECK (EXISTS (SELECT 1 FROM payment_order o WHERE o.id = payment_transaction.payment_order_id));
CREATE POLICY p_escrow_movement_deposit ON escrow_movement
  USING (EXISTS (SELECT 1 FROM escrow_deposit d WHERE d.id = escrow_movement.escrow_deposit_id))
  WITH CHECK (EXISTS (SELECT 1 FROM escrow_deposit d WHERE d.id = escrow_movement.escrow_deposit_id));

-- Nhóm 2: việc nội bộ của cơ quan, chỉ cán bộ được xem nội dung hồ sơ và tiến trình nền.
CREATE POLICY p_case_assignment_officer ON case_assignment
  USING (common.app_content_reader()
         AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_assignment.case_id))
  WITH CHECK (common.app_content_reader()
              AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_assignment.case_id));
CREATE POLICY p_case_risk_flag_officer ON case_risk_flag
  USING (common.app_content_reader()
         AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_risk_flag.case_id))
  WITH CHECK (common.app_content_reader()
              AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_risk_flag.case_id));
-- Đối soát Kho bạc: dòng gắn hồ sơ theo hồ sơ; dòng chưa gắn hồ sơ chỉ phạm vi toàn thành phố.
CREATE POLICY p_treasury_reconciliation_officer ON treasury_reconciliation
  USING (common.app_content_reader()
         AND ((case_id IS NULL AND common.app_is_city_wide())
              OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = treasury_reconciliation.case_id)))
  WITH CHECK (common.app_content_reader()
              AND ((case_id IS NULL AND common.app_is_city_wide())
                   OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = treasury_reconciliation.case_id)));

-- Nhóm 3: khiếu nại. Cán bộ: theo hồ sơ; khiếu nại không gắn hồ sơ chỉ phạm vi toàn thành
-- phố. Công dân: khiếu nại mình gửi.
CREATE POLICY p_complaint_officer ON complaint
  USING (common.app_content_reader()
         AND ((case_id IS NULL AND common.app_is_city_wide())
              OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = complaint.case_id)))
  WITH CHECK (common.app_content_reader()
              AND ((case_id IS NULL AND common.app_is_city_wide())
                   OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = complaint.case_id)));
CREATE POLICY p_complaint_citizen ON complaint
  USING (reporter_citizen_id = common.app_citizen_id())
  WITH CHECK (reporter_citizen_id = common.app_citizen_id());
CREATE POLICY p_complaint_response_complaint ON complaint_response
  USING (EXISTS (SELECT 1 FROM complaint k WHERE k.id = complaint_response.complaint_id))
  WITH CHECK (EXISTS (SELECT 1 FROM complaint k WHERE k.id = complaint_response.complaint_id));

-- Nhóm 4: tin rao bán. Ghi theo hồ sơ; đọc thêm tin đã công bố với mọi phiên có ngữ cảnh
-- (AC-004: danh sách tin công khai không áp phạm vi dữ liệu). Phiên không đặt
-- app.actor_kind vẫn không thấy gì.
CREATE POLICY p_listing_case ON listing
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = listing.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = listing.case_id));
CREATE POLICY p_listing_published ON listing FOR SELECT
  USING (status = 'published' AND deleted_at IS NULL AND common.app_actor_kind() IS NOT NULL);
CREATE POLICY p_listing_media_case ON listing_media
  USING (EXISTS (SELECT 1 FROM listing l JOIN shared.transaction_case c ON c.id = l.case_id
                  WHERE l.id = listing_media.listing_id))
  WITH CHECK (EXISTS (SELECT 1 FROM listing l JOIN shared.transaction_case c ON c.id = l.case_id
                       WHERE l.id = listing_media.listing_id));
CREATE POLICY p_listing_media_published ON listing_media FOR SELECT
  USING (deleted_at IS NULL AND EXISTS (SELECT 1 FROM listing l WHERE l.id = listing_media.listing_id));
CREATE POLICY p_saved_listing_citizen ON saved_listing
  USING (citizen_id = common.app_citizen_id())
  WITH CHECK (citizen_id = common.app_citizen_id());

-- -----------------------------------------------------------------------------
-- View tin rao bán công khai (AC-004): không có case_id, không có dữ liệu người đăng; số
-- điện thoại đã che chỉ hiện khi người đăng cho phép. Đề xuất tối thiểu,
-- CẦN CHỐT: T1.C1-PUBLIC-COLUMNS (cùng mã với shared.public_land_parcel).
-- -----------------------------------------------------------------------------
CREATE VIEW public_listing WITH (security_barrier = true) AS
  SELECT id, parcel_id, admin_unit_code, land_type_code, title, description, address_display,
         area_m2, price_vnd, price_per_m2, article55_passed_count, verified_by_agency, verified_at,
         CASE WHEN show_contact_phone THEN contact_phone_masked END AS contact_phone_masked,
         view_count, saved_count, published_at, expires_at
    FROM listing
   WHERE status = 'published' AND deleted_at IS NULL;
COMMENT ON VIEW public_listing IS 'Tin rao bán đã công bố, cột công khai; đọc dưới vai trò gddd_public_read.';
GRANT SELECT ON public_listing TO gddd_public_read;

CALL common.transfer_schema_ownership('transaction');

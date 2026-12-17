#!/usr/bin/env python3
"""Kiem tra tinh nhat quan ten bang / ten cot / ten enum giua bo tai lieu
va nguon chuan specs/schema.sql. Tu T1.C7 nhan them ten view (CREATE VIEW trong
schema.sql), ten vai tro CSDL (CREATE ROLE trong db/) va nguyen ten su kien trong
contracts/events/catalog.yaml la dinh danh hop le trong backtick."""
import re, os, sys

BASE = os.path.dirname(os.path.abspath(__file__))
SCHEMA = os.path.join(BASE, "specs/schema.sql")
FILES = ["docs/00-tong-quan.md","docs/01-nghiep-vu.md","docs/02-kien-truc.md",
         "docs/05-tich-hop.md","docs/06-phan-quyen.md","docs/07-man-hinh.md",
         "docs/08-design-system.md","docs/09-bao-mat.md","docs/10-phi-chuc-nang.md",
         "docs/11-ke-hoach.md","CLAUDE.md","README.md"]

src = open(SCHEMA).read()

# ---- 1. Trich danh sach chuan tu schema.sql ----
tables = set(re.findall(r"CREATE TABLE ([a-z_0-9]+)", src))
enums  = {}
for n, body in re.findall(r"CREATE TYPE\s+([a-z_0-9]+)\s+AS ENUM\s*\(([^)]*)\)", src, re.S|re.I):
    enums[n] = re.findall(r"'([^']+)'", body)
enum_names = set(enums)
enum_vals  = {v for vs in enums.values() for v in vs}

cols = set()
for part in src.split("CREATE TABLE ")[1:]:
    depth, started, body = 0, False, []
    for line in part.split("\n"):
        body.append(line); depth += line.count("(") - line.count(")")
        if "(" in line: started = True
        if started and depth <= 0: break
    for line in body:
        m = re.match(r"^\s*([a-z][a-z_0-9]*)\s+[A-Za-z]", line)
        if m and m.group(1).upper() not in (
            "CONSTRAINT","PRIMARY","FOREIGN","UNIQUE","CHECK","EXCLUDE","LIKE","PARTITION"):
            cols.add(m.group(1))
# Cot them bang ALTER TABLE ... ADD COLUMN [IF NOT EXISTS] ten (T2.C6): migration sau V001 them cot
# theo cach nay, ten cot do cung la ten chuan.
cols |= set(re.findall(r"ADD COLUMN\s+(?:IF NOT EXISTS\s+)?([a-z][a-z_0-9]*)\s", src))

# gia tri du lieu nap san trong schema (khoa system_setting, ma dau noi,
# ma vai tro, ma quyen, ma ly do tu choi, ma loai giay to) cung la ten chuan
seeded = set()
# Moi khoi INSERT ... VALUES: doc tu dong INSERT den khi can bang ngoac tro ve 0
for chunk in src.split("INSERT INTO ")[1:]:
    depth, started, body = 0, False, []
    for line in chunk.split("\n"):
        body.append(line)
        depth += line.count("(") - line.count(")")
        if "(" in line:
            started = True
        if started and depth <= 0 and line.rstrip().endswith(";"):
            break
    seeded |= set(re.findall(r"'([a-z][a-z_0-9.]*)'", "\n".join(body)))
# Gia tri trong rang buoc CHECK ... IN (...) va trong DEFAULT dang mang
for m in re.finditer(r"IN\s*\(([^)]*)\)", src):
    seeded |= set(re.findall(r"'([a-z][a-z_0-9.]*)'", m.group(1)))
for m in re.finditer(r"DEFAULT\s*'\{([a-z_0-9,]+)\}'", src):
    seeded |= set(m.group(1).split(","))

# View trong luoc do (T1.C7): CREATE [OR REPLACE] [MATERIALIZED] VIEW [IF NOT EXISTS] [schema.]ten
views = set(re.findall(
    r"CREATE\s+(?:OR\s+REPLACE\s+)?(?:MATERIALIZED\s+)?VIEW\s+(?:IF\s+NOT\s+EXISTS\s+)?"
    r"(?:[a-z_0-9]+\.)?([a-z_0-9]+)", src, re.I))

# Vai tro CSDL tao trong db/ (T1.C7): CREATE ROLE <ten> viet thang, va vong
# FOREACH x IN ARRAY ARRAY['a', ...] LOOP ... CREATE ROLE %I ... END LOOP
roles = set()
for d, _, fs in os.walk(os.path.join(BASE, "db")):
    for fn in fs:
        if not fn.endswith(".sql"):
            continue
        sql = open(os.path.join(d, fn), encoding="utf-8").read()
        roles |= set(re.findall(r"CREATE\s+ROLE\s+([a-z_][a-z_0-9]*)", sql))
        for arr, body in re.findall(
                r"FOREACH\s+\w+\s+IN\s+ARRAY\s+ARRAY\s*\[([^\]]*)\]\s*LOOP(.*?)END\s+LOOP",
                sql, re.S | re.I):
            if re.search(r"CREATE\s+ROLE\s+%I", body):
                roles |= set(re.findall(r"'([a-z_][a-z_0-9]*)'", arr))

# Ten su kien trong contracts/events/catalog.yaml (T1.C7): chi nhan nguyen ten
# <tien to>.<ten>, khong nhan rieng tung phan, de ten bia van bi bat.
CATALOG = os.path.join(BASE, "contracts/events/catalog.yaml")
events = set(re.findall(r'^\s*-\s*name:\s*"?([a-z_]+\.[a-z_]+)"?\s*$',
                        open(CATALOG, encoding="utf-8").read(), re.M))

CANON = tables | enum_names | enum_vals | cols | seeded | views | roles

print("=== DANH SACH CHUAN TU specs/schema.sql ===")
print("Bang (ke ca phan vung):", len(tables))
print("Enum:", len(enum_names), "| gia tri enum:", len(enum_vals))
print("Ten cot:", len(cols), "| gia tri nap san:", len(seeded))
print("View:", len(views), "| vai tro CSDL:", len(roles), "| ten su kien (catalog.yaml):", len(events))
print("Tong dinh danh chuan:", len(CANON))
print()

# ---- 2 + 3. Quet dinh danh snake_case trong backtick ----
SNAKE = re.compile(r"^[a-z][a-z0-9]*(?:_[a-z0-9]+)+$")

# Phan loai cac dinh danh hop le khong co trong schema
ALLOW = {
 # T5.4: quy tac dau noi Besu (ch05 muc 5.19), truong LedgerLayerStatus, ma thao tac va khoa details
 # cua nhom ledger.contract.* (ch09 muc 9.5)
 "besu_revert":"ma quy tac ch05 (T5.4)", "besu_validators_online":"ma quy tac ch05 (T5.4)",
 "validators_online":"truong LedgerLayerStatus cua GET /admin/ledger/status (OpenAPI blockchain-service)",
 "writer_add":"ma thao tac ledger.contract.writer_add (ch09 muc 9.5, T5.4)",
 "writer_remove":"ma thao tac ledger.contract.writer_remove (ch09 muc 9.5, T5.4)",
 "admin_transfer_start":"ma thao tac ledger.contract.admin_transfer_start (ch09 muc 9.5, T5.4)",
 "admin_transfer_accept":"ma thao tac ledger.contract.admin_transfer_accept (ch09 muc 9.5, T5.4)",
 "anchor_contract":"gia tri audit_log.target_type cua nhom ledger.contract.* (ch09 muc 9.5, T5.4)",
 "contract_address":"khoa details cua nhom ledger.contract.* (ch09 muc 9.5, T5.4)",
 "caller_address":"khoa details cua nhom ledger.contract.* (ch09 muc 9.5, T5.C1)",
 "subject_address":"khoa details cua nhom ledger.contract.* (ch09 muc 9.5, T5.C1)",
 "event_args":"khoa details cua nhom ledger.contract.* (ch09 muc 9.5, T5.C1)",
 "current_admin":"tham so su kien AnchorRegistry, khoa details.event_args (ch09 muc 9.5, T5.C1)",
 "pending_admin":"tham so su kien AnchorRegistry, khoa details.event_args (ch09 muc 9.5, T5.C1)",
 "previous_admin":"tham so su kien AnchorRegistry, khoa details.event_args (ch09 muc 9.5, T5.C1)",
 "new_admin":"tham so su kien AnchorRegistry, khoa details.event_args (ch09 muc 9.5, T5.C1)",
 "submitter_address":"khoa details cua canh bao ledger_unknown_anchor (ch09 muc 9.5, T5.C1)",
 "event_id":"truong vo su kien (contracts/events/common/envelope.v1.schema.json), khong phai cot",
 "ledger_unknown_anchor":"ma canh bao (ch09 muc 9.5, T5.C1)",
 "log_index":"khoa details, chi so log su kien tren chuoi (ch09 muc 9.5, T5.4)",
 # T2.C8: truong dau noi Kho bac phia san (de xuat theo gia lap infra/mocks/treasury, cho CC-15)
 "previous_certificates":"truong cua gia lap infra/mocks/ilis, khong phai cot (ch05 muc 5.2, T4.C1)", "replaced_by_certificate_no":"truong IlisCertificate (.proto) va payload ilis.parcel_snapshot_synced, khong phai cot (ch05 muc 5.2, T4.C1)",
 "draft_create":"hau to ma thao tac audit template.draft_create (ch09 muc 9.5, T4.C1)", "draft_update":"hau to ma thao tac audit template.draft_update (ch09 muc 9.5, T4.C1)",
 "owner_ref_masked":"truong payload su kien ilis.parcel_snapshot_synced (contracts/events), khong phai cot; mau che o ch09 muc 9.4 (T4.C0)", "account_masked":"truong dau noi Kho bac (ch05 muc 5.5, cho CC-15)", "account_no":"truong dau noi Kho bac (ch05 muc 5.5, cho CC-15)",
 "beneficiary_ref":"truong dau noi Kho bac (ch05 muc 5.5, cho CC-15)", "client_ref":"truong dau noi Kho bac (ch05 muc 5.5, cho CC-15)",
 "expected_amount_vnd":"truong dau noi Kho bac (ch05 muc 5.5, cho CC-15)", "request_ref":"truong dau noi Kho bac (ch05 muc 5.5, cho CC-15)",
 "value_date":"truong dau noi Kho bac (ch05 muc 5.5, cho CC-15)",
 # T2.C3
 "certificate_pem":"truong phan hoi dau noi CA (ch05 muc 5.16)", "chain_pem":"truong phan hoi dau noi CA (ch05 muc 5.16)",
 "hash_algorithm":"truong phan hoi dau noi CA (ch05 muc 5.16)", "key_id":"truong phan hoi dau noi CA (ch05 muc 5.16)",
 "handling_agency":"truong API CitizenCaseDetail", "target_version":"khoa doi tuong ky (ch09 muc 9.4a)",
 "alert_code":"truong su kien security.alert_raised", "client_ip_hash":"truong su kien security.alert_raised",
 "verification_code_scanning":"ma canh bao (ch09 muc 9.5)", "second_factor_reset":"ma canh bao, ma thao tac (ch09 muc 9.5)",
 "password_reset":"ma thao tac user.password_reset", "revoke_all":"ma thao tac session.revoke_all",
 "signature_invalid":"ma thao tac webhook.signature_invalid",
 "ledger_record_id":"cot audit_log them bang ALTER TABLE o blockchain V003",
 # tham so duong dan cua specs/openapi.yaml
 "sup_id":"tham so API", "doc_id":"tham so API", "draft_id":"tham so API",
 "flag_id":"tham so API", "verification_code":"tham so API",
 # ma quyen trong ma tran phan quyen cua chuong 06
 "read_own":"ma quyen", "read_any":"ma quyen", "read_public":"ma quyen",
 "revoke_own":"ma quyen", "revoke_any":"ma quyen", "request_supplement":"ma quyen",
 "bulk_assign":"ma quyen", "internal_note":"ma quyen", "manual_match":"ma quyen",
 "release_order":"ma quyen", "refund_order":"ma quyen", "periodic_report":"ma quyen",
 "data_quality":"ma quyen", "business_rule":"ma quyen", "erase_request":"ma quyen",
 "land_price":"ma quyen / nhom cau hinh", "access_mode":"ma quyen",
 "verbose_enable":"ma quyen", "legal_hold":"co giu lai theo phap ly",
 "security_alert":"doan giua cua ma thao tac audit.security_alert.read, .acknowledge (docs/09 muc 9.5, T2.C5)",
 # phan loai loi o tang adapter (chuong 05 muc 5.9)
 "data_conflict":"nhom loi adapter", "rate_limit":"nhom loi adapter",
 "error_class":"nhom loi adapter",
 # ma bien phap giam thieu (chuong 05 muc 5.12)
 "recheck_before_notary":"ma bien phap", "recheck_before_registration":"ma bien phap",
 "manual_entry_two_person":"ma bien phap", "court_source_flag":"ma bien phap",
 "court_freshness_warning":"ma bien phap", "notary_disclaimer":"ma bien phap",
 "periodic_court_request":"ma bien phap",
 "cdc_no_pii_topics":"ma quy tac ch05", "cdc_audit_read_only":"ma quy tac ch05", "cdc_slot_monitoring":"ma quy tac ch05",
 "cdc_not_a_source":"ma quy tac ch05", "besu_hash_only":"ma quy tac ch05", "besu_async":"ma quy tac ch05",
 "besu_finality_depth":"ma quy tac ch05", "besu_retry":"ma quy tac ch05", "besu_consensus_alarm":"ma quy tac ch05",
 "besu_no_disable":"ma quy tac ch05",
 # ten job / worker / su kien / cau hinh ky thuat
 "case_supplement_expiry":"ten job", "restriction_applied":"ten job",
 "anchor_immediate":"ten danh sach cau hinh", "state_changed":"ten su kien", "entry_recorded":"ten su kien",
 "snake_case":"quy uoc dat ten", "import":"quy tac lint",
 "gen_random_uuid":"ham PostgreSQL", "pgp_sym_encrypt":"ham pgcrypto",
 "pg_tileserv":"thanh phan ha tang",
 # tham so duong dan / truy van API (thuoc chuong 04 va specs/openapi.yaml)
 "case_code":"tham so API", "listing_code":"tham so API", "consent_code":"tham so API",
 "doc_code":"tham so API", "procedure_code":"tham so API", "connector_code":"tham so API",
 "export_id":"tham so API", "payment_id":"tham so API", "document_id":"tham so API",
 "user_id":"tham so API", "group_by":"tham so API", "legacy_province":"tham so API",
 "map_sheet":"tham so API", "land_use_type":"tham so API", "for_feedback":"tham so API",
 "anchor_ref":"tham so API", "payment_request_id":"truong JSON ben ngoai",
 "client_id":"truong OAuth2", "client_secret":"truong OAuth2",
 "external_id":"cot dinh danh ngoai theo AC-063", "source_updated_at":"yeu cau thiet ke adapter",
 # thuc the phia iLIS (chuong 05 muc 5.2)
 "land_user":"thuc the phia iLIS",
 # bang chua co trong luoc do chuan - da danh dau [CAN CHOT] o chuong 02
 "data_subject_request":"bang chua co trong schema (da [CAN CHOT])",
 "data_subject_request_action":"bang chua co trong schema (da [CAN CHOT])",
 "personal_data_field_catalog":"bang chua co trong schema (da [CAN CHOT])",
 "news_article":"bang chua co trong schema (da [CAN CHOT])",
 "news_article_version":"bang chua co trong schema (da [CAN CHOT])",
 "content_publication_log":"bang chua co trong schema (da [CAN CHOT])",
 "document_template":"bang chua co trong schema (da [CAN CHOT])",
 "retention_policy":"bang chua co trong schema (da [CAN CHOT])",
 "integration_call_log":"bang chua co trong schema (da [CAN CHOT])",
 # ten cot co y noi la KHONG co
 "province_id":"co tinh noi la khong co cot nay", "tenant_id":"co tinh noi la khong co cot nay",
 "thua_dat":"vi du phan vi du trong CLAUDE.md",
 # gia tri loai ban ghi ghi moc (chuong 09 muc 9.6)
 "record_type":"truong khai niem khi ghi moc", "record_id":"truong khai niem khi ghi moc",
 "decided_by_ref":"truong khai niem khi ghi moc", "decided_at":"truong khai niem khi ghi moc",
 "prev_anchor_hash":"truong khai niem khi ghi moc",
 "canonicalization_version":"truong khai niem khi ghi moc",
 "case_approval":"gia tri record_type", "case_rejection":"gia tri record_type",
 "legal_data_change":"gia tri record_type", "restriction_add":"gia tri record_type",
 "sync_error_resolution":"gia tri record_type",
 "signature_verified_at":"khoa trong case_document.signature_info",
 "signature_valid":"khoa trong case_document.signature_info",
 "certificate_serial":"khoa trong case_document.signature_info",
 "certificate_not_after":"khoa trong case_document.signature_info",
 "tsa_time":"khoa trong case_document.signature_info",
 # ten bang / cot khac
 "admin_unit_provisional":"co danh dau tam thoi o tang ung dung",
 "connector_unavailable":"ma ly do tra cuu thu cong",
 "filed_after_deadline":"truong suy ra cua Complaint (contracts/openapi, QT-K2, T4.C2), khong phai cot", "return_url":"truong than POST /payment-orders/{id}/transactions (contracts/openapi, QT-F28, T4.C2), khong phai cot", "code_verifier":"tham so PKCE cua OAuth 2.0 (RFC 7636), giu o identity-service theo state, khong phai cot",
 "transaction_lock":"da sua; con lai la ten khai niem",
 "officer_ip_allowlist":"khoa system_setting",
 "block_submit_when_article55_failed":"khoa system_setting",
 "two_level_approval_vnd":"khoa system_setting",
 "price_underreport_pct":"khoa system_setting",
 "change_registration_fee_vnd":"khoa con cua system_setting.fee_schedule_hdnd (transaction V008, V009), khong phai cot",
 "mortgage_registration_fee_vnd":"khoa con cua system_setting.fee_schedule_hdnd (transaction V009, T3.C2), khong phai cot",
 "integration_verbose_logging_enabled":"ma canh bao (ch09 muc 9.5, T3.C2)",
 "integration_verbose_logging_disabled":"ma canh bao (ch09 muc 9.5, T3.C2)",
 "webhook_signature_invalid":"ma canh bao (ch09 muc 9.5, T3.C2), cung la result_code QT-IL10",
 "complete_registration":"phan sau cua ma thao tac case.complete_registration (ch09 muc 9.4a, T3.C2)",
 "dispute_close":"phan sau cua ma thao tac escrow.dispute_close (ch09 muc 9.4a, T3.C2)",
 "movement_record":"phan sau cua ma thao tac escrow.movement_record (ch09 muc 9.4a, T3.C2)",
 "decedent_national_id":"truong than POST /cases (ch04 QT-C2a, T3.C2), khong luu, khong phai cot",
 "is_me":"truong API CaseParty (ch04 QT-ID6b, T3.C2), suy luc doc, khong phai cot",
 "manual_review":"gia tri sai cua gia lap T3.1, nhac de sua sang manual_check (ch05 muc 5.7a, T3.C2)",
 "appraisal_fee_vnd":"khoa con cua system_setting.fee_schedule_hdnd (transaction V008), khong phai cot",
 "case_code_sequence":"bang trong schema",
 "scope_actions":"cot trong schema",
 "transaction_type":"nhac lai ten cu da bo, co tinh de trong bang Thuat ngu chuong 00",
 # ma vai tro khong nam trong bang role (bang role chi co 4 vai tro can bo)
 "organization_rep":"ma vai tro ngoai bang role - xem bao cao",
 "service_account":"ma vai tro ngoai bang role - xem bao cao",
 "statistics_officer":"vai tro thu nam dang cho chot (doc 03 muc 5.4)",
 "withdraw_case":"gia tri scope_actions de xuat, da danh dau [CAN CHOT]",
 # T2.C11: ky tu xa va gan chung thu (de xuat mac dinh CC-169, CC-176, CC-189), G8
 "signer_ref":"truong dau noi CA sign-requests (ch05 muc 5.16, de xuat theo gia lap infra/mocks/ca)",
 "expires_in_seconds":"truong dau noi CA sign-requests (ch05 muc 5.16, de xuat theo gia lap infra/mocks/ca)",
 "poll_after_seconds":"truong API SigningRequest (ch04 muc 3.6a), khong phai cot",
 "signer_binding":"truong evidence cua DocumentService.VerifySignature (ch04 QT-SIG6), khong phai cot",
 "permission_codes":"truong proto OfficerRole.permission_codes (identity AccessService), khong phai cot",
 "chk_thc_tsa":"ten rang buoc CHECK cua transaction_hash_chain (db/blockchain V001)",
 # T2.C12: ma ly do ky so, dau noi CA, redirect_uri cong dan (V2 lan 3 L6, G-SEC1)
 "declined_by_signer":"ma status_reason cua signing_request (ch04 QT-SR10), gia tri text, khong phai enum",
 "provider_rejected":"ma status_reason cua signing_request (ch04 QT-SR10), gia tri text, khong phai enum",
 "provider_mismatch":"ma status_reason cua signing_request (ch04 QT-SR10), gia tri text, khong phai enum",
 "expired_unconfirmed":"ma status_reason cua signing_request (ch04 QT-SR10), gia tri text, khong phai enum",
 "cancelled_by_relying_party":"ma status_reason cua signing_request (ch04 QT-SR10), gia tri text, khong phai enum",
 "signer_mismatch":"ma failure_reason cua VerifySignature (ch04 muc 3.6), khong phai cot",
 "signer_identity_unverifiable":"ma failure_reason cua VerifySignature (ch04 muc 3.6, T2.C12), khong phai cot",
 "when_present":"gia tri tham so Signatures:CitizenCertificateIdentity (ch04 QT-SIG6), khong phai enum",
 "platform_name":"bien mau thong bao do notification-service dien tu cau hinh (docs/10 muc 10.8.5, T4.C4), khong phai cot",
 "platform_short_name":"bien mau thong bao (docs/10 muc 10.8.5, T4.C4), khong phai cot",
 "registry_office_name":"bien mau thong bao (docs/10 muc 10.8.5, T4.C4), khong phai cot",
 "support_hotline":"bien mau thong bao (docs/10 muc 10.8.5, T4.C4), khong phai cot",
 "go_package_prefix":"khoa cau hinh buf.gen.go.yaml (contracts/proto, T0.5-GO-MODULE), khong phai cot",
 "serial_number":"truong phan hoi dau noi CA GET /ca/v1/signers (ch05 muc 5.16)",
 "not_before":"truong phan hoi dau noi CA GET /ca/v1/signers (ch05 muc 5.16)",
 "not_after":"truong phan hoi dau noi CA GET /ca/v1/signers (ch05 muc 5.16)",
 "anchor_service":"ten tep proto anchor_service.proto (contracts/proto)",
 "redirect_uri":"tham so OAuth cua GET /auth/vneid/authorize-url (ch04 QT-VR1), khong phai cot",
 "quay_lai":"tham so truy van cua route /dang-nhap (ch07), khong phai cot",
 "tax_code":"truong than PATCH /cases/{id} cho ben to chuc (openapi CasePatchRequest), khong phai cot",
 # T2.C13: ingress cung nguon cua web (T2.23), gia lap CA GET /ca/v1/signers, kiem bo sung thu nam (V2 lan 4)
 "allow_credential":"tham so plugin cors cua APISIX (infra/gateway, ch02 muc 2.1), khong phai cot",
 "web_csp":"tham so plugin gddd-edge (infra/gateway, ch02 muc 2.1), khong phai cot",
 "citizen_no_national_id":"ten kich ban gia lap infra/mocks/ca (ch05 muc 5.16), khong phai enum",
 "sign_no_account":"ten kich ban gia lap infra/mocks/ca (ch05 muc 5.16), khong phai enum",
 "sign_timeout":"ten kich ban gia lap infra/mocks/ca (ch05 muc 5.16), khong phai enum",
 "signing_down":"ten kich ban gia lap infra/mocks/ca (ch05 muc 5.16), khong phai enum",
 "signer_not_found":"ma loi cua gia lap infra/mocks/ca GET /ca/v1/signers (ch05 muc 5.16), khong phai enum",
 "passed_count":"truong API GET /admin/cases/{id}/verification (ch04 QT-V55-1), khong phai cot",
 "supplementary_checks":"truong API kiem bo sung thu nam (ch04 QT-V55-2), khong phai cot",
 "supplementary_check_results":"truong than POST /admin/cases/{id}/approve (ch04 QT-V55-2, QT-V55-6), khong phai cot",
}

total_bad = 0
for f in FILES:
    unknown = {}
    for i, line in enumerate(open(os.path.join(BASE, f)).read().split("\n"), 1):
        for m in re.findall(r"`([^`\n]+)`", line):
            for tok in re.split(r"[^A-Za-z0-9_.]+", m):
                if tok in events:
                    continue
                for piece in tok.split("."):
                    if SNAKE.match(piece) and piece not in CANON:
                        unknown.setdefault(piece, []).append(i)
    bad = {k: v for k, v in unknown.items() if k not in ALLOW}
    ok  = {k: v for k, v in unknown.items() if k in ALLOW}
    total_bad += len(bad)
    print("=" * 72)
    print(f, "| CAN SUA:", len(bad), "| hop le:", len(ok))
    for k in sorted(bad):
        print("   [CAN SUA]", k, "dong", bad[k][:6])
    for k in sorted(ok):
        print("   [hop le ]", k, "-", ALLOW[k])
print()
print("=" * 72)
print("TONG SO DINH DANH CON LECH:", total_bad)
sys.exit(1 if total_bad else 0)

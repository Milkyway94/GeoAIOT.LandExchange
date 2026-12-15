// DỮ LIỆU GIẢ LẬP cho cổng quản trị (task T2.9) — không phải số liệu thật của TP Cần Thơ.
// Mã hồ sơ, mã thửa, mã đơn vị mang tiền tố GL-; tên người là "giả lập". Kiểu lấy từ client sinh từ
// contracts/openapi (lược đồ đủ từ task T2.C3).
import type { components as Bc } from "@/api/generated/blockchain-service";
import type { components as Id } from "@/api/generated/identity-service";
import type { components as Lp } from "@/api/generated/land-parcel-service";
import type { components as Tx } from "@/api/generated/transaction-service";
import { NINH_KIEU, TAN_AN, VI_THANH, HUNG_PHU } from "./fixtures-public";
import type { MockOfficerRole } from "./scenario";

type OfficerCaseSummary = Tx["schemas"]["OfficerCaseSummary"];
type OfficerCaseDetail = Tx["schemas"]["OfficerCaseDetail"];
type VerificationDetail = Tx["schemas"]["VerificationDetail"];
type VerificationQueueItem = Tx["schemas"]["VerificationQueueItem"];
type ParcelRestriction = Lp["schemas"]["ParcelRestriction"];
type AdminParcel = Lp["schemas"]["AdminParcel"];
type AdminParcelDetail = Lp["schemas"]["AdminParcelDetail"];
type AuditLogEntry = Bc["schemas"]["AuditLogEntry"];
type LedgerStatus = Bc["schemas"]["LedgerStatus"];
type RejectReason = Tx["schemas"]["RejectReason"];
type WorkloadReport = Tx["schemas"]["WorkloadReport"];
type AssignableOfficer = Tx["schemas"]["AssignableOfficer"];
type RestrictionListMeta = Lp["schemas"]["RestrictionListMeta"];
type SecurityAlert = Bc["schemas"]["SecurityAlert"];
type OfficerSelf = Id["schemas"]["OfficerSelf"];
type RoleSummary = Id["schemas"]["RoleSummary"];
type AccessReview = Id["schemas"]["AccessReview"];
type RegistryBranch = Id["schemas"]["RegistryBranch"];

/** Mã quyền theo vai trò, chép từ bảng role_permission nạp sẵn (db/identity/migrations/V001__init.sql). */
export const ROLE_PERMISSIONS: Readonly<Record<MockOfficerRole, readonly string[]>> = {
  // Đủ bộ từ T4.7 theo role_permission của identity V001 cộng V005 (T3.C1); mã quyền phía công dân (privacy.data.*,
  // account.*) bỏ qua vì cổng quản trị không dùng.
  receiving_officer: [
    "case.list", "case.read", "case.intake", "case.reject", "case.request_supplement", "case.internal_note",
    "case.document.download", "case.print", "parcel.read", "listing.read_public", "report.read", "export.small", "export.large",
    "audit.read_own", "complaint.handle", "admin_unit_mapping.read", "data_quality.read", "session.read_own", "session.revoke_own",
    "periodic_report.read", "template.read", "news.read_public",
  ],
  verification_officer: [
    "case.list", "case.read", "case.verify.claim", "case.eligibility.decide", "case.approve", "case.reject",
    "case.request_supplement", "case.reassign", "case.internal_note", "case.suspend", "case.document.download",
    "case.print", "parcel.read", "parcel.legal.update", "parcel.admin_unit.resolve", "parcel.sync.trigger",
    "parcel.sync.resolve", "restriction.create", "restriction.release", "listing.read_public", "listing.delist",
    "escrow.read", "escrow.release_order", "escrow.refund_order", "escrow.manual_match", "treasury.reconcile.read",
    "report.read", "export.small", "export.large", "audit.read_own", "complaint.handle", "admin_unit_mapping.read",
    "admin_unit_mapping.update", "template.read", "session.read_own", "session.revoke_own", "privacy.request.handle",
    "retention.read", "data_quality.read", "data_quality.resolve", "news.read_public", "periodic_report.read",
    "periodic_report.prepare",
    // identity V005 (T3.C1, đề xuất).
    "case.register", "escrow.dispute.record",
  ],
  unit_leader: [
    "case.list", "case.read", "case.intake", "case.verify.claim", "case.eligibility.decide", "case.approve",
    "case.approve.dual", "case.reject", "case.request_supplement", "case.reassign", "case.bulk_assign",
    "case.internal_note", "case.suspend", "case.document.download", "case.print", "parcel.read", "parcel.legal.update",
    "parcel.admin_unit.resolve", "parcel.sync.trigger", "parcel.sync.resolve", "restriction.create",
    "restriction.release", "listing.read_public", "listing.delist", "escrow.read", "escrow.release_order",
    "escrow.refund_order", "escrow.manual_match", "treasury.reconcile.run", "treasury.reconcile.read", "report.read",
    "export.small", "export.large", "export.approve", "audit.read", "audit.export", "audit.read_own",
    "security.alert.read", "user.list", "complaint.handle", "complaint.view_protected", "admin_unit_mapping.read",
    "admin_unit_mapping.update", "integration.log.read", "integration.log.verbose_enable", "integration.log.export",
    "template.read", "template.publish", "session.read_own", "session.revoke_own", "session.read_any",
    "session.revoke_any", "privacy.request.list", "privacy.request.handle", "privacy.request.refuse", "retention.read",
    "retention.destroy.confirm", "data_quality.read", "data_quality.resolve", "news.read_public", "news.draft",
    "news.publish", "periodic_report.read", "periodic_report.prepare", "periodic_report.finalize",
    // identity V005 (T3.C1, đề xuất).
    "case.register", "escrow.dispute.record", "integration.read",
  ],
  // Quản trị hệ thống không có quyền nào với nội dung hồ sơ nghiệp vụ (CLAUDE.md ràng buộc 9).
  system_admin: [
    "parcel.sync.trigger", "listing.read_public", "treasury.reconcile.run", "audit.read", "audit.export", "audit.read_own",
    "security.alert.read", "user.list", "user.manage", "user.scope.assign", "user.review.open", "config.business_rule",
    "config.automation", "config.admin_unit", "config.land_price", "config.template", "config.integration",
    "admin_unit_mapping.read", "admin_unit_mapping.import", "integration.log.read", "integration.log.verbose_enable",
    "integration.log.export", "template.read", "template.draft", "session.read_own", "session.revoke_own",
    "session.read_any", "session.revoke_any", "retention.read", "retention.policy.update", "data_quality.read",
    "data_quality.threshold.update", "news.read_public", "news.draft", "periodic_report.read",
    "periodic_report.schedule.update", "integration.read",
  ],
};

const OFFICER = { id: "2d8b6e3a-0000-4000-8000-000000000001", full_name: "Cán bộ giả lập", unit_name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" };
const OFFICER_2 = { id: "2d8b6e3a-0000-4000-8000-000000000002", full_name: "Cán bộ giả lập số 2", unit_name: OFFICER.unit_name };
const OFFICER_3 = { id: "2d8b6e3a-0000-4000-8000-000000000003", full_name: "Cán bộ giả lập số 3", unit_name: "UBND phường giả lập" };

const id = (n: number) => `7c1a0000-0000-4000-8000-${String(n).padStart(12, "0")}`;

export const MOCK_ADMIN_CASES: readonly OfficerCaseSummary[] = [
  {
    id: id(1), case_code: "GL-HS-2026-0001", case_type: "transfer", state: "verifying", step_no: 3,
    parcel: { parcel_code: "148-GL-2026", area_m2: 312.4, admin_unit: TAN_AN },
    declared_price_vnd: 2_100_000_000, price_deviation_pct: -18.5,
    risk_flags: [{ id: id(901), flag_code: "low_price", severity: "warning", status: "open" }],
    assigned_officer: OFFICER, submitted_at: "2026-12-01T09:12:00+07:00", current_step_due_at: "2026-12-05T17:00:00+07:00",
    sla_breached: true, sla_breach_days: 3, version: 4,
  },
  {
    id: id(2), case_code: "GL-HS-2026-0002", case_type: "transfer", state: "verifying", step_no: 3,
    parcel: { parcel_code: "091-GL-2026", area_m2: 845, admin_unit: NINH_KIEU },
    declared_price_vnd: 6_400_000_000, price_deviation_pct: 4.2, risk_flags: [],
    assigned_officer: OFFICER, submitted_at: "2026-12-06T10:30:00+07:00", current_step_due_at: "2026-12-16T17:00:00+07:00",
    sla_breached: false, version: 2,
  },
  {
    id: id(3), case_code: "GL-HS-2026-0003", case_type: "gift", state: "awaiting_supplement", step_no: 2,
    parcel: { parcel_code: "203-GL-2026", area_m2: 520.8, admin_unit: HUNG_PHU },
    declared_price_vnd: null, price_deviation_pct: null, risk_flags: [],
    assigned_officer: OFFICER_2, submitted_at: "2026-12-03T08:00:00+07:00", current_step_due_at: null, sla_breached: false, version: 3,
  },
  {
    id: id(4), case_code: "GL-HS-2026-0004", case_type: "mortgage", state: "received", step_no: 2,
    parcel: { parcel_code: "335-GL-2026", area_m2: 1204.2, admin_unit: VI_THANH },
    declared_price_vnd: 1_500_000_000, price_deviation_pct: null, risk_flags: [],
    submitted_at: "2026-12-12T15:20:00+07:00", current_step_due_at: "2026-12-14T17:00:00+07:00", sla_breached: false, version: 1,
  },
  {
    id: id(5), case_code: "GL-HS-2026-0005", case_type: "transfer", state: "completed", step_no: 8,
    parcel: { parcel_code: "067-GL-2026", area_m2: 2840, admin_unit: VI_THANH },
    declared_price_vnd: 3_200_000_000, price_deviation_pct: 1.1, risk_flags: [],
    assigned_officer: OFFICER_2, submitted_at: "2026-11-02T08:45:00+07:00", current_step_due_at: null, sla_breached: false, version: 9,
  },
  {
    // Hồ sơ vừa nộp, chờ cán bộ tiếp nhận (A-03 nút "Tiếp nhận hồ sơ", docs/07 A-03, CC-195).
    id: id(6), case_code: "GL-HS-2026-0006", case_type: "transfer", state: "submitted", step_no: 2,
    parcel: { parcel_code: "412-GL-2026", area_m2: 186.5, admin_unit: TAN_AN },
    declared_price_vnd: 1_850_000_000, price_deviation_pct: 2.4, risk_flags: [],
    submitted_at: "2026-12-13T08:40:00+07:00", current_step_due_at: "2026-12-14T17:00:00+07:00", sla_breached: false, version: 1,
  },
  {
    // Đã công chứng, chờ bắt đầu đăng ký biến động (bước 7, QT-F14; T3.3b).
    id: id(7), case_code: "GL-HS-2026-0007", case_type: "transfer", state: "contract_signing", step_no: 6,
    parcel: { parcel_code: "518-GL-2026", area_m2: 240, admin_unit: NINH_KIEU },
    declared_price_vnd: 2_400_000_000, price_deviation_pct: 3.1, risk_flags: [],
    assigned_officer: OFFICER, submitted_at: "2026-11-10T09:00:00+07:00", current_step_due_at: "2026-12-20T17:00:00+07:00", sla_breached: false, version: 7,
  },
  {
    // Đang đăng ký biến động, các khoản thu đã nộp; cho thuê không cấp Giấy chứng nhận mới (QT-F15; T3.3b).
    id: id(8), case_code: "GL-HS-2026-0008", case_type: "lease", state: "registering", step_no: 7,
    parcel: { parcel_code: "602-GL-2026", area_m2: 1_150, admin_unit: HUNG_PHU },
    declared_price_vnd: 900_000_000, price_deviation_pct: null, risk_flags: [],
    assigned_officer: OFFICER, submitted_at: "2026-11-05T10:15:00+07:00", current_step_due_at: "2026-12-22T17:00:00+07:00", sla_breached: false, version: 9,
  },
  {
    // Thế chấp đang đăng ký biện pháp bảo đảm: hoàn tất phải nhập số đăng ký thế chấp (QT-F15, T3.C2).
    id: id(9), case_code: "GL-HS-2026-0009", case_type: "mortgage", state: "registering", step_no: 7,
    parcel: { parcel_code: "711-GL-2026", area_m2: 420, admin_unit: TAN_AN },
    declared_price_vnd: null, price_deviation_pct: null, risk_flags: [],
    assigned_officer: OFFICER, submitted_at: "2026-11-20T09:30:00+07:00", current_step_due_at: "2026-12-24T17:00:00+07:00", sla_breached: false, version: 6,
  },
];

export const MOCK_CASE_FACETS = {
  by_state: { submitted: 1, verifying: 2, awaiting_supplement: 1, received: 1, completed: 1, contract_signing: 1, registering: 2 },
  sla_breached: 1,
  awaiting_supplement: 1,
  suspended: 0,
  has_risk_flag: 1,
  unassigned: 2,
};

const PASS = (code: "has_certificate" | "no_dispute" | "no_seizure" | "within_term", clause: string, source: Tx["schemas"]["VerificationDataSource"], ref: string) => ({
  condition_code: code, legal_clause: clause, result: "pass" as const, data_source: source, source_reference: ref,
  checked_by: OFFICER, checked_at: "2026-12-12T09:00:00+07:00", is_preliminary: false,
});

export function mockVerification(caseId: string): VerificationDetail {
  const first = caseId === id(1);
  return {
    case_code: first ? "GL-HS-2026-0001" : "GL-HS-2026-0002",
    passed_count: first ? 3 : 4,
    total_count: 4,
    is_preliminary: false,
    checked_at: "2026-12-12T09:00:00+07:00",
    conditions: [
      PASS("has_certificate", "Khoản 1 Điều 55", "ilis", "GCN GL-CS 000148"),
      first
        ? { condition_code: "no_dispute", legal_clause: "Khoản 2 Điều 55", result: "manual_check", data_source: "ward_committee", source_reference: null, evidence_note: "Chờ xác nhận của UBND phường giả lập", checked_at: "2026-12-12T09:00:00+07:00", is_preliminary: false }
        : PASS("no_dispute", "Khoản 2 Điều 55", "ward_committee", "Xác nhận giả lập số 12"),
      PASS("no_seizure", "Khoản 3 Điều 55", "enforcement_agency", "Tra cứu giả lập THADS"),
      PASS("within_term", "Khoản 4 Điều 55", "ilis", "Sử dụng lâu dài"),
    ],
    supplementary_checks: [
      { check_code: "no_right_restriction", legal_clause: "Luật Đất đai 2024 — kiểm bổ sung, không thuộc Điều 55", result: first ? "pending" : "pass", data_source: "ilis", source_reference: first ? null : "Không có đăng ký thế chấp", checked_at: "2026-12-12T09:00:00+07:00" },
    ],
    active_restrictions: [],
    restrictions_last_checked_at: "2026-12-12T09:00:00+07:00",
    ilis_read_at: "2026-12-12T09:00:00+07:00",
  };
}

export function mockCaseDetail(summary: OfficerCaseSummary): OfficerCaseDetail {
  const legacy = summary.id === id(1);
  const completed = summary.state === "completed";
  const twoIssued = summary.id === id(8);
  return {
    ...summary,
    parcel_detail: {
      id: id(500 + Number(summary.id?.slice(-2))),
      parcel_code: summary.parcel?.parcel_code ?? "",
      map_sheet_no: "42",
      parcel_no: "148",
      address_text: `Thửa giả lập, ${summary.parcel?.admin_unit?.name ?? ""}`,
      admin_unit: summary.parcel?.admin_unit,
      land_type: { code: "ODT", name: "Đất ở tại đô thị" },
      area_m2: summary.parcel?.area_m2 ?? 0,
      term_type: "indefinite",
      certificate: { certificate_no: "GL-CS 000148", issued_date: "2019-05-14", status: "issued" },
      trade_status: "in_case",
      sync_status: "matched",
      synced_at: "2026-12-12T06:00:00+07:00",
      reference_price: { price_per_m2: 8_200_000, k_coefficient: 1.15, total_vnd: 2_946_000_000, price_period_name: "Bảng giá đất giả lập" },
      address_resolution_status: legacy ? "needs_manual" : "confirmed",
      legacy_address_text: legacy ? "Phường giả lập cũ (trước 01/7/2025)" : null,
      admin_unit_candidates: legacy ? [{ admin_unit: TAN_AN }, { admin_unit: NINH_KIEU }] : [],
      case_history: [],
      // T4.C0 (V3 G-17): mọi Giấy chứng nhận của thửa. Hồ sơ GL-HS-2026-0008 giả lập thửa có hai giấy issued và
      // current_certificate_id null để A-03 hiện cảnh báo nhiều Giấy chứng nhận (QT-F15a).
      // Kiểu sinh `Certificate & Record<string, never>` không dựng được (Cần sửa hợp đồng, báo cáo T4.7).
      certificates: (twoIssued
        ? [
            { id: MOCK_CURRENT_CERTIFICATE_ID, certificate_no: "GL-CS 000148", issued_date: "2019-05-14", status: "issued" },
            { id: id(1303), certificate_no: "GL-CS 000149", issued_date: "2021-03-02", status: "issued" },
          ]
        : [{ id: MOCK_CURRENT_CERTIFICATE_ID, certificate_no: "GL-CS 000148", issued_date: "2019-05-14", status: "issued" }]) as never,
    },
    current_certificate_id: twoIssued ? null : MOCK_CURRENT_CERTIFICATE_ID,
    parties: [
      { id: id(601), role: "transferor", party_kind: "citizen", full_name: "Công dân giả lập A", national_id_masked: "0920******12", residence_admin_unit: TAN_AN, phone_masked: "09******21", vneid_verified: true, owner_match_status: "matched" },
      { id: id(602), role: "transferee", party_kind: "citizen", full_name: "Công dân giả lập B", national_id_masked: "0921******45", residence_admin_unit: NINH_KIEU, phone_masked: "09******88", vneid_verified: true },
    ],
    documents: [
      { id: id(701), document_type: { code: "notarized_contract", name: "Hợp đồng đã công chứng" }, file_name: "hop-dong-gia-lap.pdf", version_no: 1, size_bytes: 482_000, signature_status: "valid", review_status: "accepted" },
      { id: id(702), document_type: { code: "certificate_scan", name: "Giấy chứng nhận quyền sử dụng đất (bản scan)" }, file_name: "gcn-gia-lap.pdf", version_no: 2, size_bytes: 1_310_000, signature_status: "not_applicable", review_status: "pending" },
    ],
    active_restrictions: [],
    fees: {
      items: summary.id === id(8) ? REGISTERING_FEES : summary.id === id(9) ? MORTGAGE_REG_FEES : completed ? COMPLETED_FEES : [],
      tax_notice: completed ? { tax_notice_no: "GL-TB-0005", determined_at: "2026-11-12T09:00:00+07:00", determined_by: "tax_office" } : null,
      totals: {},
    },
    ...(completed ? { escrow: COMPLETED_ESCROW } : {}),
    history: [
      { id: id(801), to_state: "submitted", action_code: "case.submit", actor_kind: "citizen", actor_label: "Công dân giả lập A", occurred_at: summary.submitted_at ?? undefined },
      ...(summary.state === "submitted"
        ? []
        : [{ id: id(802), from_state: "submitted" as const, to_state: "received" as const, action_code: "case.receive", actor_kind: "officer" as const, actor_label: "Cán bộ giả lập", occurred_at: "2026-12-02T08:30:00+07:00" }]),
    ],
    assignment: { officer: summary.assigned_officer, officer_open_case_count: 12, officer_breached_case_count: 1 },
    requires_two_level_approval: summary.id === id(2),
    blockchain_anchor: completed
      ? { id: id(951), network: "besu", anchor_role: "primary", status: "confirmed", tx_hash: "0x5f3a9c1e7b2d4a6f8e0c1b3d5f7a9c2e4b6d8f0a1c3e5b7d9f2a4c6e8b0d2f41", block_number: 182_044, event_count: 37, confirmed_at: "2026-11-20T14:00:00+07:00" }
      : { id: id(952), network: "besu", anchor_role: "primary", status: "pending", tx_hash: null, block_number: null },
    // Hồ sơ đã hoàn tất: không còn bước đang chạy nên không có định mức và số ngày của bước (hợp đồng không cho null nên bỏ
    // trường); A-03 hiện "—". Ca máy chủ trả null (V3 L2) có test đơn vị riêng ở t315.
    sla: completed
      ? { paused_seconds: 0, total_elapsed_days: 0 }
      : { step_limit_working_days: 3, elapsed_working_days: summary.sla_breached ? 6 : 1, total_elapsed_days: 12 },
  };
}

/** Khoản thu của hồ sơ đang đăng ký biến động: đã nộp hoặc được miễn, hoàn tất được (QT-F15). Số tiền giả lập. */
const REGISTERING_FEES = [
  { id: id(1201), fee_type: "change_registration_fee" as const, name: "Phí đăng ký biến động", amount_vnd: 350_000, payer_role: "transferee" as const, status: "paid" as const, paid_at: "2026-12-10T09:00:00+07:00", receipt_no: "GL-BL-0081" },
  { id: id(1202), fee_type: "appraisal_fee" as const, name: "Phí thẩm định hồ sơ", amount_vnd: 500_000, payer_role: "transferor" as const, status: "waived" as const },
];

/** Khoản thu của hồ sơ chuyển nhượng đã hoàn tất: đã nộp đủ, một khoản được miễn 0 đồng theo thông báo. Số tiền giả lập. */
const COMPLETED_FEES = [
  { id: id(1221), fee_type: "personal_income_tax" as const, name: "Thuế thu nhập cá nhân", rate_desc: "2%", amount_vnd: 20_000_000, payer_role: "transferor" as const, status: "paid" as const, paid_at: "2026-11-14T10:00:00+07:00", receipt_no: "GL-BL-0101" },
  { id: id(1222), fee_type: "registration_fee" as const, name: "Lệ phí trước bạ", rate_desc: "0,5%", amount_vnd: 5_000_000, payer_role: "transferee" as const, status: "paid" as const, paid_at: "2026-11-14T10:05:00+07:00", receipt_no: "GL-BL-0102" },
  { id: id(1223), fee_type: "appraisal_fee" as const, name: "Phí thẩm định hồ sơ", rate_desc: null, amount_vnd: 0, payer_role: "transferor" as const, status: "waived" as const },
];

/** Tiền đặt cọc của hồ sơ đã hoàn tất: đã giải ngân. Số tiền, số tài khoản giả lập. */
const COMPLETED_ESCROW = {
  id: id(1231), case_id: id(5), case_code: "GL-HS-2026-0005", depositor_name: "Công dân giả lập B", amount_vnd: 100_000_000,
  treasury_account_masked: "•••• 0001", status: "released" as const, deposited_at: "2026-10-20T09:00:00+07:00",
  hold_until: "2026-11-19T23:59:59+07:00", released_at: "2026-11-20T14:00:00+07:00", movements: [], version: 3,
};

/** Khoản thu của hồ sơ thế chấp đang đăng ký (BR-090: phí đăng ký thế chấp, bên thế chấp nộp). Số tiền giả lập. */
const MORTGAGE_REG_FEES = [
  { id: id(1211), fee_type: "mortgage_registration_fee" as const, name: "Phí đăng ký thế chấp", amount_vnd: 350_000, payer_role: "mortgagor" as const, status: "paid" as const, paid_at: "2026-12-10T09:00:00+07:00", receipt_no: "GL-BL-0091" },
  { id: id(1212), fee_type: "appraisal_fee" as const, name: "Phí thẩm định hồ sơ", amount_vnd: 500_000, payer_role: "mortgagor" as const, status: "waived" as const },
];

/** Hàng chờ xác thực: hồ sơ đã tiếp nhận (chờ nhận xử lý, bước "Nhận hồ sơ" của A-04) và đang xác thực. */
export const MOCK_VERIFY_QUEUE: readonly VerificationQueueItem[] = MOCK_ADMIN_CASES.filter((c) => c.state === "verifying" || c.state === "received").map((c) => ({
  case_id: c.id, case_code: c.case_code, admin_unit: c.parcel?.admin_unit, area_m2: c.parcel?.area_m2,
  land_type: { code: "ODT", name: "Đất ở tại đô thị" }, submitted_at: c.submitted_at ?? undefined,
  current_step_due_at: c.current_step_due_at, sla_breached: c.sla_breached, article55_passed_count: c.id === id(1) ? 3 : 4,
  submitter_name: "Công dân giả lập A",
}));

/** Mẫu lý do từ chối theo dữ liệu nạp sẵn bảng reject_reason (db/transaction V001), rút gọn. */
export const MOCK_REJECT_REASONS: readonly RejectReason[] = [
  { code: "no_certificate", name: "Không có Giấy chứng nhận", legal_basis: "Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "has_certificate", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 10 },
  { code: "under_dispute", name: "Đất đang có tranh chấp", legal_basis: "Khoản 2 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "no_dispute", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 20 },
  { code: "seized_for_enforcement", name: "Quyền sử dụng đất bị kê biên", legal_basis: "Khoản 3 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "no_seizure", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 30 },
  { code: "term_expired", name: "Hết thời hạn sử dụng đất", legal_basis: "Khoản 4 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "within_term", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 40 },
  { code: "restricted_by_planning", name: "Thửa đất bị hạn chế quyền", legal_basis: "Luật Đất đai 2024 — kiểm bổ sung, không thuộc Điều 55", related_condition: null, is_appealable: true, appeal_days: 30, is_active: true, sort_order: 50 },
];

/**
 * Mẫu đã ngừng dùng: GET /admin/reject-reasons không trả (QT-AC10a), POST reject với mã này trả 422
 * CASE_REJECT_REASON_REQUIRED issue inactive. Quá hạn bổ sung là trả lại (returned), không phải lý do từ chối
 * (transaction V007).
 */
export const MOCK_INACTIVE_REJECT_REASONS: readonly RejectReason[] = [
  { code: "supplement_expired", name: "Quá hạn bổ sung hồ sơ", legal_basis: "Ngừng dùng: quá hạn bổ sung là trả lại hồ sơ", related_condition: null, is_appealable: false, appeal_days: 30, is_active: false, sort_order: 90 },
];

export const MOCK_WORKLOAD: WorkloadReport = {
  officers: [
    { officer: OFFICER, role_code: "verification_officer", open_case_count: 12, breached_case_count: 1, avg_processing_days: 4.2, case_load_limit: 15 },
    { officer: OFFICER_2, role_code: "verification_officer", open_case_count: 9, breached_case_count: 0, avg_processing_days: 3.6, case_load_limit: 15 },
    { officer: OFFICER_3, role_code: "receiving_officer", open_case_count: 4, breached_case_count: 0, avg_processing_days: 0.7, case_load_limit: null },
  ],
  steps: [
    { step_no: 2, avg_days: 0.8, limit_days: 1 },
    { step_no: 3, avg_days: 3.4, limit_days: 3 },
  ],
  computed_at: "2026-12-13T14:40:00+07:00",
};

/** Cán bộ phân công được theo vai trò (GET /admin/cases/{id}/assignable-officers). */
export function mockAssignableOfficers(roleCode: string | null): AssignableOfficer[] {
  return MOCK_WORKLOAD.officers
    .filter((o) => !roleCode || o.role_code === roleCode)
    .map((o) => ({ id: o.officer.id ?? "", full_name: o.officer.full_name ?? "", unit_name: o.officer.unit_name ?? null, open_case_count: o.open_case_count, case_load_limit: o.case_load_limit ?? null }));
}

export const MOCK_PROCESSING_TIME = {
  steps: [
    { step_no: 2, case_count: 14, avg_days: 0.8, limit_days: 1, breached_count: 1 },
    { step_no: 3, case_count: 11, avg_days: 3.4, limit_days: 3, breached_count: 2 },
    { step_no: 6, case_count: 6, avg_days: 1.9, limit_days: 5, breached_count: 0 },
    { step_no: 7, case_count: 5, avg_days: 6.1, limit_days: 10, breached_count: 0 },
  ],
};

export const MOCK_RESTRICTIONS: readonly ParcelRestriction[] = [
  { id: id(301), document_no: "QĐ GL-412/QĐ-THADS", restriction_type: "seizure", issuing_authority: "Cơ quan thi hành án giả lập", parcel: { parcel_code: "205-GL-2019", admin_unit: NHON_AI_REF() }, effective_from: "2026-12-02", effective_to: null, effective_to_note: "Chưa xác định", status: "active", impact: "block_all", affects_condition: ["no_seizure"], source: "enforcement_agency", version: 1 },
  { id: id(302), document_no: "HĐ GL-2024/TC", restriction_type: "mortgage", issuing_authority: "Ngân hàng giả lập", parcel: { parcel_code: "205-GL-2019", admin_unit: NHON_AI_REF() }, effective_from: "2024-05-14", effective_to: "2029-05-14", status: "active", impact: "partial_limit", affects_condition: [], source: "ilis_sync", version: 1 },
  { id: id(303), document_no: "VB GL-078/TA-DS", restriction_type: "court_order", issuing_authority: "Toà án giả lập", parcel: { parcel_code: "312-GL-2022", admin_unit: NINH_KIEU }, effective_from: "2026-11-28", effective_to: null, effective_to_note: "Đến khi có bản án", status: "active", impact: "block_all", affects_condition: ["no_dispute"], source: "court_manual", version: 1 },
  { id: id(304), document_no: "HĐ GL-1142/TC", restriction_type: "mortgage", issuing_authority: "Ngân hàng giả lập 2", parcel: { parcel_code: "076-GL-2021", admin_unit: VI_THANH }, effective_from: "2021-06-19", effective_to: "2027-01-05", status: "expiring", impact: "partial_limit", affects_condition: [], source: "ilis_sync", version: 2 },
];

function NHON_AI_REF() {
  return { code: "GL-NA", name: "Xã Nhơn Ái", level: "commune" as const };
}

export const MOCK_RESTRICTION_META: Omit<RestrictionListMeta, "page" | "page_size" | "total_items" | "total_pages"> = {
  active_count: 3, affected_parcel_count: 3, new_last_7d: 1, expiring_in_30d: 1,
  by_source: { enforcement_agency: 1, ilis_sync: 2, planning_db: 0, court_manual: 1, bank_manual: 0, officer_manual: 0 },
  // Đếm văn bản đang hiệu lực theo loại; loại không có văn bản thì vắng mặt.
  by_type: { seizure: 1, mortgage: 1, court_order: 1 },
};

export const MOCK_ADMIN_PARCELS: readonly AdminParcel[] = [
  { id: id(401), parcel_code: "148-GL-2026", map_sheet_no: "42", admin_unit: TAN_AN, area_m2: 312.4, trade_status: "in_case", sync_status: "matched", certificate: { status: "issued" }, owners: [{ full_name: "Công dân giả lập A" }] },
  { id: id(402), parcel_code: "091-GL-2026", map_sheet_no: "17", admin_unit: NINH_KIEU, area_m2: 845, trade_status: "tradable", sync_status: "matched", certificate: { status: "issued" }, owners: [{ full_name: "Công dân giả lập C" }] },
  { id: id(403), parcel_code: "203-GL-2026", map_sheet_no: "08", admin_unit: HUNG_PHU, area_m2: 520.8, trade_status: "locked", sync_status: "mismatched_owner", certificate: { status: "issued" }, owners: [{ full_name: "Công dân giả lập D" }] },
  { id: id(404), parcel_code: "335-GL-2026", map_sheet_no: "29", admin_unit: VI_THANH, area_m2: 1204.2, trade_status: "tradable", sync_status: "syncing", certificate: { status: "processing" }, owners: [{ full_name: "Công dân giả lập E" }] },
];

const RESOLUTION_ITEMS: AdminParcel[] = [
  { id: id(411), parcel_code: "148-GL-2026", map_sheet_no: "42", admin_unit: TAN_AN, area_m2: 312.4, trade_status: "in_case", sync_status: "matched", address_resolution_status: "needs_manual", legacy_address_text: "Phường giả lập X (cũ)", certificate: { status: "issued" }, owners: [] },
  { id: id(412), parcel_code: "072-GL-2018", map_sheet_no: "11", admin_unit: HUNG_PHU, area_m2: 140, trade_status: "tradable", sync_status: "matched", address_resolution_status: "needs_manual", legacy_address_text: "Phường giả lập Y (cũ)", certificate: { status: "issued" }, owners: [] },
];

/** GET /admin/parcels/address-resolution: thửa cần xác nhận đơn vị hành chính mới và số thửa theo trạng thái. */
export const MOCK_ADDRESS_RESOLUTION = {
  items: RESOLUTION_ITEMS,
  count_by_status: { auto_matched: 18, needs_manual: 2, unresolved: 1, pending: 3 },
};

export const MOCK_AUDIT_ENTRIES: readonly AuditLogEntry[] = [
  { id: id(101), occurred_at: "2026-12-13T14:32:08+07:00", category: "case_decision", action_code: "case.approve", action_label: "Duyệt hồ sơ", actor_kind: "officer", actor_label: "Cán bộ giả lập", target_label: "GL-HS-2026-0005", client_ip: "10.0.0.21", result: "success", anchor: { network: "besu", status: "confirmed", tx_hash: "0x5f3a9c1e7b2d4a6f8e0c1b3d5f7a9c2e4b6d8f0a1c3e5b7d9f2a4c6e8b0d2f41", id: id(951) }, anchor_status: "anchored" },
  { id: id(102), occurred_at: "2026-12-13T14:18:45+07:00", category: "case_decision", action_code: "case.reject", action_label: "Từ chối hồ sơ", actor_kind: "officer", actor_label: "Cán bộ giả lập số 2", target_label: "GL-HS-2026-0006", client_ip: "10.0.0.8", result: "success", anchor: null, anchor_status: "pending" },
  { id: id(103), occurred_at: "2026-12-13T13:57:22+07:00", category: "auth", action_code: "auth.login_failed", action_label: "Đăng nhập thất bại", actor_kind: "unknown", target_label: "tk: canbo.gialap3", client_ip: "192.0.2.44", result: "failure", anchor: null, anchor_status: "not_applicable" },
  { id: id(104), occurred_at: "2026-12-13T12:05:33+07:00", category: "export", action_code: "export.small", action_label: "Xuất báo cáo", actor_kind: "officer", actor_label: "Cán bộ giả lập", target_label: "GL-BC-12", client_ip: "10.0.0.21", result: "success", is_sensitive: true, anchor: null, anchor_status: "not_applicable" },
];

export const MOCK_AUDIT_SUMMARY = { day: "2026-12-13", event_count: 4, failed_login_count: 1, anomaly_alert_count: 1, sensitive_action_count: 1, computed_at: "2026-12-13T14:40:00+07:00" };

export const MOCK_SECURITY_ALERTS: readonly SecurityAlert[] = [
  { id: id(201), alert_code: "auth.brute_force", title: "Năm lần đăng nhập sai liên tiếp", detail: "Tài khoản giả lập canbo.gialap3 · đã tự động khoá", severity: "critical", occurred_at: "2026-12-13T13:57:22+07:00", actor_label: null, review: null },
  {
    id: id(202), alert_code: "export.off_hours", title: "Xuất báo cáo ngoài giờ hành chính", detail: "Báo cáo giả lập GL-BC-11", severity: "warning", occurred_at: "2026-12-12T21:10:00+07:00", actor_label: "Cán bộ giả lập",
    review: { reviewed_by: OFFICER_2, reviewed_at: "2026-12-13T08:15:00+07:00", outcome: "false_positive", note: "Xuất theo yêu cầu họp khẩn của lãnh đạo (giả lập)." },
  },
];

export const MOCK_LEDGER: LedgerStatus = {
  primary_network: "besu",
  secondary_network: "local_hash_chain",
  phase_label: "Giai đoạn giả lập",
  layers: [
    { network: "local_hash_chain", role: "archive", status: "healthy", pending_count: 0, last_anchored_at: "2026-12-13T14:00:00+07:00" },
    { network: "besu", role: "primary", status: "healthy", consensus: "IBFT 2.0", validator_count: 4, validators_online: 4, pending_count: 1, oldest_pending_at: "2026-12-13T14:18:45+07:00", last_anchored_at: "2026-12-13T14:00:00+07:00", chain_id: "gl-1337" },
    { network: "ndachain", role: null, status: "not_connected", pending_count: 0 },
  ],
};

export const MOCK_BRANCHES: readonly RegistryBranch[] = [
  { id: "b1000000-0000-4000-8000-000000000001", branch_code: "KV-GL-I", name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I (giả lập)", region_no: 1, is_active: true, admin_unit_codes: [TAN_AN.code, NINH_KIEU.code] },
  { id: "b1000000-0000-4000-8000-000000000002", branch_code: "KV-GL-II", name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực II (giả lập)", region_no: 2, is_active: true, admin_unit_codes: [HUNG_PHU.code, VI_THANH.code] },
];

const BRANCH_REF = { id: "b1000000-0000-4000-8000-000000000001", branch_code: "KV-GL-I", name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I (giả lập)" };

export const MOCK_USERS: readonly OfficerSelf[] = [
  // Cùng id với GET /admin/me giả lập: thấy được quy tắc không tự rà soát tài khoản của mình.
  { id: OFFICER.id, full_name: "Cán bộ giả lập", username: "canbo.gialap", roles: ["unit_leader"], unit_name: OFFICER.unit_name, registry_branch: BRANCH_REF, scope_kind: "branch", account_status: "active", last_login_at: "2026-12-13T08:02:00+07:00", last_access_review_at: "2026-09-10" },
  { id: id(1002), full_name: "Cán bộ giả lập số 2", username: "canbo.gialap2", roles: ["verification_officer"], unit_name: OFFICER.unit_name, registry_branch: BRANCH_REF, scope_kind: "branch", account_status: "active", last_login_at: "2026-12-13T07:45:00+07:00", last_access_review_at: "2026-09-10" },
  // Đã rà soát trong đợt chi nhánh đang mở (mở 01/12/2026): khớp reviewed_count = 1 của đợt.
  { id: id(1005), full_name: "Cán bộ giả lập số 5", username: "canbo.gialap5", roles: ["receiving_officer"], unit_name: OFFICER.unit_name, registry_branch: BRANCH_REF, scope_kind: "branch", account_status: "active", last_login_at: "2026-12-12T15:10:00+07:00", last_access_review_at: "2026-12-03" },
  { id: id(1003), full_name: "Cán bộ giả lập số 3", username: "canbo.gialap3", roles: ["receiving_officer"], unit_name: "UBND phường giả lập", scope_kind: "admin_unit", account_status: "locked", last_login_at: "2026-12-11T16:40:00+07:00", last_access_review_at: null },
  { id: id(1004), full_name: "Quản trị giả lập", username: "quantri.gialap", roles: ["system_admin"], unit_name: "Văn phòng Đăng ký đất đai (giả lập)", scope_kind: "city", account_status: "active", last_login_at: "2026-12-13T07:30:00+07:00", last_access_review_at: "2026-09-10" },
];

/** Tài khoản quá hạn rà soát quyền truy cập (giả lập): khớp bộ lọc access_review_overdue. */
export const MOCK_REVIEW_OVERDUE_IDS: readonly string[] = [id(1003)];

const ROLE_NAME: Readonly<Record<MockOfficerRole, string>> = {
  receiving_officer: "Cán bộ tiếp nhận",
  verification_officer: "Cán bộ xác thực",
  unit_leader: "Lãnh đạo đơn vị",
  system_admin: "Quản trị hệ thống",
};

export const MOCK_ROLES: readonly RoleSummary[] = (["receiving_officer", "verification_officer", "unit_leader", "system_admin"] as const).map((code) => ({
  code,
  name: ROLE_NAME[code],
  permissions: [...ROLE_PERMISSIONS[code]],
  can_view_case_content: code !== "system_admin",
  requires_data_scope: code !== "system_admin",
  is_system: true,
  active_officer_count: MOCK_USERS.filter((u) => u.account_status === "active" && (u.roles ?? []).includes(code)).length,
}));

export const MOCK_ACCESS_REVIEWS: readonly AccessReview[] = [
  {
    id: id(1101), scope_kind: "branch", registry_branch: BRANCH_REF, status: "open", opened_by: OFFICER, opened_at: "2026-12-01T09:00:00+07:00",
    due_date: "2026-12-31", closed_at: null, closed_by: null, note: null, account_count: 3, reviewed_count: 1, version: 1,
  },
  {
    id: id(1102), scope_kind: "city", registry_branch: null, status: "closed", opened_by: OFFICER, opened_at: "2026-09-01T09:00:00+07:00",
    due_date: "2026-09-15", closed_at: "2026-09-15T16:30:00+07:00",
    closed_by: { id: "2d8b6e3a-0000-4000-8000-000000000004", full_name: "Quản trị giả lập", unit_name: "Văn phòng Đăng ký đất đai (giả lập)" },
    note: null, account_count: 4, reviewed_count: 4, version: 2,
  },
];

type AnchorProof = Bc["schemas"]["AnchorProof"];

/** Bằng chứng ghi mốc giả lập (GET /admin/audit-logs/{id}/proof). Mã băm, mã giao dịch là chuỗi giả lập. */
const MOCK_PROOFS: Readonly<Record<string, AnchorProof>> = {
  // Quyết định xử lý lỗi đồng bộ đã vào lô Besu (fixtures-integrations id 6).
  "5e2b0000-0000-4000-8000-000000000906": {
    audit_log_id: "5e2b0000-0000-4000-8000-000000000906", record_type: "sync_error_resolution", primary_network: "besu", anchor_status: "anchored",
    record_hash: "0x4c8e2a6f0b3d5e7a9c1b2d4f6e8a0c3b5d7f9e1a2c4b6d8f0e2a4c6b8d0f2e41", hash_chain_seq: 52_118,
    anchor_group_id: "7c1a0000-0000-4000-8000-000000000962",
    anchors: [
      {
        id: "7c1a0000-0000-4000-8000-000000000961", anchor_group_id: "7c1a0000-0000-4000-8000-000000000962", anchor_mode: "batch", network: "besu",
        anchor_role: "primary", status: "confirmed", cross_check_status: "matched", chain_id: "GL-1337",
        merkle_root: "0x2b7e9c1a5d3f8e0b4a6c2d9f1e3b5a7c9d0e2f4a6b8c1d3e5f7a9b0c2d4e6f81",
        tx_hash: "0x9a1c3e5b7d9f2a4c6e8b0d2f415f3a9c1e7b2d4a6f8e0c1b3d5f7a9c2e4b6d8f", block_number: 181_902, event_count: 12,
        confirmed_at: "2026-11-21T09:30:00+07:00", leaf_index: 3, merkle_proof: [],
      },
    ],
  },
};

/** Bằng chứng theo id dòng nhật ký: có trong bảng thì trả; id uuid khác coi là đã nối chuỗi mà chưa vào lô. */
export function mockAuditProof(auditLogId: string): AnchorProof | null {
  const known = MOCK_PROOFS[auditLogId];
  if (known) return known;
  if (!/^[0-9a-f-]{36}$/i.test(auditLogId)) return null;
  return {
    audit_log_id: auditLogId, record_type: "sync_error_resolution", primary_network: "besu", anchor_status: "pending",
    record_hash: "0x0d1f3b5a7c9e2d4f6a8c0b2e4d6f8a1c3e5b7d9f0a2c4e6b8d1f3a5c7e9b0d21", hash_chain_seq: 52_240, anchors: [],
  };
}

/**
 * transaction_case.current_certificate_id giả lập (QT-F15a, shared V005, T3.C3): Giấy chứng nhận đang issued của thửa lúc lập
 * hồ sơ, nay đã bị thay. Cột này chưa có trong phản hồi API nên chỉ handler dùng để trả 422 same_as_current.
 */
export const MOCK_CURRENT_CERTIFICATE_ID = id(1301);

/**
 * GET /admin/parcels/{id} (AdminParcelDetail) cho hộp thoại hoàn tất đăng ký (QT-F15a): Giấy chứng nhận cũ đã bị thay và
 * Giấy chứng nhận mới do iLIS cấp vào sàn qua đồng bộ. Số Giấy chứng nhận giả lập.
 */
export function mockAdminParcelDetail(parcelId: string): AdminParcelDetail {
  const summary = MOCK_ADMIN_CASES.find((c) => id(500 + Number(c.id?.slice(-2))) === parcelId);
  const base = summary ? mockCaseDetail(summary).parcel_detail : undefined;
  return {
    ...(base ?? { id: parcelId, parcel_code: "000-GL-2026", area_m2: 0, admin_unit: TAN_AN }),
    id: parcelId,
    certificates: [
      { id: MOCK_CURRENT_CERTIFICATE_ID, certificate_no: "GL-CS 000148", issued_date: "2019-05-14", issued_by: "Văn phòng Đăng ký đất đai (giả lập)", status: "replaced" },
      { id: id(1302), certificate_no: "GL-CS 009301", issued_date: "2026-12-11", issued_by: "Văn phòng Đăng ký đất đai (giả lập)", status: "issued" },
    ],
  } as AdminParcelDetail;
}

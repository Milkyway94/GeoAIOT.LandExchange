// DỮ LIỆU GIẢ LẬP cho cổng quản trị (task T2.9) — không phải số liệu thật của TP Cần Thơ.
// Mã hồ sơ, mã thửa, mã đơn vị mang tiền tố GL-; tên người là "giả lập". Kiểu lấy từ client sinh từ
// contracts/openapi; phần hợp đồng chưa có lược đồ (data: object) theo đề xuất ở src/features/admin/common/untyped.ts.
import type { components as Bc } from "@/api/generated/blockchain-service";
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
type AuditLogEntry = Bc["schemas"]["AuditLogEntry"];
type LedgerStatus = Bc["schemas"]["LedgerStatus"];
type Signature = Tx["schemas"]["Signature"];

/** Mã quyền theo vai trò, chép từ bảng role_permission nạp sẵn (db/identity/migrations/V001__init.sql). */
export const ROLE_PERMISSIONS: Readonly<Record<MockOfficerRole, readonly string[]>> = {
  receiving_officer: [
    "case.list", "case.read", "case.intake", "case.reject", "case.request_supplement", "case.internal_note",
    "case.document.download", "case.print", "parcel.read", "report.read", "export.small", "audit.read_own",
  ],
  verification_officer: [
    "case.list", "case.read", "case.verify.claim", "case.eligibility.decide", "case.approve", "case.reject",
    "case.request_supplement", "case.reassign", "case.internal_note", "case.suspend", "case.document.download",
    "case.print", "parcel.read", "parcel.legal.update", "parcel.admin_unit.resolve", "parcel.sync.trigger",
    "parcel.sync.resolve", "restriction.create", "restriction.release", "report.read", "export.small", "audit.read_own",
  ],
  unit_leader: [
    "case.list", "case.read", "case.intake", "case.verify.claim", "case.eligibility.decide", "case.approve",
    "case.approve.dual", "case.reject", "case.request_supplement", "case.reassign", "case.bulk_assign",
    "case.internal_note", "case.suspend", "case.document.download", "case.print", "parcel.read", "parcel.legal.update",
    "parcel.admin_unit.resolve", "parcel.sync.trigger", "parcel.sync.resolve", "restriction.create",
    "restriction.release", "report.read", "export.small", "export.large", "export.approve", "audit.read",
    "audit.export", "audit.read_own", "security.alert.read", "user.list",
  ],
  // Quản trị hệ thống không có quyền nào với nội dung hồ sơ nghiệp vụ (CLAUDE.md ràng buộc 9).
  system_admin: [
    "parcel.sync.trigger", "audit.read", "audit.export", "audit.read_own", "security.alert.read", "user.list",
    "user.manage", "user.scope.assign", "user.review.open", "config.business_rule",
  ],
};

/** Bộ ký số giả lập (infra/mocks/ca): chỉ dùng khi chạy với MSW, không có giá trị pháp lý. */
export function mockSign(summary: string): Signature {
  void summary;
  return { signature_id: crypto.randomUUID(), certificate_serial: "GL-CA-SERIAL-0001", signed_at: new Date().toISOString() };
}

const OFFICER = { id: "2d8b6e3a-0000-4000-8000-000000000001", full_name: "Cán bộ giả lập", unit_name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" };
const OFFICER_2 = { id: "2d8b6e3a-0000-4000-8000-000000000002", full_name: "Cán bộ giả lập số 2", unit_name: OFFICER.unit_name };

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
];

export const MOCK_CASE_FACETS = {
  by_state: { verifying: 2, awaiting_supplement: 1, received: 1, completed: 1 },
  sla_breached: 1,
  awaiting_supplement: 1,
  suspended: 0,
  has_risk_flag: 1,
  unassigned: 1,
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
    },
    parties: [
      { id: id(601), role: "transferor", party_kind: "citizen", full_name: "Công dân giả lập A", national_id_masked: "0920******12", residence_admin_unit: TAN_AN, phone_masked: "09******21", vneid_verified: true, owner_match_status: "matched" },
      { id: id(602), role: "transferee", party_kind: "citizen", full_name: "Công dân giả lập B", national_id_masked: "0921******45", residence_admin_unit: NINH_KIEU, phone_masked: "09******88", vneid_verified: true },
    ],
    documents: [
      { id: id(701), document_type: { code: "sale_contract", name: "Hợp đồng chuyển nhượng (bản thoả thuận)" }, file_name: "hop-dong-gia-lap.pdf", version_no: 1, size_bytes: 482_000, signature_status: "valid", review_status: "accepted" },
      { id: id(702), document_type: { code: "land_certificate_scan", name: "Bản chụp Giấy chứng nhận" }, file_name: "gcn-gia-lap.pdf", version_no: 2, size_bytes: 1_310_000, signature_status: "not_applicable", review_status: "pending" },
    ],
    active_restrictions: [],
    fees: { items: [], totals: {} },
    history: [
      { id: id(801), to_state: "submitted", action_code: "case.submit", actor_kind: "citizen", actor_label: "Công dân giả lập A", occurred_at: summary.submitted_at ?? undefined },
      { id: id(802), from_state: "submitted", to_state: "received", action_code: "case.receive", actor_kind: "officer", actor_label: "Cán bộ giả lập", occurred_at: "2026-12-02T08:30:00+07:00" },
    ],
    assignment: { officer: summary.assigned_officer, officer_open_case_count: 12, officer_breached_case_count: 1 },
    requires_two_level_approval: summary.id === id(2),
    blockchain_anchor: completed
      ? { id: id(951), network: "besu", anchor_role: "primary", status: "confirmed", tx_hash: "0x5f3a9c1e7b2d4a6f8e0c1b3d5f7a9c2e4b6d8f0a1c3e5b7d9f2a4c6e8b0d2f41", block_number: 182_044, event_count: 37, confirmed_at: "2026-11-20T14:00:00+07:00" }
      : { id: id(952), network: "besu", anchor_role: "primary", status: "pending", tx_hash: null, block_number: null },
    sla: { step_limit_working_days: 3, elapsed_working_days: summary.sla_breached ? 6 : 1, total_elapsed_days: 12 },
  };
}

export const MOCK_VERIFY_QUEUE: readonly VerificationQueueItem[] = MOCK_ADMIN_CASES.filter((c) => c.state === "verifying").map((c) => ({
  case_id: c.id, case_code: c.case_code, admin_unit: c.parcel?.admin_unit, area_m2: c.parcel?.area_m2,
  land_type: { code: "ODT", name: "Đất ở tại đô thị" }, submitted_at: c.submitted_at ?? undefined,
  current_step_due_at: c.current_step_due_at, sla_breached: c.sla_breached, article55_passed_count: c.id === id(1) ? 3 : 4,
  submitter_name: "Công dân giả lập A",
}));

/** Mẫu lý do từ chối theo dữ liệu nạp sẵn bảng reject_reason (db/transaction V001), rút gọn. */
export const MOCK_REJECT_REASONS = [
  { code: "no_certificate", name: "Không có Giấy chứng nhận", legal_basis: "Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "has_certificate", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 10 },
  { code: "under_dispute", name: "Đất đang có tranh chấp", legal_basis: "Khoản 2 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "no_dispute", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 20 },
  { code: "seized_for_enforcement", name: "Quyền sử dụng đất bị kê biên", legal_basis: "Khoản 3 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "no_seizure", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 30 },
  { code: "term_expired", name: "Hết thời hạn sử dụng đất", legal_basis: "Khoản 4 Điều 55 Luật Kinh doanh bất động sản 2023", related_condition: "within_term", is_appealable: true, appeal_days: 30, is_active: true, sort_order: 40 },
  { code: "restricted_by_planning", name: "Thửa đất bị hạn chế quyền", legal_basis: "Luật Đất đai 2024 — kiểm bổ sung, không thuộc Điều 55", related_condition: null, is_appealable: true, appeal_days: 30, is_active: true, sort_order: 50 },
];

export const MOCK_DOCUMENT_TYPES = [
  { code: "sale_contract", name: "Hợp đồng chuyển nhượng" },
  { code: "land_certificate_scan", name: "Bản chụp Giấy chứng nhận" },
  { code: "ward_dispute_confirmation", name: "Xác nhận không tranh chấp của UBND phường, xã" },
];

export const MOCK_WORKLOAD = {
  officers: [
    { officer: OFFICER, open_case_count: 12, breached_case_count: 1, avg_processing_days: 4.2 },
    { officer: OFFICER_2, open_case_count: 9, breached_case_count: 0, avg_processing_days: 3.6 },
  ],
};

export const MOCK_PROCESSING_TIME = {
  steps: [
    { step_no: 2, avg_days: 0.8, limit_days: 1 },
    { step_no: 3, avg_days: 3.4, limit_days: 3 },
    { step_no: 6, avg_days: 1.9, limit_days: 5 },
    { step_no: 7, avg_days: 6.1, limit_days: 10 },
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

export const MOCK_RESTRICTION_META = {
  active_count: 3, affected_parcel_count: 3, new_last_7d: 1, expiring_in_30d: 1,
  by_source: { enforcement_agency: 1, ilis_sync: 2, planning_db: 0, court_manual: 1, bank_manual: 0, officer_manual: 0 },
};

export const MOCK_ADMIN_PARCELS: readonly AdminParcel[] = [
  { id: id(401), parcel_code: "148-GL-2026", map_sheet_no: "42", admin_unit: TAN_AN, area_m2: 312.4, trade_status: "in_case", sync_status: "matched", certificate: { status: "issued" }, owners: [{ full_name: "Công dân giả lập A" }] },
  { id: id(402), parcel_code: "091-GL-2026", map_sheet_no: "17", admin_unit: NINH_KIEU, area_m2: 845, trade_status: "tradable", sync_status: "matched", certificate: { status: "issued" }, owners: [{ full_name: "Công dân giả lập C" }] },
  { id: id(403), parcel_code: "203-GL-2026", map_sheet_no: "08", admin_unit: HUNG_PHU, area_m2: 520.8, trade_status: "locked", sync_status: "mismatched_owner", certificate: { status: "issued" }, owners: [{ full_name: "Công dân giả lập D" }] },
  { id: id(404), parcel_code: "335-GL-2026", map_sheet_no: "29", admin_unit: VI_THANH, area_m2: 1204.2, trade_status: "tradable", sync_status: "syncing", certificate: { status: "processing" }, owners: [{ full_name: "Công dân giả lập E" }] },
];

export const MOCK_ADDRESS_RESOLUTION = {
  auto_matched_count: 1840, needs_manual_count: 212, unresolved_count: 9,
  examples: [
    { legacy_name: "Phường giả lập X (cũ)", candidate_names: ["Phường Tân An", "Phường Ninh Kiều"], parcel_count: 120 },
    { legacy_name: "Phường giả lập Y (cũ)", candidate_names: ["Phường Hưng Phú"], parcel_count: 46, note: "tên cũ trùng với đơn vị khác" },
  ],
};

export const MOCK_AUDIT_ENTRIES: readonly AuditLogEntry[] = [
  { id: id(101), occurred_at: "2026-12-13T14:32:08+07:00", category: "case_decision", action_code: "case.approve", action_label: "Duyệt hồ sơ", actor_kind: "officer", actor_label: "Cán bộ giả lập", target_label: "GL-HS-2026-0005", client_ip: "10.0.0.21", result: "success", anchor: { network: "besu", status: "confirmed", tx_hash: "0x5f3a9c1e7b2d4a6f8e0c1b3d5f7a9c2e4b6d8f0a1c3e5b7d9f2a4c6e8b0d2f41", id: id(951) } },
  { id: id(102), occurred_at: "2026-12-13T14:18:45+07:00", category: "case_decision", action_code: "case.reject", action_label: "Từ chối hồ sơ", actor_kind: "officer", actor_label: "Cán bộ giả lập số 2", target_label: "GL-HS-2026-0006", client_ip: "10.0.0.8", result: "success", anchor: { network: "besu", status: "pending", id: id(953) } },
  { id: id(103), occurred_at: "2026-12-13T13:57:22+07:00", category: "auth", action_code: "auth.login_failed", action_label: "Đăng nhập thất bại", actor_kind: "unknown", target_label: "tk: canbo.gialap3", client_ip: "192.0.2.44", result: "failure" },
  { id: id(104), occurred_at: "2026-12-13T12:05:33+07:00", category: "export", action_code: "export.small", action_label: "Xuất báo cáo", actor_kind: "officer", actor_label: "Cán bộ giả lập", target_label: "GL-BC-12", client_ip: "10.0.0.21", result: "success", is_sensitive: true },
];

export const MOCK_AUDIT_SUMMARY = { day: "2026-12-13", event_count: 4, failed_login_count: 1, anomaly_alert_count: 1, sensitive_action_count: 1, computed_at: "2026-12-13T14:40:00+07:00" };

export const MOCK_SECURITY_ALERTS = {
  alerts: [{ id: id(201), title: "Năm lần đăng nhập sai liên tiếp", detail: "Tài khoản giả lập canbo.gialap3 · đã tự động khoá", severity: "critical", occurred_at: "2026-12-13T13:57:22+07:00" }],
};

export const MOCK_LEDGER: LedgerStatus = {
  primary_network: "besu",
  secondary_network: "local_hash_chain",
  phase_label: "Giai đoạn giả lập",
  layers: [
    { network: "local_hash_chain", role: "archive", status: "healthy", pending_count: 0, last_anchored_at: "2026-12-13T14:00:00+07:00" },
    { network: "besu", role: "primary", status: "healthy", consensus: "IBFT 2.0", validator_count: 4, pending_count: 1, oldest_pending_at: "2026-12-13T14:18:45+07:00", last_anchored_at: "2026-12-13T14:00:00+07:00", chain_id: "gl-1337" },
    { network: "ndachain", role: null, status: "not_connected", pending_count: 0 },
  ],
};

export const MOCK_USERS = [
  { id: id(1001), user_kind: "officer", full_name: "Cán bộ giả lập", username: "canbo.gialap", roles: ["unit_leader"], unit_name: OFFICER.unit_name, account_status: "active", last_login_at: "2026-12-13T08:02:00+07:00" },
  { id: id(1002), user_kind: "officer", full_name: "Cán bộ giả lập số 2", username: "canbo.gialap2", roles: ["verification_officer"], unit_name: OFFICER.unit_name, account_status: "active", last_login_at: "2026-12-13T07:45:00+07:00" },
  { id: id(1003), user_kind: "officer", full_name: "Cán bộ giả lập số 3", username: "canbo.gialap3", roles: ["receiving_officer"], unit_name: "UBND phường giả lập", account_status: "locked", last_login_at: "2026-12-11T16:40:00+07:00" },
  { id: id(1004), user_kind: "citizen", full_name: "Công dân giả lập A", username: null, roles: [], unit_name: null, account_status: "active", last_login_at: "2026-12-12T20:10:00+07:00" },
];

export const MOCK_ROLES = (["receiving_officer", "verification_officer", "unit_leader", "system_admin"] as const).map((code) => ({
  code,
  name: { receiving_officer: "Cán bộ tiếp nhận", verification_officer: "Cán bộ xác thực", unit_leader: "Lãnh đạo đơn vị", system_admin: "Quản trị hệ thống" }[code],
  permissions: ROLE_PERMISSIONS[code],
  default_scope_kind: code === "system_admin" ? "city" : code === "receiving_officer" ? "admin_unit" : "branch",
  can_view_case_content: code !== "system_admin",
}));

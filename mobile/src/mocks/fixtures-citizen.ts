// DỮ LIỆU GIẢ LẬP cho tám màn cổng công dân (T2.8) — không phải số liệu thật của TP Cần Thơ.
// Mã thửa, mã hồ sơ, mã đơn vị dùng tiền tố hoặc hậu tố GL; tên người là tên giả lập. Kiểu lấy từ client sinh.
import type { components as Blockchain } from "@/api/generated/blockchain-service";
import type { components as Identity } from "@/api/generated/identity-service";
import type { components as LandParcel } from "@/api/generated/land-parcel-service";
import type { components as Transaction } from "@/api/generated/transaction-service";
import { HUNG_PHU, MOCK_CASES, NHON_AI, NINH_KIEU, TAN_AN } from "./fixtures-public";

type Citizen = Identity["schemas"]["Citizen"];
type Delegation = Identity["schemas"]["Delegation"];
type CitizenSession = Identity["schemas"]["CitizenSession"];
type Consent = Identity["schemas"]["Consent"];
type PrivacyRequest = Identity["schemas"]["PrivacyRequest"];
type MyParcel = LandParcel["schemas"]["MyParcel"];
type CitizenCaseSummary = Transaction["schemas"]["CitizenCaseSummary"];
type CitizenCaseDetail = Transaction["schemas"]["CitizenCaseDetail"];
type CaseTimelineEntry = Transaction["schemas"]["CaseTimelineEntry"];
type SupplementRequest = Transaction["schemas"]["SupplementRequest"];
type CaseFees = Transaction["schemas"]["CaseFees"];
type AllowedCaseTypes = Transaction["schemas"]["AllowedCaseTypes"];
type VerificationSummary = Transaction["schemas"]["VerificationSummary"];
type CaseDocument = Transaction["schemas"]["CaseDocument"];
type Complaint = Transaction["schemas"]["Complaint"];
type VerificationCodeResult = Blockchain["schemas"]["VerificationCodeResult"];
type CaseType = Transaction["schemas"]["CaseType"];

const ODT = { code: "ODT", name: "Đất ở tại đô thị" };
const CLN = { code: "CLN", name: "Đất trồng cây lâu năm" };
const LUC = { code: "LUC", name: "Đất chuyên trồng lúa" };
const SYNCED_AT = "2026-12-08T14:00:00+07:00";

export const MOCK_ME: Citizen = {
  citizen_id: "7c1a2b3d-0000-4000-8000-000000000001",
  full_name: "Nguyễn Văn A",
  national_id_masked: "0920•••••417",
  date_of_birth_masked: "••/••/1985",
  residence_admin_unit: TAN_AN,
  identity_level: "level_2",
  phone_masked: "0939•••321",
  email_masked: "ng•••@gia-lap.vn",
  notification_channels: ["zalo", "sms"],
  notification_topics: ["case_state", "supplement", "financial"],
  has_personal_signature: false,
  represented_organization: {
    id: "7c1a2b3d-0000-4000-8000-0000000000a1",
    name: "Công ty giả lập Mekong",
    tax_code_masked: "1801••••42",
    org_identity_level: "level_2",
  },
  onboarding_completed_at: "2026-11-15T09:00:00+07:00",
  version: 3,
};

const term = { term_type: "indefinite" as const, term_end_date: null };

export const MOCK_PARCELS: readonly MyParcel[] = [
  {
    id: "5a0d1c2e-0000-4000-8000-000000000001",
    parcel_code: "032-GL-2025",
    map_sheet_no: "18",
    parcel_no: "32",
    address_text: "Số 88 đường giả lập, Phường Tân An",
    admin_unit: TAN_AN,
    land_type: ODT,
    area_m2: 420,
    ...term,
    certificate: { certificate_no: "GL 031204", status: "issued", issued_date: "2019-05-14" },
    trade_status: "tradable",
    trade_status_reason: null,
    restrictions: [],
    planning_status: null,
    reference_price: { price_per_m2: 8_400_000, k_coefficient: 1.15, total_vnd: 4_057_200_000, price_period_name: "Bảng giá giả lập 2026" },
    open_case: null,
    sync_status: "matched",
    synced_at: SYNCED_AT,
    version: 1,
  },
  {
    id: "5a0d1c2e-0000-4000-8000-000000000002",
    parcel_code: "205-GL-2019",
    map_sheet_no: "7",
    parcel_no: "205",
    address_text: "Ấp giả lập, Xã Nhơn Ái",
    admin_unit: NHON_AI,
    land_type: CLN,
    area_m2: 5200,
    term_type: "fixed_term",
    term_end_date: "2043-10-15",
    certificate: { certificate_no: "GL 018455", status: "issued", issued_date: "2013-10-15" },
    trade_status: "restricted",
    trade_status_reason: "Đang thế chấp tại tổ chức tín dụng; cần giải chấp trước khi chuyển nhượng.",
    restrictions: [
      {
        id: "6b1e2d3f-0000-4000-8000-000000000001",
        document_no: "HĐTC GL-2024-0514",
        restriction_type: "mortgage",
        issuing_authority: "Tổ chức tín dụng giả lập",
        effective_from: "2024-05-14",
        status: "active",
        impact: "block_all",
        source: "ilis_sync",
      },
    ],
    planning_status: null,
    reference_price: { price_per_m2: 200_000, k_coefficient: 1, total_vnd: 1_040_000_000, price_period_name: "Bảng giá giả lập 2026" },
    open_case: null,
    sync_status: "matched",
    synced_at: SYNCED_AT,
    version: 1,
  },
  {
    id: "5a0d1c2e-0000-4000-8000-000000000003",
    parcel_code: "148-GL-2026",
    map_sheet_no: "25",
    parcel_no: "148",
    address_text: "Số 15 đường giả lập, Phường Hưng Phú",
    admin_unit: HUNG_PHU,
    land_type: ODT,
    area_m2: 312.4,
    ...term,
    certificate: { certificate_no: "GL 024781", status: "issued", issued_date: "2020-03-02" },
    trade_status: "in_case",
    trade_status_reason: null,
    restrictions: [],
    planning_status: null,
    reference_price: { price_per_m2: 7_500_000, k_coefficient: 1.1, total_vnd: 2_577_300_000, price_period_name: "Bảng giá giả lập 2026" },
    open_case: { case_id: MOCK_CASES[0]?.id ?? "", case_code: "GL-HS-0001", state: "verifying", step_no: 3, citizen_action_required: false },
    sync_status: "matched",
    synced_at: SYNCED_AT,
    version: 1,
  },
  {
    id: "5a0d1c2e-0000-4000-8000-000000000004",
    parcel_code: "091-GL-2025",
    map_sheet_no: "4",
    parcel_no: "91",
    address_text: "Khu vực giả lập, Phường Ninh Kiều",
    admin_unit: NINH_KIEU,
    land_type: LUC,
    area_m2: 1850,
    term_type: "fixed_term",
    term_end_date: "2048-06-30",
    certificate: { certificate_no: "GL 027119", status: "issued", issued_date: "2018-06-30" },
    trade_status: "restricted",
    trade_status_reason: "Một phần thửa nằm trong quy hoạch đất giao thông; chuyển nhượng phần này bị hạn chế.",
    restrictions: [],
    planning_status: "Thuộc quy hoạch đất giao thông (dữ liệu giả lập)",
    planning_affected_area_m2: 420,
    reference_price: { price_per_m2: 250_000, k_coefficient: 1, total_vnd: 462_500_000, price_period_name: "Bảng giá giả lập 2026" },
    open_case: null,
    sync_status: "matched",
    synced_at: SYNCED_AT,
    version: 1,
  },
];

const ALL_TYPES: readonly CaseType[] = ["transfer", "gift", "mortgage", "inheritance", "lease"];

export function mockAllowedCaseTypes(parcel: MyParcel): AllowedCaseTypes {
  const blocked = parcel.trade_status === "restricted" || parcel.trade_status === "locked";
  return {
    parcel_code: parcel.parcel_code,
    area_m2: parcel.area_m2,
    trade_status: parcel.trade_status,
    committed_partial_area_m2: 0,
    remaining_partial_area_m2: parcel.area_m2,
    open_cases: parcel.open_case
      ? [{ case_code: parcel.open_case.case_code, case_type: "transfer", state: parcel.open_case.state, is_partial: false }]
      : [],
    allowed: ALL_TYPES.map((t) => {
      if (blocked) return { case_type: t, allowed: false, reason: parcel.trade_status_reason ?? "Thửa đất đang bị hạn chế quyền." };
      if (parcel.open_case && (t === "transfer" || t === "gift")) {
        return {
          case_type: t,
          allowed: false,
          reason: "Đang có hồ sơ chuyển nhượng mở trên thửa đất (lý do giả lập theo ma trận tương thích).",
          blocking_case_code: parcel.open_case.case_code,
        };
      }
      return { case_type: t, allowed: true, reason: null };
    }),
  };
}

/** Hồ sơ thêm cho cổng công dân: trả lại (returned), nháp, hoàn tất — bên cạnh ba hồ sơ của T1.10. */
const EXTRA_CASES: readonly CitizenCaseSummary[] = [
  {
    id: "3e9c7f4b-0000-4000-8000-000000000004",
    case_code: "GL-HS-0004",
    case_type: "gift",
    state: "returned",
    step_no: 3,
    parcel_code: "091-GL-2025",
    address_display: "Phường Ninh Kiều (địa chỉ giả lập)",
    declared_price_vnd: null,
    citizen_action_required: false,
    submitted_at: "2026-10-01T09:00:00+07:00",
    version: 2,
  },
  {
    id: "3e9c7f4b-0000-4000-8000-000000000005",
    case_code: "GL-HS-0005",
    case_type: "transfer",
    state: "completed",
    step_no: 8,
    parcel_code: "032-GL-2024",
    address_display: "Phường Tân An (địa chỉ giả lập)",
    declared_price_vnd: 4_200_000_000,
    citizen_action_required: false,
    submitted_at: "2026-08-12T09:00:00+07:00",
    version: 9,
  },
];

export const CITIZEN_CASES: readonly CitizenCaseSummary[] = [...MOCK_CASES, ...EXTRA_CASES];

const OFFICER = { full_name: "Cán bộ giả lập", unit_name: "Chi nhánh Văn phòng Đăng ký đất đai (giả lập)" };

function entry(id: string, to: CaseTimelineEntry["to_state"], at: string, label: string, actor: CaseTimelineEntry["actor_kind"], reason: string | null = null): CaseTimelineEntry {
  return { id, to_state: to, action_code: label, actor_kind: actor, actor_label: actor === "citizen" ? "Bạn" : "Cán bộ giả lập", reason_text: reason, occurred_at: at, is_internal_note: false };
}

export const MOCK_TIMELINES: Readonly<Record<string, readonly CaseTimelineEntry[]>> = {
  "GL-HS-0001": [
    entry("t1-3", "verifying", "2026-12-02T09:05:00+07:00", "case.verify_start", "officer", "Hồ sơ đã chuyển sang bước xác thực pháp lý."),
    entry("t1-2", "received", "2026-12-01T14:42:00+07:00", "case.receive", "officer", "Hồ sơ hợp lệ, được chuyển tới chi nhánh Văn phòng Đăng ký đất đai."),
    entry("t1-1", "submitted", "2026-12-01T09:00:00+07:00", "case.submit", "citizen", "Nộp trực tuyến, xác thực bằng VNeID mức 2."),
  ],
  "GL-HS-0002": [
    entry("t2-3", "awaiting_supplement", "2026-12-05T09:15:00+07:00", "case.request_supplement", "officer", "Đề nghị nộp lại văn bản có chữ ký số còn hiệu lực."),
    entry("t2-2", "received", "2026-11-20T14:00:00+07:00", "case.receive", "officer"),
    entry("t2-1", "submitted", "2026-11-20T09:00:00+07:00", "case.submit", "citizen"),
  ],
  "GL-HS-0003": [
    {
      ...entry("t3-3", "rejected", "2026-11-10T10:00:00+07:00", "case.reject", "officer"),
      reject_reason: {
        code: "GL-LD-02",
        name: "Thửa đất đang có tranh chấp được cơ quan có thẩm quyền thụ lý (lý do mẫu giả lập)",
        legal_basis: "Khoản 1 Điều 45 Luật Đất đai 2024 (căn cứ giả lập để minh hoạ)",
      },
    },
    entry("t3-2", "verifying", "2026-11-04T09:00:00+07:00", "case.verify_start", "officer"),
    entry("t3-1", "submitted", "2026-11-02T09:00:00+07:00", "case.submit", "citizen"),
  ],
  "GL-HS-0004": [
    entry("t4-3", "returned", "2026-10-25T17:00:00+07:00", "case.return", "system", "Quá hạn 15 ngày bổ sung hồ sơ mà chưa nhận được giấy tờ."),
    entry("t4-2", "awaiting_supplement", "2026-10-10T09:00:00+07:00", "case.request_supplement", "officer"),
    entry("t4-1", "submitted", "2026-10-01T09:00:00+07:00", "case.submit", "citizen"),
  ],
  "GL-HS-0005": [entry("t5-2", "completed", "2026-09-30T10:00:00+07:00", "case.complete", "officer"), entry("t5-1", "submitted", "2026-08-12T09:00:00+07:00", "case.submit", "citizen")],
};

export const MOCK_SUPPLEMENT: SupplementRequest = {
  id: "8d2f3a4b-0000-4000-8000-000000000001",
  case_id: "3e9c7f4b-0000-4000-8000-000000000002",
  requested_by: OFFICER,
  requested_document_types: ["marital_status_cert"],
  reason_text: "Giấy xác nhận tình trạng hôn nhân có chữ ký số đã hết hiệu lực nên cơ quan không đối chiếu được. Đề nghị xin bản mới tại UBND phường, xã nơi thường trú rồi tải lên.",
  requested_at: "2026-12-05T09:15:00+07:00",
  due_at: "2026-12-20T17:00:00+07:00",
  status: "open",
  fulfilled_at: null,
  sla_paused: true,
  case_state: "awaiting_supplement",
  version: 1,
};

function doc(id: string, code: string, name: string, review: CaseDocument["review_status"], note: string | null = null): CaseDocument {
  return {
    id,
    document_type: { code, name },
    file_name: `${code}.pdf`,
    version_no: 1,
    size_bytes: 482_000,
    mime_type: "application/pdf",
    signature_status: "valid",
    ocr_confidence: null,
    review_status: review,
    review_note: note,
    uploaded_at: "2026-11-20T08:50:00+07:00",
    version: 1,
  };
}

const BASE_DOCS: readonly CaseDocument[] = [
  doc("d-1", "certificate_scan", "Giấy chứng nhận quyền sử dụng đất (bản scan)", "accepted"),
  doc("d-2", "change_registration_form", "Đơn đề nghị đăng ký biến động", "accepted"),
  doc("d-3", "cadastral_extract", "Trích lục bản đồ địa chính", "accepted"),
];

// FeeItem.is_mine/payer_party_id theo T3.C1: server tính "khoản của tôi"; công dân giả lập là bên chuyển nhượng.
export const MOCK_FEES: CaseFees = {
  case_code: "GL-HS-0001",
  tax_notice: null,
  due_at: null,
  items: [
    { id: "6f0e0000-0000-4000-8000-0000000000f1", fee_type: "registration_fee", payer_party_id: "6f0e0000-0000-4000-8000-0000000000a2", is_mine: false, payer_name: "Trần Thị B (giả lập)", name: "Lệ phí trước bạ", rate_desc: "0,5% — bên nhận chuyển nhượng nộp", amount_vnd: 14_000_000, payer_role: "transferee", status: "unpaid" },
    { id: "6f0e0000-0000-4000-8000-0000000000f2", fee_type: "personal_income_tax", payer_party_id: "6f0e0000-0000-4000-8000-0000000000a1", is_mine: true, payer_name: "Nguyễn Văn A", budget_sub_item: "1012", name: "Thuế thu nhập cá nhân", rate_desc: "2% — bên chuyển nhượng nộp", amount_vnd: 56_000_000, payer_role: "transferor", status: "unpaid" },
    { id: "6f0e0000-0000-4000-8000-0000000000f3", fee_type: "appraisal_fee", payer_party_id: "6f0e0000-0000-4000-8000-0000000000a1", is_mine: true, payer_name: "Nguyễn Văn A", name: "Phí thẩm định hồ sơ", rate_desc: null, amount_vnd: 500_000, payer_role: "transferor", status: "paid", paid_at: "2026-12-01T09:10:00+07:00", receipt_no: "GL-BL-0001" },
    { id: "6f0e0000-0000-4000-8000-0000000000f4", fee_type: "change_registration_fee", payer_party_id: "6f0e0000-0000-4000-8000-0000000000a1", is_mine: true, payer_name: "Nguyễn Văn A", name: "Phí đăng ký biến động", rate_desc: null, amount_vnd: 350_000, payer_role: "transferor", status: "unpaid" },
  ],
  totals: { my_payable_vnd: 56_350_000, my_paid_vnd: 500_000, other_party_payable_vnd: 14_000_000, all_parties_total_vnd: 70_850_000 },
  notice: "Số tiền tạm tính theo giá thoả thuận (dữ liệu giả lập). Số thuế chính thức do cơ quan thuế xác định.",
};

export function mockCaseDetail(summary: CitizenCaseSummary, parcel: MyParcel | undefined): CitizenCaseDetail {
  const code = summary.case_code ?? "";
  const docs: CaseDocument[] =
    code === "GL-HS-0002"
      ? [...BASE_DOCS, doc("d-4", "marital_status_cert", "Giấy xác nhận tình trạng hôn nhân", "resubmit_required", "Chữ ký số trên giấy đã hết hiệu lực — cần nộp lại")]
      : [...BASE_DOCS];
  return {
    ...summary,
    parcel,
    parties: [
      { id: "p-1", role: summary.case_type === "gift" ? "donor" : "transferor", party_kind: "citizen", full_name: "Nguyễn Văn A", national_id_masked: "0920•••••417", vneid_verified: true, owner_match_status: "matched" },
      { id: "p-2", role: summary.case_type === "gift" ? "donee" : "transferee", party_kind: "citizen", full_name: "Trần Thị B (giả lập)", national_id_masked: "0921•••••032", vneid_verified: true, owner_match_status: "pending" },
    ],
    documents: summary.state === "draft" ? [] : docs,
    open_supplement: code === "GL-HS-0002" ? MOCK_SUPPLEMENT : undefined,
    fees: { ...MOCK_FEES, case_code: code },
    timeline: [...(MOCK_TIMELINES[code] ?? [])],
    price_assessment:
      summary.declared_price_vnd && parcel?.reference_price?.total_vnd
        ? {
            declared_price_vnd: summary.declared_price_vnd,
            reference_price_vnd: parcel.reference_price.total_vnd,
            price_deviation_pct: Math.round(((summary.declared_price_vnd - parcel.reference_price.total_vnd) / parcel.reference_price.total_vnd) * 1000) / 10,
            price_assessment: "above_table",
            price_message: "Giá thoả thuận cao hơn bảng giá đất nhân hệ số K (dữ liệu giả lập).",
          }
        : undefined,
    notary_organization_name: null,
    current_step_due_at: summary.state === "verifying" ? "2026-12-15T17:00:00+07:00" : null,
    handling_agency:
      summary.state === "draft"
        ? null
        : {
            ...(parcel?.admin_unit ? { admin_unit: parcel.admin_unit } : {}),
            // RegistryBranchContact (T4.C2): địa chỉ và số điện thoại GIẢ LẬP. GL-HS-0004 để trống số để thử trường hợp
            // bản triển khai chưa nạp số (không có nút "Gọi").
            registry_branch: {
              id: "b1000000-0000-4000-8000-000000000001",
              branch_code: "KV-GL",
              name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực giả lập",
              address: "Địa chỉ giả lập, Phường Ninh Kiều",
              phone: code === "GL-HS-0004" ? null : "0292 000 0000",
            },
          },
    decision_anchor: DECISION_ANCHORS[code] ?? null,
    reject_reason:
      summary.state === "rejected"
        ? {
            code: "GL-LD-02",
            name: "Thửa đất đang có tranh chấp được cơ quan có thẩm quyền thụ lý (lý do mẫu giả lập)",
            legal_basis: "Khoản 1 Điều 45 Luật Đất đai 2024 (căn cứ giả lập để minh hoạ)",
            appeal_deadline_at: "2026-12-10T23:59:59+07:00",
          }
        : null,
  };
}

/** Mốc quyết định giả lập: hồ sơ hoàn tất đã có mã xác minh; hồ sơ từ chối đang chờ ghi mốc (không có mã). */
const DECISION_ANCHORS: Readonly<Record<string, CitizenCaseDetail["decision_anchor"]>> = {
  "GL-HS-0005": { status: "confirmed", verification_code: "GLxacminh0001hopLe-gia-lap", anchored_at: "2026-09-30T10:20:00+07:00" },
  "GL-HS-0003": { status: "pending", verification_code: null, anchored_at: null },
};

const CONDITION = (code: "has_certificate" | "no_dispute" | "no_seizure" | "within_term", clause: string, result: "pass" | "manual_check", ref: string) => ({
  condition_code: code,
  legal_clause: clause,
  result,
  source_reference: ref,
  is_preliminary: true,
});

export const MOCK_PRECHECK: VerificationSummary = {
  passed_count: 3,
  total_count: 4,
  is_preliminary: true,
  checked_at: "2026-12-12T10:00:00+07:00",
  conditions: [
    CONDITION("has_certificate", "Điều 55 Luật Kinh doanh bất động sản 2023", "pass", "Giấy chứng nhận khớp hệ thống đăng ký đất đai (giả lập)"),
    CONDITION("no_dispute", "Điều 55 Luật Kinh doanh bất động sản 2023", "manual_check", "Chưa liên thông dữ liệu thụ lý tranh chấp; cán bộ kiểm thủ công"),
    CONDITION("no_seizure", "Điều 55 Luật Kinh doanh bất động sản 2023", "pass", "Không có văn bản ngăn chặn đang hiệu lực (giả lập)"),
    CONDITION("within_term", "Điều 55 Luật Kinh doanh bất động sản 2023", "pass", "Thời hạn sử dụng lâu dài"),
  ],
  supplementary_checks: [
    { check_code: "no_right_restriction", legal_clause: "Luật Đất đai 2024; không thuộc Điều 55 Luật Kinh doanh bất động sản 2023", result: "pass", source_reference: "Không thuộc quy hoạch thu hồi đất (giả lập)" },
  ],
  notice: "Kết quả là sơ bộ theo dữ liệu hiện có. Cán bộ xác thực lại chính thức ở bước xác thực pháp lý.",
};

export const MOCK_CONSENTS: readonly Consent[] = [
  { id: "c-1", purpose: "case_processing", purpose_text: "Giải quyết hồ sơ giao dịch đất đai", is_mandatory: true, policy_version: "2026.1", status: "granted", granted_at: "2026-11-15T09:00:00+07:00" },
  { id: "c-2", purpose: "case_notification", purpose_text: "Gửi thông báo tiến độ hồ sơ", is_mandatory: false, policy_version: "2026.1", status: "granted", granted_at: "2026-11-15T09:00:00+07:00" },
  { id: "c-3", purpose: "policy_newsletter", purpose_text: "Gửi thông tin chính sách, quy hoạch", is_mandatory: false, policy_version: "2026.1", status: "withdrawn", granted_at: "2026-11-15T09:00:00+07:00", withdrawn_at: "2026-12-01T09:00:00+07:00" },
];

export const MOCK_DELEGATIONS: readonly Delegation[] = [
  {
    id: "9e3a4b5c-0000-4000-8000-000000000001",
    direction: "granted",
    counterpart_name: "Nguyễn Thị L (giả lập)",
    counterpart_national_id_masked: "0920•••••581",
    relationship: "Con",
    scope_parcel_code: "205-GL-2019",
    scope_actions: ["submit_case", "upload_document"],
    valid_from: "2026-07-01",
    valid_to: "2027-06-30",
    status: "active",
    verified_at: "2026-07-02T10:00:00+07:00",
    version: 1,
  },
];

/** Phiên đăng nhập giả lập (GET /me/sessions); IP đã che. */
export const MOCK_SESSIONS: readonly CitizenSession[] = [
  { sid: "s-gl-1", is_current: true, device_label: "Chrome trên Windows (giả lập)", client_ip_masked: "113.161.•••.•••", started_at: "2026-12-13T08:00:00+07:00", last_seen_at: "2026-12-13T08:40:00+07:00" },
  { sid: "s-gl-2", is_current: false, device_label: "Ứng dụng trên điện thoại (giả lập)", client_ip_masked: "14.241.•••.•••", started_at: "2026-12-11T19:10:00+07:00", last_seen_at: "2026-12-11T19:35:00+07:00" },
];

export const MOCK_PRIVACY_REQUESTS: readonly PrivacyRequest[] = [
  {
    id: "aa000000-0000-4000-8000-000000000001",
    request_code: "YC-CTDL-GL-0001",
    request_type: "export",
    status: "processing",
    received_at: "2026-12-11T16:00:00+07:00",
    due_at: "2026-12-14T16:00:00+07:00",
    due_basis: "khoan_6_dieu_9_nd_13_2023",
    deadline_hours: 72,
    deadline_counts_calendar_hours: true,
    reminder_before_hours: 12,
    is_overdue: false,
    version: 1,
  },
];

export const MOCK_COMPLAINTS: readonly Complaint[] = [
  {
    id: "bb000000-0000-4000-8000-000000000001",
    complaint_code: "KN-GL-0001",
    complaint_type: "feedback",
    case_code: "GL-HS-0001",
    title: "Phản ánh thời gian xử lý (giả lập)",
    status: "processing",
    submitted_at: "2026-12-06T09:00:00+07:00",
    due_at: "2026-12-21T17:00:00+07:00",
    appeal_round: 1,
    responses: [],
    version: 1,
    appeal_deadline_at: null,
    filed_after_deadline: false,
  },
  {
    // Khiếu nại gửi sau thời hiệu: vẫn được nhận, filed_after_deadline = true (BR-074, T4.C2). DỮ LIỆU GIẢ LẬP.
    id: "bb000000-0000-4000-8000-000000000002",
    complaint_code: "KN-GL-0002",
    complaint_type: "appeal",
    case_code: "GL-HS-0003",
    title: "Khiếu nại quyết định từ chối hồ sơ (giả lập)",
    status: "submitted",
    submitted_at: "2026-12-12T09:00:00+07:00",
    due_at: "2027-01-11T17:00:00+07:00",
    appeal_round: 1,
    responses: [],
    version: 1,
    appeal_deadline_at: "2026-12-10T23:59:59+07:00",
    filed_after_deadline: true,
  },
];

/** Mã xác minh giả lập: một mã hợp lệ, một mã có mốc bị sai lệch. Mọi mã khác trả is_valid = false. */
export const VALID_CODE = "GLxacminh0001hopLe-gia-lap";
export const MISMATCH_CODE = "GLxacminh0002saiLech-gia-lap";

export function mockVerification(code: string): VerificationCodeResult {
  if (code === VALID_CODE) return { is_valid: true, anchored_at: "2026-12-01T15:40:22+07:00", event_category: "case_decision", integrity_status: "confirmed" };
  if (code === MISMATCH_CODE) return { is_valid: true, anchored_at: "2026-11-20T10:00:00+07:00", event_category: "data_edit", integrity_status: "failed" };
  return { is_valid: false, anchored_at: null, event_category: null, integrity_status: null };
}

/** JWT giả lập (không có chữ ký thật) để đi hết luồng đăng nhập khi chạy với MSW. Không dùng ngoài giả lập. */
export function mockJwt(ttlSeconds = 900): string {
  const enc = (o: object) => btoa(JSON.stringify(o)).replace(/=+$/, "").replace(/\+/g, "-").replace(/\//g, "_");
  const exp = Math.floor(Date.now() / 1000) + ttlSeconds;
  return `${enc({ alg: "none", typ: "JWT" })}.${enc({ sub: "gia-lap", identity_provider: "vneid", vneid_level: "level_2", exp })}.gia-lap`;
}

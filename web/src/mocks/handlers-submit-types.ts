// Handler MSW cho C-17..C-20 (T3.5): ma trận tương thích, thủ tục theo hình thức, tạo và khai hồ sơ thế chấp, thừa kế,
// cho thuê, ba endpoint *-detail, phí tạm tính của bốn hình thức không phải chuyển nhượng và các lỗi 422 nhóm ràng
// buộc cơ sở dữ liệu (kèm error.reason). Đăng ký TRƯỚC citizenHandlers; trường hợp không thuộc phạm vi thì trả
// undefined để handler T2.8 xử lý tiếp. Dữ liệu giả lập.
import { HttpResponse, http } from "msw";
import type { components as Transaction } from "@/api/generated/transaction-service";
import { MOCK_ME, MOCK_FEES } from "./fixtures-citizen";
import { MOCK_COMPATIBILITY, mockProcedure, parcelForCode, typedAllowed } from "./fixtures-submit-types";
import { mockDraftStore } from "./handlers-citizen";
import { BASE, envelope, json, scenarioResponse } from "./respond";

type Detail = Transaction["schemas"]["CitizenCaseDetail"];
type CaseType = Transaction["schemas"]["CaseType"];
type CaseParty = Transaction["schemas"]["CaseParty"];
type CasePartyRole = Transaction["schemas"]["CasePartyRole"];
type PatchBody = Transaction["schemas"]["CasePatchRequest"];
type PartyIn = NonNullable<PatchBody["parties"]>[number];
type MortgageDetail = Transaction["schemas"]["CaseMortgageDetail"];
type LeaseDetail = Transaction["schemas"]["CaseLeaseDetail"];
type InheritanceDetail = Transaction["schemas"]["CaseInheritanceDetail"];

const TYPED: readonly CaseType[] = ["mortgage", "inheritance", "lease"];
const SUBJECT_ROLE: Readonly<Record<string, CasePartyRole>> = { mortgage: "mortgagor", lease: "lessor", inheritance: "heir" };
const COUNTER_ROLE: Readonly<Record<string, CasePartyRole>> = { mortgage: "mortgagee", lease: "lessee", inheritance: "decedent" };
const ALLOWED_ROLES: Readonly<Record<string, readonly CasePartyRole[]>> = {
  mortgage: ["mortgagor", "mortgagee", "co_owner", "delegate", "notary_office"],
  lease: ["lessor", "lessee", "co_owner", "delegate", "notary_office"],
  inheritance: ["decedent", "heir", "co_owner", "delegate", "notary_office"],
};

/** Lỗi nhóm ràng buộc cơ sở dữ liệu: 422 kèm error.reason nguyên văn (lý do giả lập, không dấu như trigger). */
function dbViolation(code: string, message: string, reason: string, details?: readonly { field: string; issue: string }[]) {
  return HttpResponse.json(
    {
      error: {
        code,
        message,
        reason,
        request_id: "gia-lap-msw",
        occurred_at: new Date().toISOString(),
        ...(details ? { details: [...details] } : {}),
      },
    },
    { status: 422 },
  );
}

/**
 * ?msw_share=invalid trên URL lúc mở trang: bước gửi luôn trả 422 CASE_INHERITANCE_SHARE_INVALID (giả lập CSDL chặn tổng
 * phần nhận dù giao diện thấy đủ). Đọc một lần khi nạp, vì các bước khai đổi chuỗi truy vấn.
 */
const SHARE_SCENARIO = typeof window !== "undefined" ? new URLSearchParams(window.location.search).get("msw_share") : null;
function shareScenario(): string | null {
  return SHARE_SCENARIO;
}

/** ?msw_fee_estimate=empty lúc mở trang: fee-estimate trả rỗng (giao diện ghi từng khoản bằng chữ). Đọc một lần khi nạp. */
let feeEstimateEmptyFlag = typeof window !== "undefined" ? new URLSearchParams(window.location.search).get("msw_fee_estimate") === "empty" : false;
export function setMockFeeEstimateEmpty(v: boolean): void {
  feeEstimateEmptyFlag = v;
}
function feeEstimateEmpty(): boolean {
  return feeEstimateEmptyFlag;
}

type FeeItem = Transaction["schemas"]["FeeItem"];
type FeePayerRole = Transaction["schemas"]["FeePayerRole"];
const PAYER: Readonly<Partial<Record<CaseType, FeePayerRole>>> = { gift: "donor", inheritance: "heir", mortgage: "mortgagor", lease: "lessor" };

/** Hai khoản theo BR-090; bên nộp là người khai hồ sơ (is_mine). Số tiền giả lập, không phải mức thật. */
function mockPlatformFees(d: Detail): FeeItem[] {
  const t = d.case_type ?? "gift";
  const payer = (d.parties ?? []).find((p) => p.is_me);
  const base = { payer_party_id: payer?.id, is_mine: true, payer_name: payer?.full_name, payer_role: PAYER[t] ?? "donor", status: "unpaid" as const, rate_desc: "Mức giả lập — chờ nghị quyết HĐND (CC-51)" };
  const reg: FeeItem =
    t === "mortgage"
      ? { ...base, id: newId("f1"), fee_type: "mortgage_registration_fee", name: "Phí đăng ký thế chấp", amount_vnd: 350_000 }
      : { ...base, id: newId("f1"), fee_type: "change_registration_fee", name: "Phí đăng ký biến động", amount_vnd: 350_000 };
  return [{ ...base, id: newId("f2"), fee_type: "appraisal_fee", name: "Phí thẩm định hồ sơ", amount_vnd: 500_000 }, reg];
}

const mask = (id: string) => `${id.slice(0, 4)}•••••${id.slice(-3)}`;
let partySeq = 0;
const newId = (prefix: string) => {
  partySeq += 1;
  return `${prefix}000000-0000-4000-8000-${String(partySeq).padStart(12, "0")}`;
};

function creatorParty(t: CaseType): CaseParty {
  return {
    id: newId("c1"),
    role: SUBJECT_ROLE[t] ?? "heir",
    party_kind: "citizen",
    full_name: MOCK_ME.full_name,
    national_id_masked: MOCK_ME.national_id_masked,
    vneid_verified: true,
    owner_match_status: "matched",
    share_pct: null,
    share_area_m2: null,
    is_me: true,
    is_minor: false,
    resides_abroad: null,
  };
}

/** Thửa di sản giả lập: người khai (người thừa kế) không đứng tên thửa này. */
const INHERITANCE_PARCEL_CODE = "119-GL-2018";

/** Số định danh giả lập của người đứng tên thửa di sản 119-GL-2018 (QT-C2a: khớp thì lập được hồ sơ, không thì 403). */
export const MOCK_DECEDENT_NATIONAL_ID = "092012345201";

function decedentParty(): CaseParty {
  return {
    id: newId("de"),
    role: "decedent",
    party_kind: "citizen",
    full_name: "Người để lại di sản (giả lập)",
    national_id_masked: mask(MOCK_DECEDENT_NATIONAL_ID),
    vneid_verified: false,
    owner_match_status: "matched",
    is_me: false,
    is_minor: null,
    resides_abroad: null,
  };
}

/** QT-C9f loại (b): dòng người lập hồ sơ và dòng decedent; vắng trong mảng parties thì giữ nguyên (T3.C3). */
function keptWhenAbsent(p: CaseParty): boolean {
  return p.is_me === true || p.role === "decedent";
}

/** QT-C9f loại (c): dòng *-detail đang trỏ tới, ngoài loại (b); vắng trong mảng thì 400 party_referenced. */
function referencedIds(d: Detail): Set<string> {
  const keep = new Set((d.parties ?? []).filter(keptWhenAbsent).map((p) => p.id));
  const refs = [d.mortgage_detail?.mortgagee_party_id, d.lease_detail?.lessee_party_id, d.inheritance_detail?.decedent_party_id];
  return new Set(refs.filter((x): x is string => Boolean(x) && !keep.has(x)));
}

type CreateBody = { is_partial?: boolean; partial_area_m2?: number | null; partial_description?: string | null; decedent_national_id?: string };

function newDraft(t: CaseType, parcelCode: string, body: CreateBody): Detail | Response {
  if (t === "inheritance" && !/^[0-9]{12}$/.test(body.decedent_national_id ?? "")) {
    return envelope(400, "VALIDATION_FAILED", "Thiếu số định danh của người để lại di sản.", [{ field: "decedent_national_id", issue: "required" }]);
  }
  if (t !== "inheritance" && body.decedent_national_id !== undefined) {
    return envelope(400, "VALIDATION_FAILED", "Chỉ hồ sơ thừa kế khai người để lại di sản.", [{ field: "decedent_national_id", issue: "not_allowed" }]);
  }
  // QT-C2a: không khớp người đứng tên thì 403 không kèm details (không cho dò ai đứng tên thửa nào).
  if (t === "inheritance" && (parcelCode !== INHERITANCE_PARCEL_CODE || body.decedent_national_id !== MOCK_DECEDENT_NATIONAL_ID)) {
    return HttpResponse.json(
      { error: { code: "PERMISSION_DENIED", message: "Bạn không có quyền thực hiện thao tác này.", request_id: "gia-lap-msw", occurred_at: new Date().toISOString() } },
      { status: 403 },
    );
  }
  const parcel = parcelForCode(parcelCode);
  const allowed = typedAllowed(parcelCode);
  if (!parcel || !allowed) return envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
  const row = allowed.allowed?.find((a) => a.case_type === t);
  if (!row?.allowed) {
    return dbViolation("CASE_TYPE_INCOMPATIBLE", row?.reason ?? "Hình thức không mở được trên thửa đất.", "case type incompatible (gia lap)");
  }
  if (body.is_partial && (!body.partial_area_m2 || !body.partial_description?.trim())) {
    return dbViolation("CASE_PARTIAL_SCOPE_UNDEFINED", "Cần nhập đủ diện tích và mô tả phần thửa đất.", "partial scope undefined (gia lap)");
  }
  if (row.requires_partial && !body.is_partial) {
    return dbViolation("CASE_PARTIAL_SCOPE_REQUIRED", "Cả hai hồ sơ trên thửa đất phải là hồ sơ một phần thửa đất.", "partial scope required (gia lap)");
  }
  if (body.is_partial && (body.partial_area_m2 ?? 0) > (allowed.remaining_partial_area_m2 ?? parcel.area_m2)) {
    return dbViolation("CASE_PARTIAL_AREA_EXCEEDED", "Tổng diện tích các phần đang giao dịch vượt diện tích thửa đất.", "partial area exceeded (gia lap)");
  }
  const seq = mockDraftStore.nextSeq();
  const code = `GL-HS-09${String(seq).padStart(2, "0")}`;
  return {
    id: `3e9c7f4b-0000-4000-8000-0000000009${String(seq).padStart(2, "0")}`,
    case_code: code,
    case_type: t,
    state: "draft",
    step_no: 1,
    parcel_code: parcel.parcel_code,
    address_display: parcel.address_text ?? "",
    declared_price_vnd: null,
    citizen_action_required: true,
    citizen_action_label: "Hoàn thiện và gửi hồ sơ",
    submitted_at: null,
    version: 1,
    is_partial: body.is_partial ?? false,
    partial_area_m2: body.is_partial ? (body.partial_area_m2 ?? null) : null,
    partial_description: body.is_partial ? (body.partial_description ?? null) : null,
    parcel,
    parties: t === "inheritance" ? [decedentParty(), creatorParty(t)] : [creatorParty(t)],
    documents: [],
    timeline: [],
    mortgage_detail: null,
    lease_detail: null,
    inheritance_detail: null,
    handling_agency: null,
    decision_anchor: null,
    reject_reason: null,
  } as Detail;
}

/** Bên giao dịch mới thêm (không có id). is_minor giả lập: số định danh tận cùng 945 là người chưa đủ 18 tuổi. */
function addedParty(p: PartyIn): CaseParty {
  const citizen = p.party_kind === "citizen";
  return {
    id: newId("b2"),
    role: p.role,
    party_kind: p.party_kind,
    // Như transaction-service: họ tên chờ đối chiếu Cơ sở dữ liệu quốc gia về dân cư (CẦN CHỐT: T2.6-PARTY-NAME).
    full_name: citizen ? "Chờ xác minh VNeID" : (p.full_name ?? "Chờ xác minh tổ chức"),
    national_id_masked: citizen && p.national_id ? mask(p.national_id) : null,
    vneid_verified: false,
    owner_match_status: "pending",
    share_pct: p.share_pct ?? null,
    share_area_m2: p.share_area_m2 ?? null,
    relation_to_subject: p.relation_to_subject ?? null,
    is_me: false,
    is_minor: citizen ? Boolean(p.national_id?.endsWith("945")) : null,
    resides_abroad: p.resides_abroad ?? null,
    tax_code: citizen ? null : (p.tax_code ?? null),
    representative_name: citizen ? null : (p.representative_name ?? null),
    head_office_address: citizen ? null : (p.head_office_address ?? null),
  };
}

/** Sửa tại chỗ dòng đã lưu theo id: chỉ trường gửi kèm; role, số định danh không đổi (QT-C9f). */
function editedParty(saved: CaseParty, p: PartyIn): CaseParty {
  const pick = <K extends keyof PartyIn>(k: K) => (k in p ? { [k]: p[k] ?? null } : {});
  return {
    ...saved,
    ...pick("share_pct"),
    ...pick("share_area_m2"),
    ...pick("relation_to_subject"),
    ...pick("resides_abroad"),
    ...(saved.party_kind === "organization" ? { ...pick("tax_code"), ...pick("representative_name"), ...pick("head_office_address"), ...pick("full_name") } : {}),
  };
}

const ORG_FIELDS = ["tax_code", "representative_name", "head_office_address"] as const;
const PARTY_EDITABLE = ["share_pct", "share_area_m2", "relation_to_subject", "resides_abroad"] as const;
const PARTY_KEY = ["id", "role", "party_kind"] as const;

/** Trường gửi kèm id mà dòng đã lưu không cho sửa (QT-C9f, QT-C2a; T3.C3). */
function savedRowIssue(saved: CaseParty, p: PartyIn): string | null {
  const keys = Object.keys(p);
  if (saved.role === "decedent") {
    return keys.some((k) => !(PARTY_KEY as readonly string[]).includes(k)) ? "decedent_managed_by_system" : null;
  }
  if (p.role !== saved.role || p.party_kind !== saved.party_kind || "national_id" in p) return "immutable";
  const editable: readonly string[] = saved.party_kind === "organization" ? [...PARTY_EDITABLE, ...ORG_FIELDS, "full_name"] : PARTY_EDITABLE;
  return keys.some((k) => !(PARTY_KEY as readonly string[]).includes(k) && !editable.includes(k)) ? "immutable" : null;
}

function partyIssues(d: Detail, parties: readonly PartyIn[]): { field: string; issue: string }[] {
  const allowed = ALLOWED_ROLES[d.case_type ?? ""] ?? [];
  const byId = new Map((d.parties ?? []).map((p) => [p.id, p]));
  const issues: { field: string; issue: string }[] = [];
  parties.forEach((p, i) => {
    const saved = p.id ? byId.get(p.id) : undefined;
    if (p.share_pct != null && p.share_area_m2 != null) issues.push({ field: `parties[${i}].share_pct`, issue: "exclusive_with_share_area_m2" });
    if (p.id && !saved) issues.push({ field: `parties[${i}].id`, issue: "not_found" });
    if (saved) {
      const issue = savedRowIssue(saved, p);
      if (issue) issues.push({ field: `parties[${i}]`, issue });
      return;
    }
    if (!allowed.includes(p.role) || p.role === "decedent") issues.push({ field: `parties[${i}].role`, issue: "role_not_allowed_for_case_type" });
    if (p.party_kind === "citizen" && !/^[0-9]{12}$/.test(p.national_id ?? "")) issues.push({ field: `parties[${i}].national_id`, issue: "required" });
    if (p.party_kind === "organization" && (!p.tax_code || !p.full_name)) issues.push({ field: `parties[${i}].full_name`, issue: "required" });
  });
  const sent = new Set(parties.map((p) => p.id).filter(Boolean));
  for (const id of referencedIds(d)) if (!sent.has(id)) issues.push({ field: "parties", issue: "party_referenced" });
  return issues;
}

/**
 * PATCH parties theo QT-C9f: có id giữ và sửa tại chỗ; không id thêm mới. Dòng đã lưu vắng trong mảng: dòng người lập hồ sơ
 * và dòng decedent giữ nguyên (loại b), dòng khác bị xoá (dòng *-detail đang trỏ tới đã bị chặn ở partyIssues).
 */
function applyParties(d: Detail, parties: readonly PartyIn[]): Detail | Response {
  const issues = partyIssues(d, parties);
  if (issues.length > 0) return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", issues);
  const byId = new Map((d.parties ?? []).map((p) => [p.id, p]));
  const sent = new Set(parties.map((p) => p.id).filter(Boolean));
  const absentKept = (d.parties ?? []).filter((p) => keptWhenAbsent(p) && !sent.has(p.id));
  const touched = parties.map((p) => {
    const saved = p.id ? byId.get(p.id) : undefined;
    return saved ? editedParty(saved, p) : addedParty(p);
  });
  return { ...d, parties: [...absentKept, ...touched] };
}

function staleVersion(request: Request, version: number | undefined) {
  return request.headers.get("If-Match") !== String(version ?? "")
    ? envelope(409, "CONFLICT_STALE_VERSION", "Hồ sơ đã được cập nhật ở nơi khác. Tải lại để xem bản mới nhất.")
    : null;
}

/** Trường chỉ đọc client gửi lên bị bỏ qua, liệt kê ở meta.ignored_fields (QT-MD5). */
const READ_ONLY_DETAIL_FIELDS = ["id", "case_id", "version", "registration_no", "registered_at", "release_document_no", "released_at", "land_term_end_date", "heir_share_total"];

function ignoredOf(body: object): string[] {
  return READ_ONLY_DETAIL_FIELDS.filter((k) => k in body);
}

function typedDraft(id: string, t: CaseType): Detail | Response {
  const d = mockDraftStore.get(id);
  if (!d) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
  if (d.state !== "draft") return envelope(409, "CASE_INVALID_TRANSITION", "Hồ sơ không còn ở trạng thái nháp.");
  if (d.case_type !== t) return envelope(400, "VALIDATION_FAILED", "Hình thức của hồ sơ không khớp.", [{ field: "case_type", issue: "mismatch" }]);
  return d;
}

function hasParty(d: Detail, id: string, role: CasePartyRole): boolean {
  return (d.parties ?? []).some((p) => p.id === id && p.role === role);
}

function heirTotalOk(d: Detail): boolean {
  const mode = d.inheritance_detail?.share_mode ?? "percentage";
  const heirs = (d.parties ?? []).filter((p) => p.role === "heir");
  if (mode === "percentage") return heirs.reduce((a, p) => a + Math.round((p.share_pct ?? 0) * 10_000), 0) === 1_000_000;
  return heirs.reduce((a, p) => a + Math.round((p.share_area_m2 ?? 0) * 100), 0) === Math.round((d.parcel?.area_m2 ?? 0) * 100);
}

function heirTotal(d: Detail, mode: "percentage" | "area"): number {
  const heirs = (d.parties ?? []).filter((p) => p.role === "heir");
  const units = heirs.reduce((a, p) => a + Math.round((mode === "percentage" ? (p.share_pct ?? 0) * 10_000 : (p.share_area_m2 ?? 0) * 100)), 0);
  return mode === "percentage" ? units / 10_000 : units / 100;
}

const catalogHandlers = [
  http.get(`${BASE}/transaction-type-compatibility`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json({ data: MOCK_COMPATIBILITY, meta: { total_items: 25, loaded_pairs: 25, matrix_is_symmetric: true } });
  }),
  http.get(`${BASE}/case-procedures`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const t = new URL(request.url).searchParams.get("case_type") as CaseType | null;
    if (!t || !["transfer", "gift", "mortgage", "inheritance", "lease"].includes(t)) {
      return envelope(400, "VALIDATION_FAILED", "Thiếu hình thức giao dịch.", [{ field: "case_type", issue: "required" }]);
    }
    return json({ data: mockProcedure(t) });
  }),
  http.get(`${BASE}/me/parcels/:code/allowed-case-types`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    // QT-ATC6 (T3.C3): chỉ chủ sử dụng đang đứng tên gọi được; thửa di sản của người thừa kế trả 403 không kèm details.
    if (String(params.code) === INHERITANCE_PARCEL_CODE) {
      return HttpResponse.json(
        { error: { code: "PERMISSION_DENIED", message: "Bạn không có quyền thực hiện thao tác này.", request_id: "gia-lap-msw", occurred_at: new Date().toISOString() } },
        { status: 403 },
      );
    }
    const data = typedAllowed(String(params.code));
    return data ? json({ data }) : envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
  }),
];

const caseHandlers = [
  http.post(`${BASE}/cases`, async ({ request }) => {
    const body = (await request.clone().json()) as CreateBody & { parcel_code: string; case_type: CaseType };
    if (!TYPED.includes(body.case_type)) return undefined;
    const r = await scenarioResponse(false);
    if (r) return r;
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
    const d = newDraft(body.case_type, body.parcel_code, body);
    if (d instanceof Response) return d;
    mockDraftStore.set(d);
    return HttpResponse.json({ data: d }, { status: 201 });
  }),
  http.patch(`${BASE}/cases/:id`, async ({ params, request }) => {
    const d = mockDraftStore.get(String(params.id));
    if (!d || !TYPED.includes(d.case_type ?? "transfer")) return undefined;
    const stale = staleVersion(request, d.version);
    if (stale) return stale;
    const body = (await request.json()) as PatchBody;
    let next: Detail = d;
    if (body.is_partial !== undefined) {
      if (body.is_partial && (!body.partial_area_m2 || !body.partial_description?.trim())) {
        return dbViolation("CASE_PARTIAL_SCOPE_UNDEFINED", "Cần nhập đủ diện tích và mô tả phần thửa đất.", "partial scope undefined (gia lap)");
      }
      const allowed = typedAllowed(d.parcel_code ?? "");
      const row = allowed?.allowed?.find((a) => a.case_type === d.case_type);
      if (row?.requires_partial && !body.is_partial) {
        return dbViolation("CASE_PARTIAL_SCOPE_REQUIRED", "Cả hai hồ sơ trên thửa đất phải là hồ sơ một phần thửa đất.", "partial scope required (gia lap)");
      }
      if (body.is_partial && (body.partial_area_m2 ?? 0) > (allowed?.remaining_partial_area_m2 ?? d.parcel?.area_m2 ?? 0)) {
        return dbViolation("CASE_PARTIAL_AREA_EXCEEDED", "Tổng diện tích các phần đang giao dịch vượt diện tích thửa đất.", "partial area exceeded (gia lap)");
      }
      next = { ...next, is_partial: body.is_partial, partial_area_m2: body.is_partial ? (body.partial_area_m2 ?? null) : null, partial_description: body.is_partial ? (body.partial_description ?? null) : null } as Detail;
    }
    if (body.publish_listing) return envelope(400, "VALIDATION_FAILED", "Chỉ hồ sơ chuyển nhượng được đăng tin.", [{ field: "publish_listing", issue: "transfer_only" }]);
    if (body.parties) {
      const applied = applyParties(next, body.parties);
      if (applied instanceof Response) return applied;
      next = applied;
    }
    next = { ...next, version: (d.version ?? 1) + 1 };
    mockDraftStore.set(next);
    return json({
      data: { id: d.id, state: "draft", declared_price_vnd: null, declared_price_per_m2: null, reference_price_vnd: null, price_deviation_pct: null, price_assessment: null, price_message: null, risk_flags: [], version: next.version },
    });
  }),
  http.put(`${BASE}/cases/:id/mortgage-detail`, async ({ params, request }) => {
    const d = typedDraft(String(params.id), "mortgage");
    if (d instanceof Response) return d;
    const stale = staleVersion(request, d.version);
    if (stale) return stale;
    const raw = (await request.json()) as MortgageDetail;
    const ignored = ignoredOf(raw);
    const b: MortgageDetail = { ...raw, registration_no: d.mortgage_detail?.registration_no ?? null, registered_at: d.mortgage_detail?.registered_at ?? null };
    if (!hasParty(d, b.mortgagee_party_id, "mortgagee")) {
      return envelope(400, "VALIDATION_FAILED", "Bên nhận thế chấp không thuộc hồ sơ.", [{ field: "mortgagee_party_id", issue: "not_a_mortgagee_of_case" }]);
    }
    if (!b.credit_institution_name?.trim() || !(b.secured_amount_vnd > 0) || !Number.isInteger(b.secured_amount_vnd)) {
      return envelope(400, "VALIDATION_FAILED", "Thiếu tên tổ chức tín dụng hoặc số tiền được bảo đảm.", [{ field: "secured_amount_vnd", issue: "positive_integer" }]);
    }
    if (b.term_to ? b.term_to <= b.term_from : !b.term_note?.trim()) {
      return envelope(400, "VALIDATION_FAILED", "Thời hạn thế chấp không hợp lệ.", [{ field: "term_to", issue: "invalid" }]);
    }
    const saved: MortgageDetail = { ...b, id: d.mortgage_detail?.id ?? newId("d3"), case_id: d.id, version: (d.mortgage_detail?.version ?? 0) + 1 };
    mockDraftStore.set({ ...d, mortgage_detail: saved, version: (d.version ?? 1) + 1 });
    return json({ data: saved, meta: { ignored_fields: ignored } });
  }),
  http.put(`${BASE}/cases/:id/lease-detail`, async ({ params, request }) => {
    const d = typedDraft(String(params.id), "lease");
    if (d instanceof Response) return d;
    const stale = staleVersion(request, d.version);
    if (stale) return stale;
    const b = (await request.json()) as LeaseDetail;
    const ignored = ignoredOf(b);
    if (!hasParty(d, b.lessee_party_id, "lessee")) {
      return envelope(400, "VALIDATION_FAILED", "Bên thuê không thuộc hồ sơ.", [{ field: "lessee_party_id", issue: "not_a_lessee_of_case" }]);
    }
    if (!(b.lease_to > b.lease_from)) return envelope(400, "VALIDATION_FAILED", "Ngày kết thúc thuê phải sau ngày bắt đầu.", [{ field: "lease_to", issue: "before_lease_from" }]);
    const termEnd = d.parcel?.term_type === "fixed_term" ? (d.parcel.term_end_date ?? null) : null;
    if (termEnd && b.lease_to > termEnd) {
      return dbViolation("CASE_LEASE_TERM_EXCEEDS_LAND_TERM", "Thời hạn cho thuê vượt thời hạn sử dụng đất còn lại.", "lease_to vuot term_end_date cua thua (gia lap)");
    }
    const saved: LeaseDetail = { ...b, id: d.lease_detail?.id ?? newId("d4"), case_id: d.id, land_term_end_date: termEnd, version: (d.lease_detail?.version ?? 0) + 1 };
    mockDraftStore.set({ ...d, lease_detail: saved, version: (d.version ?? 1) + 1 });
    return json({ data: saved, meta: { ignored_fields: ignored } });
  }),
  http.put(`${BASE}/cases/:id/inheritance-detail`, async ({ params, request }) => {
    const d = typedDraft(String(params.id), "inheritance");
    if (d instanceof Response) return d;
    const stale = staleVersion(request, d.version);
    if (stale) return stale;
    const b = (await request.json()) as InheritanceDetail;
    const ignored = ignoredOf(b);
    if (!hasParty(d, b.decedent_party_id, "decedent")) {
      return envelope(400, "VALIDATION_FAILED", "Người để lại di sản không thuộc hồ sơ.", [{ field: "decedent_party_id", issue: "not_a_decedent_of_case" }]);
    }
    if (b.basis === "will" && !b.will_document_no?.trim()) {
      return envelope(400, "VALIDATION_FAILED", "Thiếu số di chúc.", [{ field: "will_document_no", issue: "required_when_basis_will" }]);
    }
    const mode = b.share_mode ?? "percentage";
    const saved: InheritanceDetail = { ...b, share_mode: mode, id: d.inheritance_detail?.id ?? newId("d5"), case_id: d.id, heir_share_total: heirTotal(d, mode), version: (d.inheritance_detail?.version ?? 0) + 1 };
    mockDraftStore.set({ ...d, inheritance_detail: saved, version: (d.version ?? 1) + 1 });
    return json({ data: saved, meta: { ignored_fields: ignored } });
  }),
  // Kiểm tính đủ ở bước gửi (QT-C15a). Đủ thì trả undefined để handler T2.8 kiểm chữ ký và chuyển submitted.
  http.post(`${BASE}/cases/:id/submit`, async ({ params }) => {
    const d = mockDraftStore.get(String(params.id));
    if (!d || d.state !== "draft" || !TYPED.includes(d.case_type ?? "transfer")) return undefined;
    const t = d.case_type ?? "mortgage";
    const counter = COUNTER_ROLE[t] ?? "mortgagee";
    const roles = new Set((d.parties ?? []).map((p) => p.role));
    if (!roles.has(counter) || !roles.has(SUBJECT_ROLE[t] ?? "heir")) {
      return dbViolation("CASE_PARTY_ROLE_MISSING", "Hồ sơ còn thiếu bên tham gia bắt buộc theo hình thức giao dịch.", "party role missing (gia lap)", [{ field: "parties", issue: counter }]);
    }
    const detail = t === "mortgage" ? d.mortgage_detail : t === "lease" ? d.lease_detail : d.inheritance_detail;
    if (!detail) return dbViolation("CASE_TYPE_DETAIL_MISSING", "Hồ sơ còn thiếu thông tin chi tiết theo hình thức giao dịch.", "case type detail missing (gia lap)");
    if (t === "inheritance" && (shareScenario() === "invalid" || !heirTotalOk(d))) {
      return dbViolation("CASE_INHERITANCE_SHARE_INVALID", "Tổng phần nhận thừa kế của các bên chưa đúng.", "tong share_pct cua cac ben heir khac 100 (gia lap)");
    }
    return undefined;
  }),
  // Phí tạm tính của bốn hình thức không phải chuyển nhượng theo BR-090 (docs/01 mục 10.4): phí thẩm định cộng phí đăng ký
  // biến động (thế chấp: phí đăng ký thế chấp), bên nộp theo mặc định của bảng BR-090. Số tiền GIẢ LẬP: mức thật theo nghị
  // quyết Hội đồng nhân dân thành phố chưa có (CC-51). Hồ sơ chuyển nhượng để handler T2.8 trả.
  http.get(`${BASE}/cases/:id/fee-estimate`, async ({ params }) => {
    const d = mockDraftStore.find(String(params.id));
    if (!d || d.case_type === "transfer") return undefined;
    const r = await scenarioResponse(false);
    if (r) return r;
    const empty = feeEstimateEmpty();
    const items = empty ? [] : mockPlatformFees(d);
    const total = items.reduce((a, i) => a + (i.amount_vnd ?? 0), 0);
    return json({
      data: {
        ...MOCK_FEES,
        case_code: d.case_code,
        items,
        totals: { my_payable_vnd: total, my_paid_vnd: 0, other_party_payable_vnd: 0, all_parties_total_vnd: total },
        notice: empty
          ? "Hình thức này chưa có biểu tạm tính (giả lập)."
          : "Số tiền giả lập: mức phí theo nghị quyết của Hội đồng nhân dân thành phố chưa công bố. Khoản chính thức sinh khi hồ sơ tới bước đăng ký.",
      },
    });
  }),
];

export const submitTypeHandlers = [...catalogHandlers, ...caseHandlers];

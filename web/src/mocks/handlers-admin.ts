// Handler MSW cho cổng quản trị (T2.9), dựng theo đường dẫn và dạng phản hồi trong contracts/openapi.
// GET chịu kịch bản ?msw=; quyền mô phỏng theo bảng role_permission (?msw_role=), để thấy được
// trạng thái "không có quyền" — ví dụ quản trị hệ thống không đọc được hồ sơ nghiệp vụ.
import { http, HttpResponse } from "msw";
import {
  MOCK_ADDRESS_RESOLUTION,
  MOCK_ADMIN_CASES,
  MOCK_ADMIN_PARCELS,
  MOCK_AUDIT_ENTRIES,
  MOCK_AUDIT_SUMMARY,
  MOCK_BRANCHES,
  MOCK_CASE_FACETS,
  MOCK_INACTIVE_REJECT_REASONS,
  MOCK_LEDGER,
  MOCK_PROCESSING_TIME,
  MOCK_REJECT_REASONS,
  MOCK_RESTRICTION_META,
  MOCK_RESTRICTIONS,
  MOCK_REVIEW_OVERDUE_IDS,
  MOCK_ROLES,
  MOCK_SECURITY_ALERTS,
  MOCK_USERS,
  MOCK_VERIFY_QUEUE,
  MOCK_WORKLOAD,
  ROLE_PERMISSIONS,
  mockAssignableOfficers,
  mockAuditProof,
  MOCK_CURRENT_CERTIFICATE_ID,
  mockAdminParcelDetail,
  mockCaseDetail,
} from "./fixtures-admin";
import {
  concludeMockCondition,
  currentMockCase,
  currentMockVerification,
  getMockReceiveReplay,
  saveMockReceiveReplay,
  updateMockCase,
} from "./admin-case-state";
import { MOCK_DOCUMENT_TYPES } from "./fixtures-documents";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { mockOfficer } from "./fixtures";
import { withReviewDate } from "./handlers-access-review";
import { syncDecisionActorId } from "./handlers-integrations";
import { checkMockSignature, normalizeIfMatch } from "./handlers-signing";
import { getMockOfficerRole, isMockReceiveStale, isMockRejectReasonInactive } from "./scenario";

function denied(permission: string): Response | null {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission) ? null : envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
}

/** Kịch bản chung rồi kiểm quyền; trả Response nếu phải dừng. */
async function guard(permission: string): Promise<Response | null> {
  return (await scenarioResponse(true)) ?? denied(permission);
}

function page(total: number, pageNo: number, size: number) {
  return { page: pageNo, page_size: size, total_items: total, total_pages: total === 0 ? 0 : Math.ceil(total / size) };
}

function ipv4ToInt(s: string): number | null {
  const parts = s.split(".");
  if (parts.length !== 4) return null;
  return parts.reduce<number | null>((acc, x) => (acc === null || !/^\d{1,3}$/.test(x) ? null : acc * 256 + Number(x)), 0);
}

/** Mô phỏng audit_log.client_ip <<= giá trị: IPv4 theo CIDR, IPv6 so khớp đúng địa chỉ. */
function ipMatches(value: string | null, filter: string): boolean {
  if (!value) return false;
  const [addr = "", bits] = filter.split("/");
  const a = ipv4ToInt(addr);
  const v = ipv4ToInt(value);
  if (a === null || v === null) return value.toLowerCase() === addr.toLowerCase();
  const block = 2 ** (32 - (bits === undefined ? 32 : Number(bits)));
  return Math.floor(a / block) === Math.floor(v / block);
}

function findCase(caseId: string | readonly string[] | undefined) {
  return currentMockCase(caseId);
}

const STALE = () => envelope(409, "CONFLICT_STALE_VERSION", "Hồ sơ đã được cập nhật ở nơi khác. Tải lại để xem bản mới nhất.");

const RESULTS: readonly string[] = ["pass", "fail", "pending", "manual_check"];
const SOURCES: readonly string[] = ["ilis", "national_population_db", "ward_committee", "enforcement_agency", "court", "planning_db", "officer_manual"];
const CONDITIONS: readonly string[] = ["has_certificate", "no_dispute", "no_seizure", "within_term"];
const CLAUSE: Readonly<Record<string, string>> = {
  has_certificate: "Khoản 1 Điều 55",
  no_dispute: "Khoản 2 Điều 55",
  no_seizure: "Khoản 3 Điều 55",
  within_term: "Khoản 4 Điều 55",
};

const created = (data: unknown) => HttpResponse.json({ data }, { status: 201 });

/** Cán bộ đang đăng nhập theo vai trò giả lập, dùng làm người quyết định trong phản hồi. */
function me() {
  return { id: "2d8b6e3a-0000-4000-8000-000000000001", full_name: "Cán bộ giả lập", unit_name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" };
}

function officerById(officerId: string | undefined) {
  return MOCK_WORKLOAD.officers.find((o) => o.officer.id === officerId)?.officer ?? null;
}

function missingKey(request: Request): Response | null {
  return request.headers.get("Idempotency-Key") ? null : envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
}

export const adminHandlers = [
  // transaction-service
  http.get(`${BASE}/admin/cases`, async ({ request }) => {
    const r = await guard("case.list");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    const q = p.get("q");
    const states = p.getAll("state");
    const steps = p.getAll("step_no").map(Number);
    const units = p.getAll("admin_unit_code");
    const types = p.getAll("case_type");
    let rows = isEmpty() ? [] : MOCK_ADMIN_CASES.flatMap((c) => currentMockCase(c.id) ?? []);
    if (q) rows = rows.filter((c) => c.case_code?.includes(q) || c.parcel?.parcel_code?.includes(q));
    if (states.length) rows = rows.filter((c) => states.includes(c.state ?? ""));
    if (steps.length) rows = rows.filter((c) => steps.includes(c.step_no ?? 0));
    if (units.length) rows = rows.filter((c) => units.includes(c.parcel?.admin_unit?.code ?? ""));
    if (types.length) rows = rows.filter((c) => types.includes(c.case_type ?? ""));
    if (p.get("sla_breached") === "true") rows = rows.filter((c) => c.sla_breached);
    if (p.getAll("has_risk_flag").length) rows = rows.filter((c) => (c.risk_flags ?? []).length > 0);
    const officerId = p.get("officer_id");
    if (officerId === "unassigned") rows = rows.filter((c) => !c.assigned_officer);
    else if (officerId) rows = rows.filter((c) => c.assigned_officer?.id === officerId);
    const caseCode = p.get("case_code");
    if (caseCode) rows = rows.filter((c) => c.case_code === caseCode);
    const size = Number(p.get("page_size") ?? "20");
    return json({ data: rows, meta: { ...page(rows.length, 1, size), facets: isEmpty() ? {} : MOCK_CASE_FACETS } });
  }),
  http.get(`${BASE}/admin/cases/:id`, async ({ params }) => {
    const r = await guard("case.read");
    if (r) return r;
    const c = findCase(params.id);
    return c ? json({ data: mockCaseDetail(c) }) : envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn.");
  }),
  http.get(`${BASE}/admin/cases/:id/verification`, async ({ params }) => {
    const r = await guard("case.read");
    if (r) return r;
    const c = findCase(params.id);
    return c ? json({ data: currentMockVerification(c.id ?? "") }) : envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
  }),
  http.get(`${BASE}/admin/verifications`, async () => {
    const r = await guard("case.approve");
    if (r) return r;
    const rows = isEmpty() ? [] : MOCK_VERIFY_QUEUE;
    return json({ data: rows, meta: page(rows.length, 1, 50) });
  }),
  http.get(`${BASE}/admin/reject-reasons`, async () => {
    const r = await guard("case.reject");
    if (r) return r;
    return json({ data: MOCK_REJECT_REASONS, meta: page(MOCK_REJECT_REASONS.length, 1, 100) });
  }),
  http.post(`${BASE}/admin/cases/:id/reject`, async ({ params, request }) => {
    const d = denied("case.reject");
    if (d) return d;
    const body = (await request.json()) as Record<string, unknown>;
    // Thân đóng (additionalProperties: false): chỉ reject_reason_code + signature, không có lý do tự do.
    if (Object.keys(body).some((k) => k !== "reject_reason_code" && k !== "signature")) {
      return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu có trường không được phép.");
    }
    // QT-AC10a: mã lạ -> unknown, mẫu ngừng dùng -> inactive; kiểm trước chữ ký, không ghi gì.
    const required = (issue: "unknown" | "inactive") =>
      envelope(422, "CASE_REJECT_REASON_REQUIRED", "Phải chọn lý do từ chối theo mẫu đang hiệu lực.", [{ field: "reject_reason_code", issue }]);
    if (MOCK_INACTIVE_REJECT_REASONS.some((x) => x.code === body.reject_reason_code)) return required("inactive");
    const reason = MOCK_REJECT_REASONS.find((x) => x.code === body.reject_reason_code);
    if (!reason) return required("unknown");
    if (isMockRejectReasonInactive()) return required("inactive");
    const sig = checkMockSignature(request, body, { actionCode: "case.reject", targetType: "transaction_case", targetId: String(params.id), useIfMatch: true });
    if (sig) return sig;
    const c = findCase(params.id);
    return json({
      data: {
        case_code: c?.case_code, state: "rejected",
        reject_reason: { code: reason.code, name: reason.name, legal_basis: reason.legal_basis },
        appeal: { is_appealable: reason.is_appealable, appeal_days: reason.appeal_days, appeal_deadline_at: "2027-01-12T23:59:59+07:00" },
      },
    });
  }),
  http.post(`${BASE}/admin/cases/:id/approve`, async ({ params, request }) => {
    const d = denied("case.approve");
    if (d) return d;
    const body = (await request.json()) as Record<string, unknown>;
    const results = (body.verification_results ?? []) as { condition_code?: string; result?: string }[];
    if (CONDITIONS.some((code) => !results.some((r) => r.condition_code === code))) {
      return envelope(400, "VALIDATION_FAILED", "Phải gửi kết quả cho đủ bốn khoản Điều 55.", [{ field: "verification_results", issue: "incomplete" }]);
    }
    const failing = results.filter((r) => r.result !== "pass");
    if (failing.length > 0) {
      return envelope(422, "CASE_ARTICLE55_FAILED", "Còn khoản Điều 55 chưa đạt.", failing.map(() => ({ field: "condition_code", issue: "not_pass" })));
    }
    const sig = checkMockSignature(request, body, { actionCode: "case.approve", targetType: "transaction_case", targetId: String(params.id), useIfMatch: true });
    if (sig) return sig;
    const c = findCase(params.id);
    // If-Match là version hồ sơ (mục 1.8); sau một lần kết luận version đã tăng (QT-VD1) nên duyệt trên version cũ bị 409.
    if (c && normalizeIfMatch(request.headers.get("If-Match")) !== String(c.version)) return STALE();
    const dual = c?.id === MOCK_ADMIN_CASES[1]?.id;
    // QT-AC14: giá trị so ngưỡng theo hình thức; ngưỡng giả lập (two_level_approval_vnd).
    const basis = c?.case_type === "mortgage" ? "secured_amount" : c?.case_type === "lease" ? "total_rent" : c?.declared_price_vnd ? "declared_price" : "none";
    return json({
      data: {
        case_code: c?.case_code, state: dual ? "pending_leader_approval" : "published",
        message: dual ? "Giá trị giao dịch vượt ngưỡng, hồ sơ chuyển chờ lãnh đạo đơn vị duyệt thêm." : undefined,
        requires_two_level_approval: dual, threshold_vnd: 5_000_000_000,
        transaction_value_vnd: basis === "none" ? null : (c?.declared_price_vnd ?? null), transaction_value_basis: basis,
      },
    });
  }),
  http.post(`${BASE}/admin/cases/:id/leader-approve`, async ({ params, request }) => {
    const d = denied("case.approve.dual");
    if (d) return d;
    const body = (await request.json()) as Record<string, unknown>;
    const actionCode = body.decision === "reject" ? "case.leader_reject" : "case.leader_approve";
    const sig = checkMockSignature(request, body, { actionCode, targetType: "transaction_case", targetId: String(params.id), useIfMatch: true });
    return sig ?? json({ data: { state: "published" } });
  }),
  http.post(`${BASE}/admin/cases/:id/request-supplement`, async () => denied("case.request_supplement") ?? json({ data: { state: "awaiting_supplement", due_at: "2026-12-28T23:59:59+07:00" } })),
  http.post(`${BASE}/admin/cases/:id/suspend`, async () => denied("case.suspend") ?? json({ data: { state: "suspended" } })),
  http.get(`${BASE}/admin/workload`, async () => {
    const r = await guard("case.bulk_assign");
    if (r) return r;
    return json({ data: isEmpty() ? { officers: [], steps: [], computed_at: MOCK_WORKLOAD.computed_at } : MOCK_WORKLOAD });
  }),
  http.post(`${BASE}/admin/cases/:id/verification/claim`, async ({ params, request }) => {
    const d = denied("case.verify.claim");
    if (d) return d;
    const c = findCase(params.id);
    if (!c) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
    if (request.headers.get("If-Match") !== String(c.version)) return envelope(409, "CONFLICT_STALE_VERSION", "Hồ sơ đã được cập nhật ở nơi khác. Tải lại để xem bản mới nhất.");
    if (c.state !== "received") return envelope(422, "CASE_INVALID_TRANSITION", "Hồ sơ không ở trạng thái chờ nhận xử lý.");
    updateMockCase(c.id ?? "", { state: "verifying", step_no: 3, version: (c.version ?? 1) + 1, assigned_officer: me() });
    return json({ data: { case_code: c.case_code, state: "verifying", version: (c.version ?? 1) + 1, assignment: { officer: me(), role_code: "verification_officer", assignment_reason: "manual", assigned_at: new Date().toISOString() } } });
  }),
  // Tiếp nhận hồ sơ (bước 2, docs/07 A-03, CC-195): If-Match, thân tuỳ chọn { note }, submitted -> received.
  // Idempotency-Key tuỳ chọn (QT-RC1): cùng khoá cùng thân trả lại kết quả lần đầu kèm Idempotent-Replay: true; cùng khoá
  // khác thân 409 IDEMPOTENCY_KEY_REUSED; không có khoá thì không lỗi.
  http.post(`${BASE}/admin/cases/:id/receive`, async ({ params, request }) => {
    const d = denied("case.intake");
    if (d) return d;
    const c = findCase(params.id);
    if (!c?.id) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn.");
    const key = request.headers.get("Idempotency-Key");
    const fingerprint = `${c.id}|${request.headers.get("If-Match") ?? ""}|${await request.text()}`;
    const replay = key ? getMockReceiveReplay(key) : undefined;
    if (replay) {
      if (replay.fingerprint !== fingerprint) return envelope(409, "IDEMPOTENCY_KEY_REUSED", "Khoá chống xử lý trùng đã dùng cho một yêu cầu khác.");
      return HttpResponse.json({ data: replay.data }, { headers: { "Idempotent-Replay": "true" } });
    }
    if (isMockReceiveStale() || request.headers.get("If-Match") !== String(c.version)) return STALE();
    if (c.state !== "submitted") return envelope(422, "CASE_INVALID_TRANSITION", "Hồ sơ không ở trạng thái chờ tiếp nhận.");
    const next = updateMockCase(c.id, { state: "received", step_no: 2, version: (c.version ?? 1) + 1, current_step_due_at: "2026-12-18T17:00:00+07:00" });
    const data = {
      id: next?.id, case_code: next?.case_code, state: next?.state, step_no: next?.step_no,
      current_step_due_at: next?.current_step_due_at, sla_paused: false, audit_log_id: crypto.randomUUID(), version: next?.version,
    };
    if (key) saveMockReceiveReplay(key, { fingerprint, data });
    return json({ data });
  }),
  // Bước 7 (QT-F14): contract_signing -> registering; If-Match, Idempotency-Key; thân { note? }, không ký số.
  http.post(`${BASE}/admin/cases/:id/start-registration`, async ({ params, request }) => {
    const d = denied("case.register");
    if (d) return d;
    const c = findCase(params.id);
    if (!c?.id) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn.");
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
    if (normalizeIfMatch(request.headers.get("If-Match")) !== String(c.version)) return STALE();
    const body = (await request.json().catch(() => ({}))) as Record<string, unknown>;
    if (Object.keys(body).some((k) => k !== "note")) return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu có trường không được phép.");
    if (c.state !== "contract_signing") return envelope(422, "CASE_INVALID_TRANSITION", "Hồ sơ không ở bước ký hợp đồng.");
    const next = updateMockCase(c.id, { state: "registering", step_no: 7, version: (c.version ?? 1) + 1 });
    return json({ data: { case_id: next?.id, case_code: next?.case_code, state: "registering", completed_at: null, new_certificate_id: null, version: next?.version } });
  }),
  // Bước 7 (QT-F15): registering -> completed; ký số case.complete_registration; new_certificate_id theo hình thức.
  http.post(`${BASE}/admin/cases/:id/complete-registration`, async ({ params, request }) => {
    const d = denied("case.register");
    if (d) return d;
    const c = findCase(params.id);
    if (!c?.id) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn.");
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
    if (normalizeIfMatch(request.headers.get("If-Match")) !== String(c.version)) return STALE();
    const body = (await request.json()) as Record<string, unknown>;
    if (Object.keys(body).some((k) => !["new_certificate_id", "registration_no", "note", "signature"].includes(k))) {
      return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu có trường không được phép.");
    }
    const needsCert = c.case_type === "transfer" || c.case_type === "gift" || c.case_type === "inheritance";
    if (needsCert !== (typeof body.new_certificate_id === "string")) {
      return envelope(400, "VALIDATION_FAILED", "new_certificate_id không khớp hình thức giao dịch.", [{ field: "new_certificate_id", issue: needsCert ? "required" : "not_allowed" }]);
    }
    // QT-F15: registration_no bắt buộc với thế chấp, hình thức khác gửi thì 400 (T3.C2).
    const isMortgage = c.case_type === "mortgage";
    const regNo = body.registration_no;
    if (isMortgage ? typeof regNo !== "string" || regNo.trim() === "" || regNo.length > 100 : regNo !== undefined && regNo !== null) {
      return envelope(400, "VALIDATION_FAILED", "registration_no không khớp hình thức giao dịch.", [{ field: "registration_no", issue: isMortgage ? "required" : "not_allowed" }]);
    }
    if (c.state !== "registering") return envelope(422, "CASE_INVALID_TRANSITION", "Hồ sơ không ở bước đăng ký biến động.");
    // QT-F15a: Giấy chứng nhận của chính thửa, đã cấp, khác Giấy chứng nhận lúc lập hồ sơ (current_certificate_id, T3.C3).
    if (needsCert) {
      const parcelId = mockCaseDetail(c).parcel_detail?.id ?? "";
      const cert = (mockAdminParcelDetail(parcelId).certificates ?? []).find((x) => x.id === body.new_certificate_id);
      const issue = !cert
        ? "not_found"
        : cert.id === MOCK_CURRENT_CERTIFICATE_ID
          ? "same_as_current"
          : cert.status !== "issued"
            ? "not_issued"
            : null;
      if (issue) return envelope(422, "CASE_INVALID_TRANSITION", "Giấy chứng nhận mới không hợp lệ.", [{ field: "new_certificate_id", issue }]);
    }
    const sig = checkMockSignature(request, body, { actionCode: "case.complete_registration", targetType: "transaction_case", targetId: c.id, useIfMatch: true });
    if (sig) return sig;
    const completedAt = new Date().toISOString();
    const next = updateMockCase(c.id, { state: "completed", step_no: 8, version: (c.version ?? 1) + 1 });
    return json({
      data: { case_id: next?.id, case_code: next?.case_code, state: "completed", completed_at: completedAt, new_certificate_id: (body.new_certificate_id as string | undefined) ?? null, version: next?.version },
    });
  }),
  // Kết luận chính thức một khoản Điều 55 (case.eligibility.decide). If-Match bắt buộc là version của hồ sơ (QT-VD1):
  // thiếu 400 issue required, sai dạng 400 issue invalid_format, lệch 409; thành công tăng version, trả ETag mới.
  http.patch(`${BASE}/admin/cases/:id/verification/:code`, async ({ params, request }) => {
    const d = denied("case.eligibility.decide");
    if (d) return d;
    const c = findCase(params.id);
    if (!c?.id) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn.");
    const code = String(params.code);
    if (!CONDITIONS.includes(code)) return envelope(400, "VALIDATION_FAILED", "Mã điều kiện không hợp lệ.", [{ field: "condition_code", issue: "invalid" }]);
    const ifMatch = normalizeIfMatch(request.headers.get("If-Match"));
    if (ifMatch === null) return envelope(400, "VALIDATION_FAILED", "Thiếu If-Match.", [{ field: "If-Match", issue: "required" }]);
    if (!/^\d+$/.test(ifMatch)) return envelope(400, "VALIDATION_FAILED", "If-Match sai dạng.", [{ field: "If-Match", issue: "invalid_format" }]);
    if (ifMatch !== String(c.version)) return STALE();
    if (c.state !== "verifying") return envelope(422, "CASE_INVALID_TRANSITION", "Hồ sơ không ở bước xác thực pháp lý.");
    const body = (await request.json()) as Record<string, unknown>;
    const bad = [
      ...(typeof body.result === "string" && RESULTS.includes(body.result) ? [] : [{ field: "result", issue: "invalid" }]),
      ...(typeof body.data_source === "string" && SOURCES.includes(body.data_source) ? [] : [{ field: "data_source", issue: "invalid" }]),
    ];
    if (bad.length > 0) return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", bad);
    const check = concludeMockCondition(c.id, {
      id: crypto.randomUUID(),
      condition_code: code as "has_certificate",
      legal_clause: CLAUSE[code],
      result: body.result as "pass",
      data_source: body.data_source as "officer_manual",
      source_reference: typeof body.source_reference === "string" ? body.source_reference : null,
      evidence_note: typeof body.evidence_note === "string" ? body.evidence_note : null,
      related_restriction_id: null,
      checked_by: me(),
      checked_at: new Date().toISOString(),
      is_preliminary: false,
      version: 1,
    });
    const version = (c.version ?? 1) + 1;
    updateMockCase(c.id, { version });
    return HttpResponse.json({ data: check }, { headers: { ETag: `"${version}"` } });
  }),
  http.get(`${BASE}/admin/cases/:id/assignable-officers`, async ({ params, request }) => {
    const r = await guard("case.reassign");
    if (r) return r;
    if (!findCase(params.id)) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
    return json({ data: isEmpty() ? [] : mockAssignableOfficers(new URL(request.url).searchParams.get("role_code")) });
  }),
  http.post(`${BASE}/admin/cases/:id/assign`, async ({ params, request }) => {
    const d = denied("case.reassign");
    if (d) return d;
    if (!findCase(params.id)) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
    const body = (await request.json()) as { officer_id?: string; role_code?: string; assignment_reason?: string };
    const officer = officerById(body.officer_id);
    if (!officer) return envelope(422, "UNPROCESSABLE", "Cán bộ không thuộc danh sách phân công được.");
    return created({ id: crypto.randomUUID(), officer, role_code: body.role_code, assignment_reason: body.assignment_reason, assigned_by: me(), assigned_at: new Date().toISOString() });
  }),
  http.post(`${BASE}/admin/cases/:id/notes`, async ({ params, request }) => {
    const d = denied("case.internal_note");
    if (d) return d;
    if (!findCase(params.id)) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
    const body = (await request.json()) as { text?: string; visibility?: string };
    if (!body.text?.trim()) return envelope(400, "VALIDATION_FAILED", "Nội dung ghi chú trống.");
    return created({ id: crypto.randomUUID(), action_code: "case.note", actor_kind: "officer", actor_label: me().full_name, reason_text: body.text, is_internal_note: body.visibility !== "citizen", occurred_at: new Date().toISOString() });
  }),
  http.post(`${BASE}/admin/cases/bulk-assign`, async ({ request }) => {
    const d = denied("case.bulk_assign");
    if (d) return d;
    const body = (await request.json()) as { case_ids?: string[]; officer_id?: string; role_code?: string };
    const officer = officerById(body.officer_id);
    if (!officer) return envelope(422, "UNPROCESSABLE", "Cán bộ không thuộc danh sách phân công được.");
    const ids = body.case_ids ?? [];
    const closed = (caseId: string) => findCase(caseId)?.state === "completed";
    return json({
      data: {
        assigned: ids.filter((x) => !closed(x)).map((x) => ({ id: crypto.randomUUID(), officer, role_code: body.role_code, assignment_reason: "manual", assigned_at: new Date().toISOString(), case_id: x })),
        skipped: ids.filter(closed).map((x) => ({ case_id: x, error_code: "CASE_INVALID_TRANSITION" })),
      },
    });
  }),
  http.post(`${BASE}/admin/workload/rebalance`, async ({ request }) => {
    const d = denied("case.bulk_assign");
    if (d) return d;
    const body = (await request.json()) as { moves?: { case_id: string; to_officer_id: string }[] };
    const moves = body.moves ?? [];
    if (moves.length === 0) return envelope(400, "VALIDATION_FAILED", "Chưa chọn hồ sơ cần chuyển.");
    return json({
      data: {
        assigned: moves.map((m) => ({ id: crypto.randomUUID(), officer: officerById(m.to_officer_id) ?? undefined, assignment_reason: "auto_rebalance", assigned_at: new Date().toISOString() })),
        skipped: [],
      },
    });
  }),
  // reporting-service
  http.get(`${BASE}/admin/reports/processing-time`, async () => {
    const r = await guard("report.read");
    if (r) return r;
    return json({ data: isEmpty() ? { steps: [] } : MOCK_PROCESSING_TIME });
  }),
  // document-service
  http.get(`${BASE}/admin/document-types`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    return json({ data: MOCK_DOCUMENT_TYPES });
  }),
  // land-parcel-service
  http.get(`${BASE}/admin/restrictions`, async ({ request }) => {
    const r = await guard("parcel.read");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    let rows = isEmpty() ? [] : [...MOCK_RESTRICTIONS];
    const types = p.getAll("restriction_type");
    const statuses = p.getAll("status");
    const sources = p.getAll("source");
    if (types.length) rows = rows.filter((x) => types.includes(x.restriction_type));
    if (statuses.length) rows = rows.filter((x) => statuses.includes(x.status));
    if (sources.length) rows = rows.filter((x) => sources.includes(x.source));
    if (p.get("parcel_code")) rows = rows.filter((x) => x.parcel?.parcel_code?.includes(p.get("parcel_code") ?? ""));
    const docNo = p.get("document_no");
    if (docNo) rows = rows.filter((x) => (x.document_no ?? "").toLowerCase().includes(docNo.toLowerCase()));
    if (p.get("expiring_within_days")) rows = rows.filter((x) => x.status === "expiring");
    const size = Number(p.get("page_size") ?? "20");
    return json({ data: rows.slice(0, size), meta: { ...page(rows.length, 1, size), ...(isEmpty() ? {} : MOCK_RESTRICTION_META) } });
  }),
  http.post(`${BASE}/admin/restrictions`, async () => {
    const d = denied("restriction.create");
    if (d) return d;
    return json({ data: { ...MOCK_RESTRICTIONS[0], document_no: "VB GL-MOI", side_effects: { parcel_trade_status_set_to: "restricted", suspended_cases: ["GL-HS-2026-0001"] } } });
  }),
  http.post(`${BASE}/admin/restrictions/:id/release`, async ({ params, request }) => {
    const d = denied("restriction.release");
    if (d) return d;
    const body = (await request.json()) as Record<string, unknown>;
    const sig = checkMockSignature(request, body, { actionCode: "restriction.release", targetType: "parcel_restriction", targetId: String(params.id), useIfMatch: true });
    if (sig) return sig;
    const x = MOCK_RESTRICTIONS.find((y) => y.id === params.id);
    return json({ data: { ...x, status: "released" } });
  }),
  http.get(`${BASE}/admin/parcels/address-resolution`, async ({ request }) => {
    const r = await guard("parcel.read");
    if (r) return r;
    if (isEmpty()) return json({ data: { items: [], count_by_status: {} }, meta: page(0, 1, 20) });
    const status = new URL(request.url).searchParams.get("address_resolution_status");
    const size = Number(new URL(request.url).searchParams.get("page_size") ?? "20");
    const items = MOCK_ADDRESS_RESOLUTION.items.filter((x) => !status || x.address_resolution_status === status);
    return json({ data: { items: items.slice(0, size), count_by_status: MOCK_ADDRESS_RESOLUTION.count_by_status }, meta: page(items.length, 1, size) });
  }),
  http.get(`${BASE}/admin/parcels`, async ({ request }) => {
    const r = await guard("parcel.read");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    let rows = isEmpty() ? [] : [...MOCK_ADMIN_PARCELS];
    const sync = p.getAll("sync_status");
    const units = p.getAll("admin_unit_code");
    if (sync.length) rows = rows.filter((x) => sync.includes(x.sync_status));
    if (units.length) rows = rows.filter((x) => units.includes(x.admin_unit?.code ?? ""));
    if (p.get("q")) rows = rows.filter((x) => x.parcel_code.includes(p.get("q") ?? ""));
    const size = Number(p.get("page_size") ?? "20");
    return json({ data: rows.slice(0, size), meta: page(rows.length, 1, size) });
  }),
  http.get(`${BASE}/admin/parcels/:id`, async ({ params }) => {
    const r = await guard("parcel.read");
    if (r) return r;
    return json({ data: mockAdminParcelDetail(String(params.id)) });
  }),
  http.post(`${BASE}/admin/parcels/:id/resync`, async () => denied("parcel.sync.trigger") ?? json({ data: { sync_status: "syncing" } })),
  http.post(`${BASE}/admin/parcels/:id/confirm-admin-unit`, async () => denied("parcel.admin_unit.resolve") ?? json({ data: { address_resolution_status: "confirmed" } })),
  // blockchain-service
  http.get(`${BASE}/admin/audit-logs`, async ({ request }) => {
    const r = await guard("audit.read");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    const cats = p.getAll("category");
    let rows = isEmpty() ? [] : [...MOCK_AUDIT_ENTRIES];
    if (cats.length) rows = rows.filter((x) => cats.includes(x.category ?? ""));
    const network = p.get("network");
    if (network) rows = rows.filter((x) => x.anchor?.network === network);
    const anchorStatus = p.get("anchor_status");
    if (anchorStatus) rows = rows.filter((x) => x.anchor_status === anchorStatus);
    // Bộ lọc T2.C5: target_label khớp đúng không phân biệt hoa thường; actor_kind; client_ip (IP hoặc CIDR IPv4).
    const target = p.get("target_label");
    if (target) rows = rows.filter((x) => (x.target_label ?? "").toLowerCase() === target.toLowerCase());
    const actor = p.get("actor_kind");
    if (actor) rows = rows.filter((x) => x.actor_kind === actor);
    const ip = p.get("client_ip");
    if (ip) rows = rows.filter((x) => ipMatches(x.client_ip ?? null, ip));
    const limit = Number(p.get("limit") ?? "50");
    return json({ data: rows.slice(0, limit), meta: { limit, next_cursor: null } });
  }),
  http.get(`${BASE}/admin/audit-logs/:id/proof`, async ({ params }) => {
    // Mã quyền theo docs/04 mục 3.13 (task T2.C8): audit.read, hoặc audit.read_own với dòng của chính người gọi.
    // Có audit.read_own mà dòng là của cán bộ khác: 404 NOT_FOUND (không lộ dòng có tồn tại hay không).
    const s = await scenarioResponse(true);
    if (s) return s;
    const perms = ROLE_PERMISSIONS[getMockOfficerRole()];
    const auditLogId = String(params.id);
    if (!perms.includes("audit.read")) {
      if (!perms.includes("audit.read_own")) return envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
      if (syncDecisionActorId(auditLogId) !== mockOfficer(getMockOfficerRole()).id) return envelope(404, "NOT_FOUND", "Không tìm thấy đối tượng.");
    }
    const proof = mockAuditProof(auditLogId);
    return proof ? json({ data: proof }) : envelope(404, "LEDGER_RECORD_NOT_APPLICABLE", "Bản ghi này không thuộc diện ghi mốc lên sổ cái.");
  }),
  http.get(`${BASE}/admin/audit-logs/summary`, async () => {
    const r = await guard("audit.read");
    if (r) return r;
    return json({ data: isEmpty() ? { ...MOCK_AUDIT_SUMMARY, event_count: 0, failed_login_count: 0, anomaly_alert_count: 0, sensitive_action_count: 0 } : MOCK_AUDIT_SUMMARY });
  }),
  http.get(`${BASE}/admin/audit-logs/security-alerts`, async ({ request }) => {
    const r = await guard("security.alert.read");
    if (r) return r;
    const reviewed = new URL(request.url).searchParams.get("reviewed");
    let rows = isEmpty() ? [] : [...MOCK_SECURITY_ALERTS];
    if (reviewed === "true") rows = rows.filter((x) => x.review);
    if (reviewed === "false") rows = rows.filter((x) => !x.review);
    return json({ data: rows, meta: { limit: 20, next_cursor: null } });
  }),
  http.post(`${BASE}/admin/audit-logs/security-alerts/:id/acknowledge`, async ({ params, request }) => {
    const d = denied("security.alert.read");
    if (d) return d;
    const alert = MOCK_SECURITY_ALERTS.find((x) => x.id === params.id);
    if (!alert) return envelope(404, "NOT_FOUND", "Không tìm thấy cảnh báo.");
    if (alert.review) return envelope(409, "CONFLICT", "Cảnh báo đã được ghi nhận.");
    const body = (await request.json()) as { outcome?: "false_positive" | "handled" | "escalated"; note?: string };
    if (!body.outcome || (body.note ?? "").trim().length < 10) return envelope(400, "VALIDATION_FAILED", "Cần chọn kết luận và ghi chú tối thiểu 10 ký tự.");
    return json({ data: { ...alert, review: { reviewed_by: me(), reviewed_at: new Date().toISOString(), outcome: body.outcome, note: body.note } } });
  }),
  // POST /admin/audit-logs/export không giả lập: tuyến chưa mở tới khi chốt CC-180 (giao diện ẩn nút).
  http.get(`${BASE}/admin/ledger/status`, async () => {
    const r = await guard("audit.read");
    if (r) return r;
    return json({ data: MOCK_LEDGER });
  }),
  // identity-service
  http.get(`${BASE}/admin/users`, async ({ request }) => {
    const r = await guard("user.list");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    const size = Number(p.get("page_size") ?? "20");
    const all = isEmpty() ? [] : MOCK_USERS.map(withReviewDate);
    const q = (p.get("q") ?? "").toLowerCase();
    const statuses = p.getAll("account_status");
    const roles = p.getAll("role_code");
    const branch = p.get("registry_branch_id");
    let rows = all;
    if (q) rows = rows.filter((u) => [u.full_name, u.username].some((v) => (v ?? "").toLowerCase().includes(q)));
    if (statuses.length) rows = rows.filter((u) => statuses.includes(u.account_status ?? ""));
    if (roles.length) rows = rows.filter((u) => (u.roles ?? []).some((x) => roles.includes(x)));
    if (branch) rows = rows.filter((u) => u.registry_branch?.id === branch);
    if (p.get("access_review_overdue") === "true") rows = rows.filter((u) => MOCK_REVIEW_OVERDUE_IDS.includes(u.id ?? ""));
    // status_counts và access_review_overdue_count đếm trong phạm vi người gọi, không theo bộ lọc.
    const statusCounts: Record<string, number> = {};
    for (const u of all) if (u.account_status) statusCounts[u.account_status] = (statusCounts[u.account_status] ?? 0) + 1;
    const overdue = all.filter((u) => MOCK_REVIEW_OVERDUE_IDS.includes(u.id ?? "")).length;
    return json({ data: rows.slice(0, size), meta: { ...page(rows.length, 1, size), status_counts: statusCounts, access_review_overdue_count: overdue } });
  }),
  http.post(`${BASE}/admin/users`, async ({ request }) => {
    const d = denied("user.manage") ?? missingKey(request);
    if (d) return d;
    const body = (await request.json()) as { username?: string; full_name?: string; unit_name?: string; roles?: string[]; reason?: string };
    if (!body.username || !body.full_name || !body.roles?.length || !body.reason?.trim()) return envelope(400, "VALIDATION_FAILED", "Thiếu trường bắt buộc.");
    if (MOCK_USERS.some((u) => u.username === body.username)) return envelope(409, "CONFLICT", "Tên đăng nhập đã tồn tại.");
    return created({
      id: crypto.randomUUID(), username: body.username, full_name: body.full_name, unit_name: body.unit_name, roles: body.roles, account_status: "active",
      one_time_password: "GiaLap-Mk-0001", one_time_password_expires_at: new Date(Date.now() + 24 * 3600 * 1000).toISOString(),
      must_change_on_first_login: true, one_time_password_redelivered: false,
    });
  }),
  http.get(`${BASE}/admin/registry-branches`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    return json({ data: MOCK_BRANCHES });
  }),
  http.get(`${BASE}/admin/roles`, async () => {
    const r = await guard("user.list");
    if (r) return r;
    return json({ data: isEmpty() ? [] : MOCK_ROLES, meta: page(MOCK_ROLES.length, 1, 50) });
  }),
];

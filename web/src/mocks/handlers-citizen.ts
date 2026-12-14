// Handler MSW cho tám màn cổng công dân (T2.8). Dựng theo contracts/openapi (đường dẫn, dạng phản hồi, ErrorEnvelope).
// Hồ sơ nháp tạo trong phiên giả lập giữ trong bộ nhớ của trình duyệt, mất khi tải lại trang.
import { http, HttpResponse } from "msw";
import type { components as Transaction } from "@/api/generated/transaction-service";
import {
  CITIZEN_CASES,
  MOCK_COMPLAINTS,
  MOCK_CONSENTS,
  MOCK_DELEGATIONS,
  MOCK_ME,
  MOCK_PARCELS,
  MOCK_SESSIONS,
  MOCK_PRECHECK,
  MOCK_PRIVACY_REQUESTS,
  MOCK_FEES,
  mockAllowedCaseTypes,
  mockCaseDetail,
  mockJwt,
  mockVerification,
} from "./fixtures-citizen";
import { MOCK_DOCUMENT_TYPES } from "./fixtures-documents";
import { MOCK_LISTINGS } from "./fixtures-public";
import { BASE, envelope, isEmpty, json, pageMeta, scenarioResponse } from "./respond";
import { checkMockSignature } from "./handlers-signing";

/** Hồ sơ giả lập đã tiếp nhận nhưng giấy tiếp nhận chưa sinh (G2, V2 lần 3). */
const RECEIPT_NOT_GENERATED: readonly string[] = ["GL-HS-0002"];

type CitizenCaseSummary = Transaction["schemas"]["CitizenCaseSummary"];
type CitizenCaseDetail = Transaction["schemas"]["CitizenCaseDetail"];
type CaseDocument = Transaction["schemas"]["CaseDocument"];
type CaseType = Transaction["schemas"]["CaseType"];

const drafts = new Map<string, CitizenCaseDetail>();
let draftSeq = 0;

function list(params: URLSearchParams, key: string): string[] {
  return params.getAll(key).flatMap((v) => v.split(",")).filter(Boolean);
}

function allCases(): CitizenCaseSummary[] {
  return [...drafts.values(), ...CITIZEN_CASES];
}

function findDetail(id: string): CitizenCaseDetail | null {
  const draft = drafts.get(id);
  if (draft) return draft;
  const summary = CITIZEN_CASES.find((c) => c.id === id);
  if (!summary) return null;
  return mockCaseDetail(summary, MOCK_PARCELS.find((p) => p.parcel_code === summary.parcel_code));
}

const notFound = () => envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");

function paged<T>(rows: readonly T[], params: URLSearchParams) {
  const pageSize = Number(params.get("page_size") ?? "20") || 20;
  const page = Number(params.get("page") ?? "1") || 1;
  const start = (page - 1) * pageSize;
  return {
    data: rows.slice(start, start + pageSize),
    meta: { ...pageMeta(rows.length, pageSize), page, total_pages: Math.ceil(rows.length / pageSize) },
  };
}

const identityHandlers = [
  // Bước quay về từ VNeID: mã "cong-dan-moi" giả lập công dân chưa hoàn thiện hồ sơ; "muc-1" giả lập định danh mức 1.
  http.post(`${BASE}/auth/vneid/callback`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const body = (await request.json()) as { code?: string };
    if (body.code === "muc-1") {
      return envelope(403, "AUTH_IDENTITY_LEVEL_INSUFFICIENT", "Thao tác này cần tài khoản định danh điện tử VNeID mức 2.");
    }
    const fresh = body.code === "cong-dan-moi";
    return json({
      data: {
        access_token: mockJwt(),
        refresh_token: "gia-lap-refresh",
        token_type: "Bearer",
        expires_in: 900,
        requires_onboarding: fresh,
        citizen: { ...MOCK_ME, onboarding_completed_at: fresh ? null : MOCK_ME.onboarding_completed_at },
      },
    });
  }),
  http.post(`${BASE}/auth/logout`, () => HttpResponse.json({ data: {} }, { status: 201 })),

  http.get(`${BASE}/me`, async () => (await scenarioResponse(false)) ?? json({ data: MOCK_ME })),
  http.post(`${BASE}/me/onboarding`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const body = (await request.json()) as { phone?: string; consents?: { purpose: string; granted: boolean }[] };
    if (!/^0[0-9]{9}$/.test(body.phone ?? "")) return envelope(400, "VALIDATION_FAILED", "Số điện thoại không hợp lệ.");
    if (!body.consents?.some((c) => c.purpose === "case_processing" && c.granted)) {
      return envelope(403, "CONSENT_REQUIRED", "Cần đồng ý xử lý dữ liệu cá nhân trước khi tiếp tục.");
    }
    return json({ data: { ...MOCK_ME, onboarding_completed_at: new Date().toISOString() } });
  }),
  http.patch(`${BASE}/me/contact`, async () => (await scenarioResponse(false)) ?? json({ data: {} })),
  http.get(`${BASE}/me/consents`, async () => (await scenarioResponse(false)) ?? json({ data: isEmpty() ? [] : MOCK_CONSENTS })),
  http.post(`${BASE}/me/consents`, async () => (await scenarioResponse(false)) ?? HttpResponse.json({ data: {} }, { status: 201 })),
  http.delete(`${BASE}/me/consents/:purpose`, async ({ params }) => {
    if (params.purpose === "case_processing") {
      return envelope(422, "CONSENT_MANDATORY", "Mục đích giải quyết hồ sơ là bắt buộc, không rút được khi còn hồ sơ đang xử lý.");
    }
    return json({ data: {} });
  }),
  http.get(`${BASE}/me/delegations`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json(paged(isEmpty() ? [] : MOCK_DELEGATIONS, new URL(request.url).searchParams));
  }),
  http.delete(`${BASE}/me/delegations/:id`, () => json({ data: {} })),
  http.get(`${BASE}/me/privacy-requests`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json(paged(isEmpty() ? [] : MOCK_PRIVACY_REQUESTS, new URL(request.url).searchParams));
  }),
  http.post(`${BASE}/me/privacy-requests`, () => {
    const received = new Date();
    const due = new Date(received.getTime() + 72 * 3600 * 1000);
    return HttpResponse.json(
      {
        data: {
          ...MOCK_PRIVACY_REQUESTS[0],
          id: "aa000000-0000-4000-8000-000000000009",
          request_code: "YC-CTDL-GL-0009",
          request_type: "access",
          status: "submitted",
          received_at: received.toISOString(),
          due_at: due.toISOString(),
        },
      },
      { status: 201 },
    );
  }),
  http.get(`${BASE}/me/data-export`, () => json({ data: { request_code: "YC-CTDL-GL-0010", status: "submitted" } })),
  http.post(`${BASE}/me/deletion-request`, async ({ request }) => {
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
    const body = (await request.json()) as { subject_scope?: string; request_text?: string };
    if (!body.subject_scope || !body.request_text?.trim()) return envelope(400, "VALIDATION_FAILED", "Cần ghi rõ dữ liệu muốn xoá.");
    const received = new Date();
    return HttpResponse.json(
      {
        data: {
          ...MOCK_PRIVACY_REQUESTS[0],
          id: "aa000000-0000-4000-8000-000000000011",
          request_code: "YC-CTDL-GL-0011",
          request_type: "deletion",
          status: "submitted",
          received_at: received.toISOString(),
          due_at: new Date(received.getTime() + 72 * 3600 * 1000).toISOString(),
        },
      },
      { status: 201 },
    );
  }),
  http.get(`${BASE}/me/sessions`, async () => (await scenarioResponse(false)) ?? json({ data: isEmpty() ? [] : MOCK_SESSIONS })),
  http.get(`${BASE}/me/saved-listings`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json(paged(isEmpty() ? [] : MOCK_LISTINGS.slice(0, 2), new URL(request.url).searchParams));
  }),
];

/** Kịch bản đầu nối iLIS giả lập theo ?msw_ilis= trên trang (chỉ trình duyệt). */
function ilisMode(): string | null {
  return typeof window !== "undefined" ? new URLSearchParams(window.location.search).get("msw_ilis") : null;
}

const parcelHandlers = [
  http.get(`${BASE}/me/parcels`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const statuses = list(params, "trade_status");
    const all = isEmpty() ? [] : MOCK_PARCELS;
    const rows = all.filter((p) => statuses.length === 0 || statuses.includes(p.trade_status));
    const count = (s: string) => all.filter((p) => p.trade_status === s).length;
    const page = paged(rows, params);
    return json({
      ...page,
      meta: {
        ...page.meta,
        summary: { tradable: count("tradable"), restricted: count("restricted"), in_case: count("in_case"), locked: count("locked") },
        // ?msw_ilis=down giả lập iLIS không đọc được: trả bản sao của sàn kèm ilis_available = false.
        // ?msw_ilis=unreachable giả lập không gọi được integration-gateway: ilis_synced_at vắng mặt (hợp lệ, cùng
        // nghĩa với null, docs/04 QT-P6, task T2.C9) và ilis_available = false.
        ...(ilisMode() === "unreachable" ? {} : { ilis_synced_at: "2026-12-08T14:00:00+07:00" }),
        ilis_available: ilisMode() !== "down" && ilisMode() !== "unreachable",
      },
    });
  }),
  http.post(`${BASE}/me/parcels/reconcile-request`, async ({ request }) => {
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
    const body = (await request.json()) as { certificate_no?: string };
    if (!body.certificate_no?.trim()) return envelope(400, "VALIDATION_FAILED", "Cần số Giấy chứng nhận.");
    return HttpResponse.json({ data: { request_code: "DC-GL-0001" } }, { status: 201 });
  }),
  http.get(`${BASE}/me/parcels/:code/allowed-case-types`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const parcel = MOCK_PARCELS.find((p) => p.parcel_code === params.code);
    return parcel ? json({ data: mockAllowedCaseTypes(parcel) }) : envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
  }),
  http.get(`${BASE}/me/parcels/:code`, async ({ params }) => {
    const parcel = MOCK_PARCELS.find((p) => p.parcel_code === params.code);
    return parcel ? json({ data: parcel }) : envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
  }),
];

function feesFor(detail: CitizenCaseDetail) {
  const price = detail.declared_price_vnd ?? 0;
  const pit = Math.round(price * 0.02);
  const reg = Math.round(price * 0.005);
  return {
    ...MOCK_FEES,
    case_code: detail.case_code,
    items: [
      { id: "e-1", fee_type: "personal_income_tax" as const, name: "Thuế thu nhập cá nhân", rate_desc: "2%", amount_vnd: pit, payer_role: "transferor" as const, status: "unpaid" as const },
      { id: "e-2", fee_type: "appraisal_fee" as const, name: "Phí thẩm định", rate_desc: null, amount_vnd: 500_000, payer_role: "transferor" as const, status: "unpaid" as const },
      { id: "e-3", fee_type: "change_registration_fee" as const, name: "Phí đăng ký biến động", rate_desc: null, amount_vnd: 350_000, payer_role: "transferor" as const, status: "unpaid" as const },
      { id: "e-4", fee_type: "registration_fee" as const, name: "Lệ phí trước bạ", rate_desc: "0,5% — bên nhận nộp", amount_vnd: reg, payer_role: "transferee" as const, status: "unpaid" as const },
    ],
    totals: { my_payable_vnd: pit + 850_000, my_paid_vnd: 0, other_party_payable_vnd: reg, all_parties_total_vnd: pit + reg + 850_000 },
    notice: "Tạm tính theo giá vừa khai (dữ liệu giả lập). Số thuế chính thức do cơ quan thuế xác định.",
  };
}

const caseHandlers = [
  http.get(`${BASE}/cases`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const states = list(params, "state");
    const code = params.get("case_code");
    const all = isEmpty() ? [] : allCases();
    const rows = all.filter((c) => (states.length === 0 || states.includes(c.state ?? "")) && (!code || c.case_code === code));
    // state_counts đếm mọi hồ sơ của công dân, không theo bộ lọc; trạng thái không có hồ sơ thì vắng mặt.
    const stateCounts: Record<string, number> = {};
    for (const c of all) if (c.state) stateCounts[c.state] = (stateCounts[c.state] ?? 0) + 1;
    const page = paged(rows, params);
    return json({ ...page, meta: { ...page.meta, state_counts: stateCounts } });
  }),
  http.post(`${BASE}/cases`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const body = (await request.json()) as { parcel_code: string; case_type: CaseType };
    const parcel = MOCK_PARCELS.find((p) => p.parcel_code === body.parcel_code);
    if (!parcel) return envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
    const allowed = mockAllowedCaseTypes(parcel).allowed?.find((a) => a.case_type === body.case_type);
    if (!allowed?.allowed) return envelope(422, "CASE_TYPE_INCOMPATIBLE", allowed?.reason ?? "Hình thức không mở được trên thửa đất.");
    draftSeq += 1;
    const id = `3e9c7f4b-0000-4000-8000-0000000009${String(draftSeq).padStart(2, "0")}`;
    const detail: CitizenCaseDetail = {
      ...mockCaseDetail(
        { id, case_code: `GL-HS-09${String(draftSeq).padStart(2, "0")}`, case_type: body.case_type, state: "draft", step_no: 1, parcel_code: parcel.parcel_code, address_display: parcel.address_text ?? "", declared_price_vnd: null, citizen_action_required: true, citizen_action_label: "Hoàn thiện và gửi hồ sơ", submitted_at: null, version: 1 },
        parcel,
      ),
      documents: [],
      timeline: [],
    };
    drafts.set(id, detail);
    return HttpResponse.json({ data: detail }, { status: 201 });
  }),
  http.get(`${BASE}/cases/:id`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const d = findDetail(String(params.id));
    return d ? json({ data: d }) : notFound();
  }),
  http.patch(`${BASE}/cases/:id`, async ({ params, request }) => {
    const d = drafts.get(String(params.id));
    if (!d) return notFound();
    if (request.headers.get("If-Match") !== String(d.version)) {
      return envelope(409, "CONFLICT_STALE_VERSION", "Hồ sơ đã được cập nhật ở nơi khác. Tải lại để xem bản mới nhất.");
    }
    const body = (await request.json()) as { declared_price_vnd?: number; case_type?: CaseType };
    const price = body.declared_price_vnd ?? d.declared_price_vnd ?? null;
    const ref = d.parcel?.reference_price?.total_vnd ?? null;
    const deviation = price && ref ? Math.round(((price - ref) / ref) * 1000) / 10 : null;
    const next = { ...d, case_type: body.case_type ?? d.case_type, declared_price_vnd: price, version: (d.version ?? 1) + 1 };
    drafts.set(d.id ?? "", next);
    const assessment = deviation === null ? "near_table" : deviation < -10 ? "below_table" : deviation > 5 ? "above_table" : "near_table";
    return json({
      data: {
        id: d.id,
        state: "draft",
        declared_price_vnd: price,
        declared_price_per_m2: price && d.parcel ? Math.round(price / d.parcel.area_m2) : null,
        reference_price_vnd: ref,
        price_deviation_pct: deviation,
        price_assessment: assessment,
        price_message:
          assessment === "below_table"
            ? "Giá khai thấp hơn bảng giá đất nhân hệ số K quá 10 phần trăm; cơ quan thuế có thể ấn định lại (giả lập)."
            : "Giá khai hợp lệ so với bảng giá đất nhân hệ số K (giả lập).",
        risk_flags: [],
        version: next.version,
      },
    });
  }),
  // POST /cases/{id}/submit (QT-C18a, QT-SIG1): kiểm chữ ký case.submit, target_version null; hồ sơ nháp chuyển submitted.
  http.post(`${BASE}/cases/:id/submit`, async ({ params, request }) => {
    const d = findDetail(String(params.id));
    if (!d) return notFound();
    if (d.state !== "draft") return envelope(409, "CASE_INVALID_TRANSITION", "Hồ sơ không còn ở trạng thái nháp.");
    const body = (await request.json()) as Record<string, unknown>;
    if (body.confirm_declaration !== true) {
      return envelope(400, "VALIDATION_FAILED", "Cần cam đoan nội dung trước khi gửi.", [{ field: "confirm_declaration", issue: "must_be_true" }]);
    }
    const sig = checkMockSignature(request, body, { actionCode: "case.submit", targetType: "transaction_case", targetId: String(params.id), useIfMatch: false });
    if (sig) return sig;
    const submittedAt = new Date().toISOString();
    if (drafts.has(String(params.id))) drafts.set(String(params.id), { ...d, state: "submitted" });
    return json({
      data: {
        id: d.id,
        case_code: d.case_code,
        state: "submitted",
        step_no: 1,
        submitted_at: submittedAt,
        current_step_due_at: "2026-12-18T17:00:00+07:00",
        assigned_branch: { id: "b1000000-0000-4000-8000-000000000001", branch_code: "KV-GL-I", name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I (giả lập)" },
      },
    });
  }),
  http.post(`${BASE}/cases/:id/precheck`, async ({ params }) => (findDetail(String(params.id)) ? json({ data: MOCK_PRECHECK }) : notFound())),
  http.get(`${BASE}/cases/:id/fee-estimate`, async ({ params }) => {
    const d = findDetail(String(params.id));
    return d ? json({ data: feesFor(d) }) : notFound();
  }),
  http.post(`${BASE}/cases/:id/documents`, async ({ params, request }) => {
    const d = drafts.get(String(params.id)) ?? findDetail(String(params.id));
    if (!d) return notFound();
    const form = await request.formData();
    const code = String(form.get("document_type_code") ?? "");
    const file = form.get("file");
    if (!(file instanceof File)) return envelope(400, "VALIDATION_FAILED", "Chưa chọn tệp.");
    const prev = (d.documents ?? []).filter((x) => x.document_type?.code === code);
    const created: CaseDocument = {
      id: `doc-${Date.now()}`,
      document_type: { code, name: code },
      file_name: file.name,
      version_no: prev.length + 1,
      size_bytes: file.size,
      mime_type: file.type,
      signature_status: "not_applicable",
      ocr_confidence: null,
      review_status: "pending",
      uploaded_at: new Date().toISOString(),
      version: 1,
    };
    if (drafts.has(d.id ?? "")) drafts.set(d.id ?? "", { ...d, documents: [...(d.documents ?? []), created] });
    return HttpResponse.json({ data: created }, { status: 201 });
  }),
  http.delete(`${BASE}/cases/:id/documents/:docId`, ({ params }) => {
    const d = drafts.get(String(params.id));
    if (d) drafts.set(d.id ?? "", { ...d, documents: (d.documents ?? []).filter((x) => x.id !== params.docId) });
    return json({ data: {} });
  }),
  http.get(`${BASE}/cases/:id/timeline`, async ({ params, request }) => {
    const d = findDetail(String(params.id));
    return d ? json(paged(d.timeline ?? [], new URL(request.url).searchParams)) : notFound();
  }),
  http.get(`${BASE}/cases/:id/supplements`, async ({ params, request }) => {
    const d = findDetail(String(params.id));
    if (!d) return notFound();
    return json(paged(d.open_supplement ? [d.open_supplement] : [], new URL(request.url).searchParams));
  }),
  http.post(`${BASE}/cases/:id/supplements/:supId/fulfil`, async ({ params }) => {
    const d = findDetail(String(params.id));
    if (!d?.open_supplement) return envelope(422, "UNPROCESSABLE", "Không có yêu cầu bổ sung đang mở.");
    return json({ data: { ...d.open_supplement, status: "fulfilled", fulfilled_at: new Date().toISOString() } });
  }),
  http.get(`${BASE}/cases/:id/fees`, async ({ params }) => {
    const d = findDetail(String(params.id));
    return d ? json({ data: { ...MOCK_FEES, case_code: d.case_code } }) : notFound();
  }),
  http.get(`${BASE}/cases/:id/intake-receipt`, async ({ params }) => {
    const d = findDetail(String(params.id));
    if (!d) return notFound();
    if (!(d.timeline ?? []).some((e) => e.to_state === "received")) {
      return envelope(404, "NOT_FOUND", "Hồ sơ chưa được tiếp nhận.", [{ field: "case", issue: "not_received" }]);
    }
    // Đã tiếp nhận mà chưa có tệp (CC-170 chưa chốt mẫu): 404 not_generated, như transaction-service thật (T2.C5).
    if (RECEIPT_NOT_GENERATED.includes(d.case_code ?? "")) {
      return envelope(404, "NOT_FOUND", "Giấy tiếp nhận chưa phát hành.", [{ field: "intake_receipt", issue: "not_generated" }]);
    }
    return json({
      data: {
        download_url: `/gia-lap/giay-tiep-nhan-${d.case_code}.pdf`,
        expires_at: new Date(Date.now() + 5 * 60 * 1000).toISOString(),
        file_name: `giay-tiep-nhan-${d.case_code}.pdf`,
        signed_at: (d.timeline ?? []).find((e) => e.to_state === "received")?.occurred_at ?? null,
      },
    });
  }),
  http.post(`${BASE}/cases/:id/cancel`, async ({ params, request }) => {
    const d = findDetail(String(params.id));
    if (!d) return notFound();
    if (request.headers.get("If-Match") !== String(d.version)) {
      return envelope(409, "CONFLICT_STALE_VERSION", "Hồ sơ đã được cập nhật ở nơi khác. Tải lại để xem bản mới nhất.");
    }
    if (d.state !== "draft" && d.state !== "submitted") return envelope(422, "CASE_INVALID_TRANSITION", "Hồ sơ đã qua bước có thể rút.");
    drafts.delete(d.id ?? "");
    return json({ data: { state: "cancelled" } });
  }),
  http.get(`${BASE}/complaints`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json(paged(isEmpty() ? [] : MOCK_COMPLAINTS, new URL(request.url).searchParams));
  }),
];

const documentHandlers = [
  // document-service: danh mục thành phần hồ sơ theo hình thức (applies_to_case_types rỗng là áp cho mọi hình thức).
  http.get(`${BASE}/document-types`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const t = new URL(request.url).searchParams.get("case_type");
    const rows = MOCK_DOCUMENT_TYPES.filter((d) => !t || d.applies_to_case_types.length === 0 || d.applies_to_case_types.includes(t as CaseType));
    return json({ data: rows });
  }),
];

const verificationHandlers = [
  // Không phân biệt "không tồn tại" với "không được tra": cùng 200, is_valid = false (docs/07 C-21).
  http.get(`${BASE}/verification-codes/:code`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const code = String(params.code);
    if (!/^[A-Za-z0-9_-]{22,64}$/.test(code)) return envelope(400, "VALIDATION_FAILED", "Mã xác minh sai định dạng.");
    return HttpResponse.json({ data: mockVerification(code) }, { headers: { "Cache-Control": "no-store" } });
  }),
];

/** Đăng ký TRƯỚC publicHandlers: GET /cases ở đây trả thêm hồ sơ trả lại, hoàn tất và nháp vừa tạo. */
export const citizenHandlers = [...identityHandlers, ...parcelHandlers, ...caseHandlers, ...documentHandlers, ...verificationHandlers];

/** Kho hồ sơ nháp dùng chung với handler nộp hồ sơ theo hình thức (handlers-submit-types.ts, T3.5). */
export const mockDraftStore = {
  get: (id: string): CitizenCaseDetail | undefined => drafts.get(id),
  set: (detail: CitizenCaseDetail): void => {
    drafts.set(detail.id ?? "", detail);
  },
  find: (id: string): CitizenCaseDetail | null => findDetail(id),
  nextSeq: (): number => {
    draftSeq += 1;
    return draftSeq;
  },
};

/** Chỉ dùng trong kiểm thử: xoá hồ sơ nháp đã tạo. */
export function resetCitizenDrafts(): void {
  drafts.clear();
  draftSeq = 0;
}

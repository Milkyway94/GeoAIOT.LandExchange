// Handler MSW T4.7 phần nội dung: tin tức, biểu mẫu, thời hạn lưu trữ, yêu cầu chủ thể dữ liệu, phiên cán bộ, khiếu nại.
// Dựng theo contracts/openapi; dữ liệu giả lập. Luật hai người (người phát hành khác người soạn) kiểm cả ở giả lập.
import { http, HttpResponse } from "msw";
import { mockOfficer } from "./fixtures";
import { MOCK_ADMIN_CASES } from "./fixtures-admin";
import { MOCK_COMPLAINTS } from "./fixtures-citizen";
import { MOCK_USER_SESSIONS } from "./fixtures-t47";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { getMockOfficerRole } from "./scenario";
import { denied, guardAny, hasPerm, paged, t47 } from "./t47-state";

const me = () => {
  const o = mockOfficer(getMockOfficerRole());
  return { id: o.id ?? "", full_name: o.full_name ?? "", unit_name: o.unit_name ?? "" };
};
const notFound = (what: string) => envelope(404, "NOT_FOUND", `Không tìm thấy ${what}.`);
// Luật hai người soạn và phát hành (QT-NW2, QT-TP2; details theo hợp đồng T4.C3, docs/04 bảng mã lỗi).
const selfPublish = () => envelope(403, "PUBLISH_SELF_APPROVAL_FORBIDDEN", "Người soạn bản nháp không được tự phát hành.", [{ field: "drafted_by", issue: "same_as_drafter" }]);

const newsHandlers = [
  http.get(`${BASE}/admin/news`, async ({ request }) => (await guardAny("news.draft", "news.publish")) ?? json(paged(isEmpty() ? [] : t47.news, request.url))),
  http.post(`${BASE}/admin/news/drafts`, async ({ request }) => {
    if (!hasPerm("news.draft")) return denied();
    const { is_pinned: pinned, ...b } = (await request.json()) as { title: string; summary: string; body: string; category: "announcement"; is_pinned?: boolean };
    // Ghim là thuộc tính của phiên bản (QT-NW13): bản nháp mang version_is_pinned; is_pinned là giá trị công khai, chưa đổi.
    const item = { id: crypto.randomUUID(), slug: `gl-${Date.now()}`, ...b, status: "draft" as const, drafted_by: me(), is_pinned: false, version_is_pinned: pinned ?? false, version: 1 };
    t47.news = [item, ...t47.news];
    return HttpResponse.json({ data: item }, { status: 201 });
  }),
  http.patch(`${BASE}/admin/news/drafts/:id`, async ({ params, request }) => {
    if (!hasPerm("news.draft")) return denied();
    const n = t47.news.find((x) => x.id === params.id);
    if (!n) return notFound("bản nháp");
    const { is_pinned: pinned, ...b } = (await request.json()) as Record<string, unknown> & { is_pinned?: boolean };
    const next = { ...n, ...b, version_is_pinned: pinned ?? n.version_is_pinned ?? false, version: (n.version ?? 1) + 1 };
    t47.news = t47.news.map((x) => (x.id === n.id ? next : x));
    return json({ data: next });
  }),
  http.post(`${BASE}/admin/news/drafts/:id/publish`, async ({ params }) => {
    if (!hasPerm("news.publish")) return denied();
    const n = t47.news.find((x) => x.id === params.id);
    if (!n) return notFound("bản nháp");
    if (n.drafted_by?.id === me().id) return selfPublish();
    // Phát hành chép ghim của phiên bản vào giá trị công khai (QT-NW13).
    const next = { ...n, status: "published" as const, is_pinned: n.version_is_pinned ?? false, published_by: me(), published_at: new Date().toISOString(), version: (n.version ?? 1) + 1 };
    t47.news = t47.news.map((x) => (x.id === n.id ? next : x));
    return json({ data: next });
  }),
  http.post(`${BASE}/admin/news/:id/withdraw`, async ({ params, request }) => {
    if (!hasPerm("news.publish")) return denied();
    const n = t47.news.find((x) => x.id === params.id);
    if (!n) return notFound("tin");
    const b = (await request.json()) as { reason?: string };
    const next = { ...n, status: "withdrawn" as const, is_pinned: false, withdrawn_at: new Date().toISOString(), withdraw_reason: b.reason ?? null, withdrawn_by: me() };
    t47.news = t47.news.map((x) => (x.id === n.id ? next : x));
    return json({ data: next });
  }),
];

const templateHandlers = [
  http.get(`${BASE}/admin/templates`, async ({ request }) => (await guardAny("template.read")) ?? json(paged(isEmpty() ? [] : t47.notifyTemplates, request.url))),
  http.get(`${BASE}/admin/document-templates`, async ({ request }) => (await guardAny("template.read")) ?? json(paged(isEmpty() ? [] : t47.docTemplates, request.url))),
  http.post(`${BASE}/admin/:group/:code/drafts/:draftId/publish`, async ({ params }) => {
    if (params.group !== "templates" && params.group !== "document-templates") return undefined;
    if (!hasPerm("template.publish")) return denied();
    const list = params.group === "templates" ? t47.notifyTemplates : t47.docTemplates;
    const t = list.find((x) => x.code === params.code);
    const v = t?.versions?.find((x) => x.id === params.draftId);
    if (!t || !v) return notFound("bản nháp");
    if (v.drafted_by?.id === me().id) return selfPublish();
    return json({ data: { ...v, status: "published", published_by: me(), published_at: new Date().toISOString() } });
  }),
  http.post(`${BASE}/admin/:group/:code/drafts`, async ({ params }) => {
    if (params.group !== "templates" && params.group !== "document-templates") return undefined;
    if (!hasPerm("template.draft")) return denied();
    return HttpResponse.json({ data: { id: crypto.randomUUID(), version_no: 9, status: "draft", drafted_by: me(), drafted_at: new Date().toISOString(), placeholders: [], body: "", version: 1 } }, { status: 201 });
  }),
];

const retentionHandlers = [
  http.get(`${BASE}/admin/retention-policies`, async ({ request }) => (await guardAny("retention.read")) ?? json(paged(isEmpty() ? [] : t47.policies, request.url))),
  http.put(`${BASE}/admin/retention-policies/:code`, async ({ params, request }) => {
    if (!hasPerm("retention.policy.update")) return denied();
    const p = t47.policies.find((x) => x.code === params.code);
    if (!p) return notFound("nhóm dữ liệu");
    const b = (await request.json()) as Record<string, unknown>;
    const next = { ...p, ...b, updated_by: me(), version: p.version + 1 };
    t47.policies = t47.policies.map((x) => (x.code === p.code ? (next as typeof p) : x));
    return json({ data: next });
  }),
  http.get(`${BASE}/admin/retention-policies/:code/history`, async ({ params, request }) => {
    const r = await guardAny("retention.read");
    if (r) return r;
    const p = t47.policies.find((x) => x.code === params.code);
    if (!p) return notFound("nhóm dữ liệu");
    return json(paged([{ ...p, policy_code: p.code, policy_version: 1, operation: "insert", changed_by: null, changed_at: "2026-10-01T00:00:00+07:00" }], request.url));
  }),
  // QT-RT12: system_admin luôn thấy danh sách rỗng (ràng buộc 9).
  http.get(`${BASE}/admin/retention-due-items`, async ({ request }) => (await guardAny("retention.read")) ?? json(paged([], request.url))),
  http.get(`${BASE}/admin/retention-legal-holds`, async ({ request }) =>
    (await guardAny("retention.read")) ?? json(paged(isEmpty() || getMockOfficerRole() === "system_admin" ? [] : t47.holds.filter((h) => !h.released_at), request.url)),
  ),
  http.post(`${BASE}/admin/retention-legal-holds`, async ({ request }) => {
    if (getMockOfficerRole() !== "unit_leader") return denied();
    const b = (await request.json()) as { case_id: string; reason: string; basis_document_no?: string };
    const c = MOCK_ADMIN_CASES.find((x) => x.id === b.case_id);
    if (!c) return notFound("hồ sơ");
    const hold = { id: crypto.randomUUID(), case_id: b.case_id, case_code: c.case_code ?? "", admin_unit: c.parcel?.admin_unit ?? { code: "GL", name: null }, reason: b.reason, basis_document_no: b.basis_document_no ?? null, set_by: me(), set_at: new Date().toISOString(), released_by: null, released_at: null, release_reason: null, held_item_count: 0, version: 1 };
    t47.holds = [hold, ...t47.holds];
    return HttpResponse.json({ data: hold }, { status: 201 });
  }),
  http.post(`${BASE}/admin/retention-legal-holds/:id/release`, async ({ params, request }) => {
    if (getMockOfficerRole() !== "unit_leader") return denied();
    const h = t47.holds.find((x) => x.id === params.id);
    if (!h) return notFound("cờ giữ lại");
    const b = (await request.json()) as { reason: string };
    const next = { ...h, released_by: me(), released_at: new Date().toISOString(), release_reason: b.reason, version: h.version + 1 };
    t47.holds = t47.holds.map((x) => (x.id === h.id ? next : x));
    return json({ data: next });
  }),
];

const privacyHandlers = [
  http.get(`${BASE}/admin/privacy-requests`, async ({ request }) => {
    const r = await guardAny("privacy.request.list", "privacy.request.handle");
    if (r) return r;
    // QT-PR11: cán bộ xác thực chỉ thấy yêu cầu giao cho mình.
    const rows = getMockOfficerRole() === "verification_officer" ? t47.privacy.filter((x) => x.assigned_officer?.id === me().id) : t47.privacy;
    return json(paged(isEmpty() ? [] : rows, request.url));
  }),
  ...(["assign", "respond", "refuse"] as const).map((kind) =>
    http.post(`${BASE}/admin/privacy-requests/:id/${kind}`, async ({ params, request }) => {
      const need = kind === "refuse" ? "privacy.request.refuse" : kind === "assign" ? null : "privacy.request.handle";
      if (need ? !hasPerm(need) : !(hasPerm("privacy.request.list") || hasPerm("privacy.request.handle"))) return denied();
      const p = t47.privacy.find((x) => x.id === params.id);
      if (!p) return notFound("yêu cầu");
      if (p.status === "answered" || p.status === "refused") return envelope(422, "PRIVACY_REQUEST_INVALID_TRANSITION", "Yêu cầu đã đóng.", [{ field: "status", issue: "already_closed" }]);
      if (kind === "refuse" && p.request_type !== "deletion") return envelope(422, "PRIVACY_REQUEST_INVALID_TRANSITION", "Chỉ từ chối yêu cầu xoá.", [{ field: "request_type", issue: "refuse_only_deletion" }]);
      const b = (await request.json()) as { response_text?: string; refusal_legal_basis?: string; assigned_officer_id?: string };
      const next =
        kind === "assign"
          ? { ...p, status: "assigned" as const, assigned_officer: b.assigned_officer_id === me().id ? me() : { id: b.assigned_officer_id ?? "", full_name: "Cán bộ giả lập được phân công", unit_name: me().unit_name } }
          : { ...p, status: kind === "refuse" ? ("refused" as const) : ("answered" as const), response_text: b.response_text ?? null, refusal_legal_basis: b.refusal_legal_basis ?? null, answered_at: new Date().toISOString() };
      t47.privacy = t47.privacy.map((x) => (x.id === p.id ? { ...next, version: (p.version ?? 1) + 1 } : x));
      return json({ data: next });
    }),
  ),
];

const sessionHandlers = [
  http.get(`${BASE}/admin/users/:id/sessions`, async () => (await guardAny("session.read_any")) ?? json({ data: isEmpty() ? [] : MOCK_USER_SESSIONS, meta: { page: 1, page_size: 20, total_items: MOCK_USER_SESSIONS.length, total_pages: 1 } })),
  http.post(`${BASE}/admin/users/:id/sessions/revoke-all`, async () => (hasPerm("session.revoke_any") ? json({ data: { revoked_count: MOCK_USER_SESSIONS.length, revoked_at: new Date().toISOString(), owner_notified: true } }) : denied())),
  http.post(`${BASE}/admin/users/:id/sessions/:sid/revoke`, async ({ params }) => (hasPerm("session.revoke_any") ? json({ data: { sid: String(params.sid), revoked_at: new Date().toISOString(), owner_notified: true } }) : denied())),
  http.post(`${BASE}/admin/users/:id/unlock`, async ({ params }) => (hasPerm("user.manage") ? json({ data: { officer_id: String(params.id), account_status: "active", sessions_revoked: 0, version: 2 } }) : denied())),
];

const complaintHandlers = [
  http.get(`${BASE}/admin/complaints`, async ({ request }) => {
    const r = await guardAny("complaint.handle");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    const types = p.getAll("complaint_type");
    const statuses = p.getAll("status");
    let rows = isEmpty() ? [] : t47.complaints;
    if (types.length) rows = rows.filter((c) => types.includes(c.complaint_type ?? ""));
    if (statuses.length) rows = rows.filter((c) => statuses.includes(c.status ?? ""));
    if (p.get("overdue") === "true") rows = rows.filter((c) => c.overdue);
    // complaint.view_protected (chỉ lãnh đạo): danh tính người tố cáo không bị che với vai trò này.
    const view = hasPerm("complaint.view_protected");
    rows = rows.map((c) => (c.is_identity_protected ? { ...c, identity_hidden: !view, reporter_citizen_id: view ? "c1000000-0000-4000-8000-000000000001" : null } : c));
    return json(paged(rows, request.url));
  }),
  http.post(`${BASE}/admin/complaints/:id/assign`, async ({ params, request }) => {
    if (getMockOfficerRole() !== "unit_leader") return denied();
    const c = t47.complaints.find((x) => x.id === params.id);
    if (!c) return notFound("văn bản");
    const b = (await request.json()) as { assigned_unit: string };
    const next = { ...c, assigned_unit: b.assigned_unit, status: "processing" as const };
    t47.complaints = t47.complaints.map((x) => (x.id === c.id ? next : x));
    return json({ data: next });
  }),
  http.post(`${BASE}/admin/complaints/:id/responses`, async ({ params, request }) => {
    if (!["unit_leader", "verification_officer"].includes(getMockOfficerRole())) return denied();
    const c = t47.complaints.find((x) => x.id === params.id);
    if (!c) return notFound("văn bản");
    const b = (await request.json()) as { content: string; legal_basis: string; conclusion: "upheld"; response_no?: string | null; is_final: boolean };
    const resp = { response_no: b.response_no ?? null, content: b.content, legal_basis: b.legal_basis, conclusion: b.conclusion, responded_by_unit: c.assigned_unit ?? me().unit_name, responded_at: new Date().toISOString(), document_url: null };
    const next = { ...c, responses: [...(c.responses ?? []), resp], status: b.is_final ? ("answered" as const) : c.status };
    t47.complaints = t47.complaints.map((x) => (x.id === c.id ? next : x));
    return HttpResponse.json({ data: next }, { status: 201 });
  }),
  http.get(`${BASE}/complaints`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json(paged(isEmpty() ? [] : [...t47.citizenComplaints, ...MOCK_COMPLAINTS], request.url));
  }),
  // POST /complaints (công dân, C-14): Idempotency-Key bắt buộc; giấy biên nhận trong phản hồi 201.
  http.post(`${BASE}/complaints`, async ({ request }) => {
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "IDEMPOTENCY_KEY_REQUIRED", "Thiếu khoá chống gửi trùng.");
    const b = (await request.json()) as { complaint_type: "feedback" | "appeal" | "denunciation"; title: string; content: string; case_id?: string | null };
    const n = t47.citizenComplaints.length + 10;
    const prefix = b.complaint_type === "feedback" ? "PA" : b.complaint_type === "appeal" ? "KN" : "TC";
    const days = b.complaint_type === "feedback" ? 15 : 30;
    const now = new Date();
    const c = {
      id: crypto.randomUUID(), complaint_code: `${prefix}-GL-${String(n).padStart(4, "0")}`, complaint_type: b.complaint_type, case_code: null, title: b.title, content: b.content,
      status: "submitted" as const, receipt_no: `BN-GL-${String(n).padStart(4, "0")}`, submitted_at: now.toISOString(), due_at: new Date(now.getTime() + days * 86_400_000).toISOString(),
      appeal_round: 1 as const, responses: [], filed_after_deadline: false, version: 1,
    };
    t47.citizenComplaints = [c, ...t47.citizenComplaints];
    return HttpResponse.json({ data: c }, { status: 201 });
  }),
];

export const t47ContentHandlers = [...newsHandlers, ...templateHandlers, ...retentionHandlers, ...privacyHandlers, ...sessionHandlers, ...complaintHandlers];

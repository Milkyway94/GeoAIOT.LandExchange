// Handler MSW cho cổng quản trị (T2.9), dựng theo đường dẫn và dạng phản hồi trong contracts/openapi.
// GET chịu kịch bản ?msw=; quyền mô phỏng theo bảng role_permission (?msw_role=), để thấy được
// trạng thái "không có quyền" — ví dụ quản trị hệ thống không đọc được hồ sơ nghiệp vụ.
import { http } from "msw";
import {
  MOCK_ADDRESS_RESOLUTION,
  MOCK_ADMIN_CASES,
  MOCK_ADMIN_PARCELS,
  MOCK_AUDIT_ENTRIES,
  MOCK_AUDIT_SUMMARY,
  MOCK_CASE_FACETS,
  MOCK_DOCUMENT_TYPES,
  MOCK_LEDGER,
  MOCK_PROCESSING_TIME,
  MOCK_REJECT_REASONS,
  MOCK_RESTRICTION_META,
  MOCK_RESTRICTIONS,
  MOCK_ROLES,
  MOCK_SECURITY_ALERTS,
  MOCK_USERS,
  MOCK_VERIFY_QUEUE,
  MOCK_WORKLOAD,
  ROLE_PERMISSIONS,
  mockCaseDetail,
  mockVerification,
} from "./fixtures-admin";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { getMockOfficerRole } from "./scenario";

function denied(permission: string): Response | null {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission) ? null : envelope(403, "FORBIDDEN", "Bạn không có quyền với tài nguyên này.");
}

/** Kịch bản chung rồi kiểm quyền; trả Response nếu phải dừng. */
async function guard(permission: string): Promise<Response | null> {
  return (await scenarioResponse(true)) ?? denied(permission);
}

function page(total: number, pageNo: number, size: number) {
  return { page: pageNo, page_size: size, total_items: total, total_pages: total === 0 ? 0 : Math.ceil(total / size) };
}

function findCase(caseId: string | readonly string[] | undefined) {
  return MOCK_ADMIN_CASES.find((c) => c.id === caseId);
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
    let rows = isEmpty() ? [] : [...MOCK_ADMIN_CASES];
    if (q) rows = rows.filter((c) => c.case_code?.includes(q) || c.parcel?.parcel_code?.includes(q));
    if (states.length) rows = rows.filter((c) => states.includes(c.state ?? ""));
    if (steps.length) rows = rows.filter((c) => steps.includes(c.step_no ?? 0));
    if (units.length) rows = rows.filter((c) => units.includes(c.parcel?.admin_unit?.code ?? ""));
    if (types.length) rows = rows.filter((c) => types.includes(c.case_type ?? ""));
    if (p.get("sla_breached") === "true") rows = rows.filter((c) => c.sla_breached);
    if (p.getAll("has_risk_flag").length) rows = rows.filter((c) => (c.risk_flags ?? []).length > 0);
    if (p.get("officer_id") === "unassigned") rows = rows.filter((c) => !c.assigned_officer);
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
    return c ? json({ data: mockVerification(c.id ?? "") }) : envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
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
    const body = (await request.json()) as { reject_reason_code?: string; reason_text?: unknown };
    const reason = MOCK_REJECT_REASONS.find((x) => x.code === body.reject_reason_code);
    if (!reason) return envelope(400, "VALIDATION_ERROR", "Mã lý do từ chối không có trong danh mục mẫu.");
    const c = findCase(params.id);
    return json({
      data: {
        case_code: c?.case_code, state: "rejected",
        reject_reason: { code: reason.code, name: reason.name, legal_basis: reason.legal_basis },
        appeal: { is_appealable: reason.is_appealable, appeal_days: reason.appeal_days, appeal_deadline_at: "2027-01-12T23:59:59+07:00" },
      },
    });
  }),
  http.post(`${BASE}/admin/cases/:id/approve`, async ({ params }) => {
    const d = denied("case.approve");
    if (d) return d;
    const c = findCase(params.id);
    const dual = c?.id === MOCK_ADMIN_CASES[1]?.id;
    return json({ data: { case_code: c?.case_code, state: dual ? "pending_leader_approval" : "published", message: dual ? "Giá trị giao dịch vượt ngưỡng, hồ sơ chuyển chờ lãnh đạo đơn vị duyệt thêm." : undefined } });
  }),
  http.post(`${BASE}/admin/cases/:id/leader-approve`, async () => denied("case.approve.dual") ?? json({ data: { state: "published" } })),
  http.post(`${BASE}/admin/cases/:id/request-supplement`, async () => denied("case.request_supplement") ?? json({ data: { state: "awaiting_supplement", due_at: "2026-12-28T23:59:59+07:00" } })),
  http.post(`${BASE}/admin/cases/:id/suspend`, async () => denied("case.suspend") ?? json({ data: { state: "suspended" } })),
  http.get(`${BASE}/admin/workload`, async () => {
    const r = await guard("case.bulk_assign");
    if (r) return r;
    return json({ data: isEmpty() ? { officers: [] } : MOCK_WORKLOAD });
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
    if (p.get("expiring_within_days")) rows = rows.filter((x) => x.status === "expiring");
    const size = Number(p.get("page_size") ?? "20");
    return json({ data: rows.slice(0, size), meta: { ...page(rows.length, 1, size), ...(isEmpty() ? {} : MOCK_RESTRICTION_META) } });
  }),
  http.post(`${BASE}/admin/restrictions`, async () => {
    const d = denied("restriction.create");
    if (d) return d;
    return json({ data: { ...MOCK_RESTRICTIONS[0], document_no: "VB GL-MOI", side_effects: { parcel_trade_status_set_to: "restricted", suspended_cases: ["GL-HS-2026-0001"] } } });
  }),
  http.post(`${BASE}/admin/restrictions/:id/release`, async ({ params }) => {
    const d = denied("restriction.release");
    if (d) return d;
    const x = MOCK_RESTRICTIONS.find((y) => y.id === params.id);
    return json({ data: { ...x, status: "released" } });
  }),
  http.get(`${BASE}/admin/parcels/address-resolution`, async () => {
    const r = await guard("parcel.read");
    if (r) return r;
    return json({ data: isEmpty() ? { examples: [] } : MOCK_ADDRESS_RESOLUTION });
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
    const limit = Number(p.get("limit") ?? "50");
    return json({ data: rows.slice(0, limit), meta: { limit, next_cursor: null } });
  }),
  http.get(`${BASE}/admin/audit-logs/summary`, async () => {
    const r = await guard("audit.read");
    if (r) return r;
    return json({ data: isEmpty() ? { ...MOCK_AUDIT_SUMMARY, event_count: 0, failed_login_count: 0, anomaly_alert_count: 0, sensitive_action_count: 0 } : MOCK_AUDIT_SUMMARY });
  }),
  http.get(`${BASE}/admin/audit-logs/security-alerts`, async () => {
    const r = await guard("security.alert.read");
    if (r) return r;
    return json({ data: isEmpty() ? { alerts: [] } : MOCK_SECURITY_ALERTS });
  }),
  http.get(`${BASE}/admin/ledger/status`, async () => {
    const r = await guard("audit.read");
    if (r) return r;
    return json({ data: MOCK_LEDGER });
  }),
  // identity-service
  http.get(`${BASE}/admin/users`, async ({ request }) => {
    const r = await guard("user.list");
    if (r) return r;
    const size = Number(new URL(request.url).searchParams.get("page_size") ?? "20");
    const rows = isEmpty() ? [] : MOCK_USERS;
    return json({ data: rows.slice(0, size), meta: page(rows.length, 1, size) });
  }),
  http.get(`${BASE}/admin/roles`, async () => {
    const r = await guard("user.list");
    if (r) return r;
    return json({ data: isEmpty() ? [] : MOCK_ROLES, meta: page(MOCK_ROLES.length, 1, 50) });
  }),
];

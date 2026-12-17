// Handler MSW T4.7 phần cấu hình, báo cáo, chất lượng dữ liệu, bản đồ chuyển đổi địa chỉ — theo contracts/openapi.
import { http, HttpResponse } from "msw";
import { mockOfficer } from "./fixtures";
import {
  MOCK_ARTICLE55,
  MOCK_BY_CASE_TYPE,
  MOCK_CASE_VOLUME,
  MOCK_DQ_ISSUES,
  MOCK_DQ_THRESHOLDS,
  MOCK_K_COEFFICIENTS,
  MOCK_MAPPINGS,
  MOCK_PRICE_PERIODS,
  MOCK_REVENUE,
  MOCK_SCHEDULES,
  MOCK_SETTING_HISTORY,
} from "./fixtures-t47";
import { BASE, envelope, isEmpty, json, reportMeta } from "./respond";
import { getMockOfficerRole } from "./scenario";
import { denied, guardAny, hasPerm, paged, t47 } from "./t47-state";

const CONFIG = ["config.business_rule", "config.automation", "config.admin_unit", "config.land_price", "config.template", "config.integration"];
const GROUP_PERM: Readonly<Record<string, string>> = {
  sla: "config.business_rule", control_threshold: "config.business_rule", security: "config.business_rule", automation: "config.automation",
  admin_catalog: "config.admin_unit", land_price: "config.land_price", template: "config.template", notification: "config.template",
};

function grouped() {
  const out: Record<string, unknown[]> = {};
  for (const s of t47.settings) (out[s.group_code ?? "other"] ??= []).push(s);
  return out;
}

const settingHandlers = [
  http.get(`${BASE}/admin/settings`, async () => (await guardAny(...CONFIG)) ?? json({ data: grouped() })),
  http.get(`${BASE}/admin/settings/history`, async ({ request }) => (await guardAny(...CONFIG, "audit.read")) ?? json(paged(isEmpty() ? [] : MOCK_SETTING_HISTORY, request.url))),
  http.put(`${BASE}/admin/settings/:key`, async ({ params, request }) => {
    const s = t47.settings.find((x) => x.key === params.key);
    if (!s) return envelope(404, "NOT_FOUND", "Không tìm thấy khoá cấu hình.");
    if (!hasPerm(GROUP_PERM[s.group_code ?? ""] ?? "")) return denied();
    if (request.headers.get("If-Match") !== String(s.version)) return envelope(409, "CONFLICT_STALE_VERSION", "Cấu hình vừa được thay đổi ở nơi khác.");
    const body = (await request.json()) as { value: unknown; change_note?: string };
    if ((body.change_note ?? "").trim().length < 10) return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", [{ field: "change_note", issue: "min_length" }]);
    if (s.key === "ledger_primary_network" && body.value === "ndachain") {
      return envelope(409, "LEDGER_CUTOVER_NOT_READY", "Lớp sổ cái đích chưa đủ điều kiện chuyển đổi.", [{ field: "value", issue: "target_not_connected" }]);
    }
    const me = mockOfficer(getMockOfficerRole());
    const next = s.requires_leader_approval
      ? { ...s, version: (s.version ?? 1) + 1, pending_change: { proposal_id: crypto.randomUUID(), new_value: body.value, change_note: body.change_note, proposed_by_officer_id: me.id, proposed_by_label: me.full_name, proposed_at: new Date().toISOString() } }
      : { ...s, value: body.value, version: (s.version ?? 1) + 1 };
    t47.settings = t47.settings.map((x) => (x.key === s.key ? next : x));
    return HttpResponse.json({ data: next }, { headers: { ETag: `"${next.version}"` } });
  }),
  ...(["approve", "reject"] as const).map((kind) =>
    http.post(`${BASE}/admin/settings/:key/${kind}`, async ({ params, request }) => {
      if (getMockOfficerRole() !== "unit_leader") return denied();
      const s = t47.settings.find((x) => x.key === params.key);
      const body = (await request.json()) as { proposal_id?: string; decision_note?: string };
      if (!s?.pending_change || s.pending_change.proposal_id !== body.proposal_id) return envelope(409, "CONFLICT_STALE_VERSION", "Đề nghị không còn chờ duyệt.");
      if (kind === "reject" && !(body.decision_note ?? "").trim()) return envelope(400, "VALIDATION_FAILED", "Thiếu lý do.", [{ field: "decision_note", issue: "required" }]);
      const next = { ...s, value: kind === "approve" ? s.pending_change.new_value : s.value, pending_change: null, version: (s.version ?? 1) + 1 };
      t47.settings = t47.settings.map((x) => (x.key === s.key ? next : x));
      return json({ data: next });
    }),
  ),
  http.get(`${BASE}/admin/land-prices/periods`, async ({ request }) => (await guardAny("config.land_price")) ?? json(paged(isEmpty() ? [] : MOCK_PRICE_PERIODS, request.url))),
  http.get(`${BASE}/admin/k-coefficients`, async ({ request }) => (await guardAny("config.land_price")) ?? json(paged(isEmpty() ? [] : MOCK_K_COEFFICIENTS, request.url))),
];

/** period_from, period_to bắt buộc với bốn báo cáo (hợp đồng T4.C3): thiếu thì 400 VALIDATION_FAILED issue required. */
function periodMissing(url: string): Response | null {
  const q = new URL(url).searchParams;
  const missing = (["period_from", "period_to"] as const).filter((k) => !q.get(k));
  if (missing.length === 0) return null;
  return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", missing.map((field) => ({ field, issue: "required" })));
}

const reportHandlers = [
  http.get(`${BASE}/admin/reports/case-volume`, async ({ request }) =>
    (await guardAny("report.read")) ?? periodMissing(request.url) ?? json({ data: isEmpty() ? { case_count: 0, total_value_vnd: 0, monthly: [] } : MOCK_CASE_VOLUME, meta: reportMeta() }),
  ),
  http.get(`${BASE}/admin/reports/by-case-type`, async ({ request }) =>
    (await guardAny("report.read")) ?? periodMissing(request.url) ?? json({ data: { items: isEmpty() ? [] : MOCK_BY_CASE_TYPE }, meta: reportMeta() }),
  ),
  http.get(`${BASE}/admin/reports/article55-pass-rate`, async ({ request }) =>
    (await guardAny("report.read")) ?? periodMissing(request.url) ?? json({ data: { conditions: isEmpty() ? [] : MOCK_ARTICLE55 }, meta: reportMeta() }),
  ),
  http.get(`${BASE}/admin/reports/revenue`, async ({ request }) =>
    (await guardAny("report.read")) ?? periodMissing(request.url) ?? json({ data: isEmpty() ? { total_amount_vnd: 0, items: [] } : MOCK_REVENUE, meta: reportMeta() }),
  ),
  http.get(`${BASE}/admin/periodic-reports`, async ({ request }) => (await guardAny("periodic_report.read")) ?? json(paged(isEmpty() ? [] : t47.periodic, request.url))),
  http.get(`${BASE}/admin/periodic-report-schedules`, async ({ request }) => (await guardAny("periodic_report.read")) ?? json(paged(isEmpty() ? [] : MOCK_SCHEDULES, request.url))),
  http.put(`${BASE}/admin/periodic-report-schedules/:code`, async ({ params, request }) => {
    if (!hasPerm("periodic_report.schedule.update")) return denied();
    const s = MOCK_SCHEDULES.find((x) => x.code === params.code);
    if (!s) return envelope(404, "NOT_FOUND", "Không tìm thấy lịch kỳ.");
    const body = (await request.json()) as { due_offset_days?: number };
    return json({ data: { ...s, due_offset_days: body.due_offset_days ?? s.due_offset_days, version: (s.version ?? 1) + 1 } });
  }),
  http.post(`${BASE}/admin/periodic-reports/:id/prepare`, async ({ params, request }) => {
    if (!hasPerm("periodic_report.prepare")) return denied();
    const r = t47.periodic.find((x) => x.id === params.id);
    if (!r) return envelope(404, "NOT_FOUND", "Không tìm thấy kỳ báo cáo.");
    if (request.headers.get("If-Match") !== String(r.version)) return envelope(409, "CONFLICT_STALE_VERSION", "Kỳ báo cáo vừa thay đổi.");
    const body = (await request.json()) as { notes?: string | null };
    const me = mockOfficer(getMockOfficerRole());
    const next = {
      ...r, status: "preparing" as const, prepared_by: { id: me.id, full_name: me.full_name, unit_name: me.unit_name }, prepared_at: new Date().toISOString(),
      figures: { case_count: MOCK_CASE_VOLUME.case_count, total_value_vnd: MOCK_CASE_VOLUME.total_value_vnd, by_case_type: MOCK_BY_CASE_TYPE, revenue_total_vnd: 0, notes: body.notes ?? null },
      version: (r.version ?? 1) + 1,
    };
    t47.periodic = t47.periodic.map((x) => (x.id === r.id ? next : x));
    return json({ data: next });
  }),
  http.get(`${BASE}/admin/data-quality/issues`, async ({ request }) => (await guardAny("data_quality.read")) ?? json(paged(isEmpty() ? [] : MOCK_DQ_ISSUES, request.url))),
  http.get(`${BASE}/admin/data-quality/thresholds`, async ({ request }) => (await guardAny("data_quality.read")) ?? json(paged(isEmpty() ? [] : MOCK_DQ_THRESHOLDS, request.url))),
  http.put(`${BASE}/admin/data-quality/thresholds/:code`, async ({ params, request }) => {
    if (!hasPerm("data_quality.threshold.update")) return denied();
    const t = MOCK_DQ_THRESHOLDS.find((x) => x.code === params.code);
    if (!t) return envelope(404, "NOT_FOUND", "Không tìm thấy ngưỡng.");
    const body = (await request.json()) as { value?: number };
    return json({ data: { ...t, value: body.value ?? t.value, version: (t.version ?? 1) + 1 } });
  }),
];

const mappingHandlers = [
  http.get(`${BASE}/admin/admin-units/mappings`, async ({ request }) => (await guardAny("admin_unit_mapping.read")) ?? json(paged(isEmpty() ? [] : MOCK_MAPPINGS, request.url))),
  http.get(`${BASE}/admin/admin-units/versions`, async ({ request }) => {
    const r = await guardAny("admin_unit_mapping.read");
    if (r) return r;
    const rows = isEmpty()
      ? []
      : [
          { code: "GL-NK", name: "Phường Ninh Kiều", level: "ward", status: "active", valid_from: "2025-07-01", valid_to: null, legal_basis: "Nghị quyết 1668/NQ-UBTVQH15", version: 1 },
          { code: "GL-OLD-01", name: "Phường giả lập cũ 1", level: "ward", status: "merged", valid_from: "2004-01-01", valid_to: "2025-06-30", legal_basis: "Danh mục trước sắp xếp (giả lập)", version: 1 },
        ];
    return json(paged(rows, request.url));
  }),
  http.get(`${BASE}/admin/admin-units/mappings/resolve`, async ({ request }) => {
    const r = await guardAny("admin_unit_mapping.read");
    if (r) return r;
    const q = (new URL(request.url).searchParams.get("q") ?? "").toLowerCase();
    const hits = MOCK_MAPPINGS.filter((m) => (m.legacy_address_text ?? "").toLowerCase().includes(q) || (m.old_unit_code ?? "").toLowerCase() === q);
    return json({
      data: {
        query: q,
        candidates: hits.map((m) => ({ current_unit: m.current_unit, confidence: m.confidence, matched_legacy_address_text: m.legacy_address_text ?? "", mapping_id: m.id })),
        requires_officer_confirmation: hits.length > 1,
      },
    });
  }),
];

export const t47ConfigHandlers = [...settingHandlers, ...reportHandlers, ...mappingHandlers];

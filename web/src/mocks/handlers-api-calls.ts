// Handler MSW cho A-14 Nhật ký gọi kết nối (task T3.3), dựng theo contracts/openapi/integration-gateway.openapi.yaml
// (cursor, limit, CursorMeta) và document-service (retention-policies). integration-gateway chưa hiện thực (T3.1).
// DỮ LIỆU GIẢ LẬP: lượt gọi, độ trễ, mã truy vết không phải số liệu vận hành thật.
import { http, HttpResponse } from "msw";
import type { components as Ig } from "@/api/generated/integration-gateway";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { getMockOfficerRole, isMockExportApproval } from "./scenario";

type ApiCall = Ig["schemas"]["IntegrationApiCall"];

type Seed = [time: string, endpoint: string, op: string, status: number | null, latency: number, retry: number, caseCode?: string];

const SEEDS: readonly Seed[] = [
  ["15:28:41", "vneid", "POST /identity_verify", 200, 186, 0, "GL-NK-025-1247"],
  ["15:28:12", "ilis", "GET /land_parcels/{id}", 200, 274, 0, "GL-NK-025-1247"],
  ["15:26:55", "payment_gateway", "GET /payment_status", 200, 402, 0, "GL-NK-025-1198"],
  ["15:24:08", "tax", "POST /tax_obligations", 504, 30000, 2, "GL-NK-025-1198"],
  ["15:23:30", "notary", "GET /notarized_contracts", 200, 338, 0, "GL-NK-025-1165"],
  ["15:21:47", "ilis", "GET /certificate_extracts", 200, 296, 0, "GL-NK-025-1165"],
  ["15:19:02", "ilis", "POST /change_records", 409, 512, 1, "GL-NK-025-1095"],
  ["15:17:36", "tax", "POST /tax_obligations", 429, 88, 3, "GL-NK-025-1130"],
  ["15:15:11", "treasury", "GET /treasury_reconcile", 200, 648, 0],
  ["15:12:54", "vneid", "POST /identity_verify", 200, 204, 0, "GL-NK-025-1130"],
  ["15:10:19", "ilis", "GET /land_parcels/{id}", 404, 238, 0],
  ["15:08:43", "business_registry", "POST /organization_verify", 403, 0, 0, "GL-NK-025-1095"],
  ["15:06:27", "payment_gateway", "POST /payment_orders", 200, 456, 0, "GL-NK-025-1247"],
  ["15:03:58", "court", "GET /court_notices", 403, 0, 0],
  ["15:01:12", "ilis", "GET /land_parcels/{id}", 200, 268, 0, "GL-NK-025-1198"],
  ["14:58:40", "vneid", "POST /identity_verify", 200, 192, 0],
  ["14:55:02", "ilis", "GET /land_parcels/{id}", 200, 301, 0],
  ["14:51:37", "tax", "POST /tax_obligations", 200, 1840, 0],
  ["14:47:15", "court", "GET /court_notices", 403, 0, 0],
  ["14:44:09", "payment_gateway", "GET /payment_status", 200, 388, 0],
  ["14:40:51", "notary", "GET /notarized_contracts", 200, 342, 0],
  ["14:36:28", "business_registry", "POST /organization_verify", 403, 0, 0],
  ["14:31:03", "ilis", "GET /certificate_extracts", 200, 289, 0],
  ["14:27:44", "vneid", "POST /identity_verify", 200, 211, 0],
];

export const MOCK_API_CALLS: readonly ApiCall[] = SEEDS.map(([time, endpoint, op, status, latency, retry, caseCode], i) => ({
  id: `6f0e0000-0000-4000-8000-0000000005${String(i + 1).padStart(2, "0")}`,
  occurred_at: `2026-12-08T${time}+07:00`,
  endpoint_code: endpoint,
  operation: op,
  http_status: status,
  direction: "outbound",
  case_code: caseCode ?? null,
  // result_code theo hiện thực T3.1 (connector.resultCode): ok, not_found, timeout, http_<mã>.
  result_code: status === 200 ? "ok" : status === 404 ? "not_found" : status === 504 ? "timeout" : `http_${status}`,
  latency_ms: latency,
  retry_count: retry,
  trace_id: `gia-lap-trace-${i + 1}`,
  message_body_recorded: false,
}));

type CallFilter = Ig["schemas"]["IntegrationCallFilter"];
const FILTER_KEYS = ["endpoint_code", "result_code", "occurred_from", "occurred_to", "min_latency_ms", "case_code"] as const;
const CASE_CODE = /^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$/;
/** Ngưỡng export_approval_records (mặc định 500, BR-064). */
const EXPORT_APPROVAL_RECORDS = 500;

/** Kiểm bộ lọc như integration-gateway (QT-IL8): tham số lạ hoặc sai dạng trả lỗi. */
function parseFilter(raw: Record<string, unknown>): CallFilter | string {
  if (Object.keys(raw).some((k) => !(FILTER_KEYS as readonly string[]).includes(k))) return "Tham số lọc không được hỗ trợ.";
  const f: CallFilter = {};
  if (typeof raw.endpoint_code === "string" && raw.endpoint_code) f.endpoint_code = raw.endpoint_code;
  if (typeof raw.result_code === "string" && raw.result_code) f.result_code = raw.result_code;
  for (const k of ["occurred_from", "occurred_to"] as const) {
    const v = raw[k];
    if (v === undefined) continue;
    if (typeof v !== "string" || Number.isNaN(Date.parse(v))) return `${k} không hợp lệ.`;
    f[k] = v;
  }
  if (f.occurred_from && f.occurred_to && Date.parse(f.occurred_to) <= Date.parse(f.occurred_from)) return "occurred_to phải sau occurred_from.";
  if (raw.min_latency_ms !== undefined) {
    const n = Number(raw.min_latency_ms);
    if (!Number.isInteger(n) || n < 0) return "min_latency_ms không hợp lệ.";
    f.min_latency_ms = n;
  }
  if (raw.case_code !== undefined) {
    if (typeof raw.case_code !== "string" || !CASE_CODE.test(raw.case_code)) return "case_code không đúng mẫu.";
    f.case_code = raw.case_code;
  }
  return f;
}

function applyFilter(rows: readonly ApiCall[], f: CallFilter): ApiCall[] {
  return rows.filter((c) => {
    if (f.endpoint_code && c.endpoint_code !== f.endpoint_code) return false;
    if (f.result_code && c.result_code !== f.result_code) return false;
    const at = Date.parse(c.occurred_at ?? "");
    if (f.occurred_from && at < Date.parse(f.occurred_from)) return false;
    if (f.occurred_to && at > Date.parse(f.occurred_to)) return false;
    if (f.min_latency_ms !== undefined && (c.latency_ms ?? 0) < f.min_latency_ms) return false;
    if (f.case_code && c.case_code !== f.case_code) return false;
    return true;
  });
}

function guard(permission: string): Response | null {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission) ? null : envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
}

export const apiCallHandlers = [
  // QT-IL7: dưới ngưỡng trả thẳng IntegrationCallExport; vượt ngưỡng 422 EXPORT_APPROVAL_REQUIRED.
  http.post(`${BASE}/admin/integrations/api-calls/export`, async ({ request }) => {
    const r = guard("integration.log.export");
    if (r) return r;
    const raw = (await request.json().catch(() => null)) as Record<string, unknown> | null;
    const f = parseFilter(raw ?? {});
    if (typeof f === "string") return envelope(400, "VALIDATION_FAILED", f);
    const items = applyFilter(isEmpty() ? [] : MOCK_API_CALLS, f);
    if (isMockExportApproval() || items.length > EXPORT_APPROVAL_RECORDS) {
      return envelope(422, "EXPORT_APPROVAL_REQUIRED", "Số bản ghi vượt ngưỡng kết xuất trực tiếp; cần tạo yêu cầu kết xuất để lãnh đạo phê duyệt.");
    }
    return HttpResponse.json(
      { data: { record_count: items.length, generated_at: new Date().toISOString(), filters: f, items: items.map((c) => ({ ...c, message_body_recorded: false })) } },
      { status: 201 },
    );
  }),

  http.get(`${BASE}/admin/integrations/api-calls`, async ({ request }) => {
    const r = (await scenarioResponse(true)) ?? guard("integration.log.read");
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const limit = Math.min(Number(params.get("limit") ?? "50") || 50, 100);
    // Con trỏ giả lập là vị trí bắt đầu mã hoá đơn giản; client không tự dựng con trỏ.
    const start = Number((params.get("cursor") ?? "o0").slice(1)) || 0;
    const raw = Object.fromEntries([...params.entries()].filter(([k]) => k !== "limit" && k !== "cursor"));
    const f = parseFilter(raw);
    if (typeof f === "string") return envelope(400, "VALIDATION_FAILED", f);
    const rows = applyFilter(isEmpty() ? [] : MOCK_API_CALLS, f);
    const page = rows.slice(start, start + limit);
    const nextCursor = start + limit < rows.length ? `o${start + limit}` : null;
    return json({ data: page, meta: { limit, next_cursor: nextCursor } });
  }),

  http.get(`${BASE}/admin/integrations/api-calls/:id`, async ({ params }) => {
    const r = (await scenarioResponse(true)) ?? guard("integration.log.read");
    if (r) return r;
    const c = MOCK_API_CALLS.find((x) => x.id === params.id);
    return c ? json({ data: c }) : envelope(404, "NOT_FOUND", "Không tìm thấy lượt gọi.");
  }),

  // Danh mục thời hạn lưu trữ chưa có dòng nào (CẦN CHỐT thời hạn cụ thể, docs/07 A-18).
  http.get(`${BASE}/admin/retention-policies`, async () => {
    const r = guard("retention.read");
    if (r) return r;
    return json({ data: [], meta: { page: 1, page_size: 100, total_items: 0, total_pages: 0 } });
  }),
];

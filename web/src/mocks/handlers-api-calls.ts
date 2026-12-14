// Handler MSW cho A-14 Nhật ký gọi kết nối (task T3.3), dựng theo contracts/openapi/integration-gateway.openapi.yaml
// (cursor, limit, CursorMeta) và document-service (retention-policies). integration-gateway chưa hiện thực (T3.1).
// DỮ LIỆU GIẢ LẬP: lượt gọi, độ trễ, mã truy vết không phải số liệu vận hành thật.
import { http, HttpResponse } from "msw";
import type { components as Ig } from "@/api/generated/integration-gateway";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { getMockOfficerRole } from "./scenario";

type ApiCall = Ig["schemas"]["IntegrationApiCall"];

type Seed = [time: string, endpoint: string, op: string, status: number | null, latency: number, retry: number];

const SEEDS: readonly Seed[] = [
  ["15:28:41", "vneid", "POST /identity_verify", 200, 186, 0],
  ["15:28:12", "ilis", "GET /land_parcels/{id}", 200, 274, 0],
  ["15:26:55", "payment_gateway", "GET /payment_status", 200, 402, 0],
  ["15:24:08", "tax", "POST /tax_obligations", 504, 30000, 2],
  ["15:23:30", "notary", "GET /notarized_contracts", 200, 338, 0],
  ["15:21:47", "ilis", "GET /certificate_extracts", 200, 296, 0],
  ["15:19:02", "ilis", "POST /change_records", 409, 512, 1],
  ["15:17:36", "tax", "POST /tax_obligations", 429, 88, 3],
  ["15:15:11", "treasury", "GET /treasury_reconcile", 200, 648, 0],
  ["15:12:54", "vneid", "POST /identity_verify", 200, 204, 0],
  ["15:10:19", "ilis", "GET /land_parcels/{id}", 404, 238, 0],
  ["15:08:43", "business_registry", "POST /organization_verify", 403, 0, 0],
  ["15:06:27", "payment_gateway", "POST /payment_orders", 200, 456, 0],
  ["15:03:58", "court", "GET /court_notices", 403, 0, 0],
  ["15:01:12", "ilis", "GET /land_parcels/{id}", 200, 268, 0],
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

export const MOCK_API_CALLS: readonly ApiCall[] = SEEDS.map(([time, endpoint, op, status, latency, retry], i) => ({
  id: `6f0e0000-0000-4000-8000-0000000005${String(i + 1).padStart(2, "0")}`,
  occurred_at: `2026-12-08T${time}+07:00`,
  endpoint_code: endpoint,
  operation: op,
  http_status: status,
  result_code: status === 200 ? "ok" : status === 403 ? "forbidden" : status === 429 ? "rate_limited" : status === 504 ? "timeout" : "error",
  latency_ms: latency,
  retry_count: retry,
  trace_id: `gia-lap-trace-${i + 1}`,
  message_body_recorded: false,
}));

function guard(permission: string): Response | null {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission) ? null : envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
}

export const apiCallHandlers = [
  http.post(`${BASE}/admin/integrations/api-calls/export`, async () => {
    const r = guard("integration.log.export");
    if (r) return r;
    return HttpResponse.json(
      { data: { id: "6f0e0000-0000-4000-8000-0000000006a1", export_code: "GL-KX-0001", status: "approved", estimated_record_count: MOCK_API_CALLS.length } },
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
    const rows = isEmpty() ? [] : MOCK_API_CALLS;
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

// Handler MSW cho A-11 (task T2.11) theo contracts/openapi/integration-gateway.openapi.yaml:
// GET /admin/sync-errors, GET /admin/sync-errors/{id}, POST /admin/sync-errors/{id}/resolve,
// GET và POST /admin/sync-jobs. GET chịu kịch bản ?msw=; quyền mô phỏng theo role_permission (?msw_role=).
import { http, HttpResponse } from "msw";
import type { components as Ig } from "@/api/generated/integration-gateway";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import { MOCK_SYNC_ERRORS, MOCK_SYNC_JOBS } from "./fixtures-integrations";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { getMockOfficerRole } from "./scenario";

type SyncError = Ig["schemas"]["SyncError"];
type SyncJob = Ig["schemas"]["SyncJob"];

/** Hành động hợp lệ theo mã lỗi (docs/04 QT-I7, đề xuất); sai tổ hợp trả 400 VALIDATION_FAILED. */
const ACTIONS_BY_CODE: Readonly<Record<string, readonly string[]>> = {
  e_mismatch_owner: ["confirm_external", "confirm_platform"],
  e_area_diff: ["confirm_external", "confirm_platform"],
  e_addr_unresolved: ["select_admin_unit"],
  e_treasury_ref: [],
  e_cert_not_found: ["confirm_external", "confirm_platform", "no_action"],
  e_other: ["confirm_external", "confirm_platform", "no_action"],
};
const MANUAL_JOB_TYPES = ["ilis_full", "ilis_delta"];
const OFFICER = { id: "2d8b6e3a-0000-4000-8000-000000000001", full_name: "Cán bộ giả lập", unit_name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" };

// Quyết định đã ghi trong phiên chạy giả lập (không sửa fixture gốc).
let resolved = new Map<string, SyncError>();
let createdJobs: SyncJob[] = [];

export function resetIntegrationMocks(): void {
  resolved = new Map();
  createdJobs = [];
}

function current(): SyncError[] {
  return MOCK_SYNC_ERRORS.map((e) => resolved.get(e.id ?? "") ?? e);
}

/** Người quyết định của dòng nhật ký quyết định xử lý lỗi đồng bộ (actor_officer_id); null khi không biết. */
export function syncDecisionActorId(auditLogId: string): string | null {
  const e = current().find((x) => x.resolution_audit_log_id === auditLogId);
  return e?.resolved_by?.id ?? null;
}

export function pendingSyncErrorCount(): number {
  return current().filter((e) => e.status === "open" || e.status === "investigating").length;
}

function denied(permission: string): Response | null {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission) ? null : envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
}

async function guard(permission: string): Promise<Response | null> {
  return (await scenarioResponse(true)) ?? denied(permission);
}

/** Mảng query style form explode false (a,b); chấp nhận cả dạng lặp tham số. */
function list(p: URLSearchParams, name: string): string[] {
  return p.getAll(name).flatMap((v) => v.split(",")).filter(Boolean);
}

function page(total: number, pageNo: number, size: number) {
  return { page: pageNo, page_size: size, total_items: total, total_pages: total === 0 ? 0 : Math.ceil(total / size) };
}

export const integrationHandlers = [
  http.get(`${BASE}/admin/sync-errors`, async ({ request }) => {
    // Mã quyền đọc parcel.sync.resolve; system_admin không đọc (RLS-07, ràng buộc 9).
    const r = await guard("parcel.sync.resolve");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    const codes = list(p, "error_code");
    const statuses = list(p, "status");
    const endpoint = p.get("endpoint_code");
    let rows = isEmpty() ? [] : current();
    if (codes.length) rows = rows.filter((e) => codes.includes(e.error_code ?? ""));
    if (statuses.length) rows = rows.filter((e) => statuses.includes(e.status ?? ""));
    if (endpoint) rows = rows.filter((e) => e.endpoint_code === endpoint);
    const size = Number(p.get("page_size") ?? "20");
    const pageNo = Math.max(1, Number(p.get("page") ?? "1"));
    return json({ data: rows.slice((pageNo - 1) * size, pageNo * size), meta: page(rows.length, pageNo, size) });
  }),
  http.get(`${BASE}/admin/sync-errors/:id`, async ({ params }) => {
    const r = await guard("parcel.sync.resolve");
    if (r) return r;
    const e = current().find((x) => x.id === params.id);
    return e ? json({ data: e }) : envelope(404, "NOT_FOUND", "Không tìm thấy bản ghi lỗi trong phạm vi dữ liệu của bạn.");
  }),
  http.post(`${BASE}/admin/sync-errors/:id/resolve`, async ({ params, request }) => {
    const d = denied("parcel.sync.resolve");
    if (d) return d;
    const e = current().find((x) => x.id === params.id);
    if (!e) return envelope(404, "NOT_FOUND", "Không tìm thấy bản ghi lỗi.");
    if (e.status === "resolved" || e.status === "ignored") return envelope(409, "CONFLICT", "Bản ghi đã được xử lý.");
    const body = (await request.json()) as { resolution_action?: string; resolution_note?: string; admin_unit_code?: string; unlock_parcel?: boolean };
    if (!body.resolution_action || !(ACTIONS_BY_CODE[e.error_code ?? ""] ?? []).includes(body.resolution_action)) {
      return envelope(400, "VALIDATION_FAILED", "Cách xử lý không hợp lệ cho mã lỗi này.", [{ field: "resolution_action", issue: "Không hợp lệ với mã lỗi." }]);
    }
    if (typeof body.resolution_note !== "string" || body.resolution_note.length < 10) {
      return envelope(400, "VALIDATION_FAILED", "Ghi chú căn cứ tối thiểu 10 ký tự.");
    }
    if (body.resolution_action === "select_admin_unit") {
      const codes = (e.admin_unit_candidates ?? []).map((c) => c.code);
      if (!body.admin_unit_code || !codes.includes(body.admin_unit_code)) {
        return envelope(422, "UNPROCESSABLE_ENTITY", "Đơn vị hành chính phải chọn trong danh sách ứng viên.");
      }
    }
    // QT-I8: no_action chuyển ignored, mọi hành động khác chuyển resolved. QT-I9: khoá ghi mốc là id dòng nhật ký
    // quyết định; vừa ghi thì chưa vào lô nên anchor ở dạng chờ (QT-AP6), không có mã.
    const next: SyncError = {
      ...e,
      status: body.resolution_action === "no_action" ? "ignored" : "resolved",
      resolution_audit_log_id: crypto.randomUUID(),
      anchor: { status: "pending" },
      resolution_action: body.resolution_action,
      resolution_note: body.resolution_note,
      resolved_by: OFFICER,
      resolved_at: new Date().toISOString(),
      locked_parcel: body.unlock_parcel ? false : e.locked_parcel,
      ...(body.resolution_action === "select_admin_unit" ? { admin_unit_code: body.admin_unit_code } : {}),
      version: (e.version ?? 1) + 1,
    };
    resolved.set(e.id ?? "", next);
    return json({ data: next });
  }),
  http.get(`${BASE}/admin/sync-jobs`, async ({ request }) => {
    // Mã quyền integration.log.read; trả toàn thành phố, không lọc theo phường, xã (task T2.C6, CC-184).
    const r = await guard("integration.log.read");
    if (r) return r;
    const p = new URL(request.url).searchParams;
    const rows = isEmpty() ? [] : [...createdJobs, ...MOCK_SYNC_JOBS];
    const size = Number(p.get("page_size") ?? "20");
    const pageNo = Math.max(1, Number(p.get("page") ?? "1"));
    return json({ data: rows.slice((pageNo - 1) * size, pageNo * size), meta: page(rows.length, pageNo, size) });
  }),
  http.post(`${BASE}/admin/sync-jobs`, async ({ request }) => {
    const d = denied("parcel.sync.trigger");
    if (d) return d;
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu header Idempotency-Key.");
    const body = (await request.json()) as { endpoint_code?: string; job_type?: string };
    if (body.endpoint_code !== "ilis" || !MANUAL_JOB_TYPES.includes(body.job_type ?? "")) {
      return envelope(422, "UNPROCESSABLE_ENTITY", "Chỉ đầu nối VNPT iLIS chạy đồng bộ thủ công được (ilis_full, ilis_delta).");
    }
    const now = new Date().toISOString();
    const job: SyncJob = {
      id: crypto.randomUUID(), endpoint_code: "ilis", job_type: body.job_type as SyncJob["job_type"], trigger_kind: "manual",
      triggered_by: OFFICER.id, status: "queued", started_at: null, finished_at: null, records_read: 0, records_matched: 0,
      records_updated: 0, records_error: 0, cursor_from: null, cursor_to: null, error_summary: null, created_at: now, version: 1,
    };
    createdJobs = [job, ...createdJobs];
    return HttpResponse.json({ data: job }, { status: 201 });
  }),
];

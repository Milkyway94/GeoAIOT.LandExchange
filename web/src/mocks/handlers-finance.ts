// Handler MSW cho A-07 Tài chính và đặt cọc (task T3.3), dựng theo contracts/openapi/transaction-service.openapi.yaml.
// transaction-service chưa hiện thực các đường này (T3.2). DỮ LIỆU GIẢ LẬP: không phải số dư hay số thu thật.
import { http } from "msw";
import type { components as Tx } from "@/api/generated/transaction-service";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { checkMockSignature, normalizeIfMatch } from "./handlers-signing";
import { getMockOfficerRole, isMockTreasuryDown } from "./scenario";

type EscrowDeposit = Tx["schemas"]["EscrowDeposit"];
type Recon = Tx["schemas"]["TreasuryReconciliation"];
type ReconStatus = Tx["schemas"]["ReconciliationStatus"];

const eid = (n: number) => `6f0e0000-0000-4000-8000-0000000003${String(n).padStart(2, "0")}`;
const rid = (n: number) => `6f0e0000-0000-4000-8000-0000000004${String(n).padStart(2, "0")}`;

export const MOCK_ADMIN_ESCROW: readonly EscrowDeposit[] = [
  { id: eid(1), case_code: "GL-HS-2026-0001", depositor_name: "Công dân giả lập 01", amount_vnd: 320_000_000, deposited_at: "2026-12-05T10:00:00+07:00", hold_until: "2027-01-04T23:59:59+07:00", status: "holding", version: 1 },
  { id: eid(2), case_code: "GL-HS-2026-0002", depositor_name: "Công dân giả lập 02", amount_vnd: 150_000_000, deposited_at: "2026-12-01T09:30:00+07:00", hold_until: "2026-12-31T23:59:59+07:00", status: "holding", version: 1 },
  { id: eid(3), case_code: "GL-HS-2026-0003", depositor_name: "Công dân giả lập 03", amount_vnd: 190_000_000, deposited_at: "2026-11-28T14:00:00+07:00", hold_until: "2026-12-28T23:59:59+07:00", status: "released", released_at: "2026-12-08T09:00:00+07:00", resolution_basis: "Hợp đồng đã công chứng 06/12 (giả lập)", version: 2 },
  { id: eid(4), case_code: "GL-HS-2026-0004", depositor_name: "Công dân giả lập 04", amount_vnd: 210_000_000, deposited_at: "2026-11-15T08:45:00+07:00", hold_until: null, status: "disputed", dispute_opened_at: "2026-11-30T10:00:00+07:00", dispute_note: "Hai bên chưa thống nhất — tiền giữ nguyên tại Kho bạc (giả lập)", version: 3 },
  { id: eid(5), case_code: "GL-HS-2026-0005", depositor_name: "Công dân giả lập 05", amount_vnd: 84_000_000, deposited_at: "2026-11-22T16:20:00+07:00", hold_until: "2026-12-22T23:59:59+07:00", status: "overdue", dispute_note: null, resolution_basis: "Hai bên chưa ký hợp đồng sau 30 ngày (giả lập)", version: 1 },
  { id: eid(6), case_code: "GL-HS-2026-0006", depositor_name: "Công dân giả lập 06", amount_vnd: 120_000_000, deposited_at: "2026-10-02T09:00:00+07:00", hold_until: null, status: "refunded", refunded_at: "2026-11-02T10:00:00+07:00", resolution_basis: "Hai bên thoả thuận huỷ đặt cọc (giả lập)", version: 2 },
];

export const MOCK_RECONS: readonly Recon[] = [
  { id: rid(1), reconciled_at: "2026-12-08T06:00:00+07:00", treasury_ref: "GL-KB-0001", case_code: null, platform_amount_vnd: null, treasury_amount_vnd: 57_350_000, treasury_memo: "NOP THUE GL HS 1", status: "unmatched_reference", version: 1 },
  { id: rid(2), reconciled_at: "2026-12-08T06:00:00+07:00", treasury_ref: "GL-KB-0002", case_code: null, platform_amount_vnd: null, treasury_amount_vnd: 350_000, treasury_memo: "LE PHI", status: "unmatched_reference", version: 1 },
  { id: rid(3), reconciled_at: "2026-12-08T06:00:00+07:00", treasury_ref: "GL-KB-0003", case_code: "GL-HS-2026-0002", platform_amount_vnd: 14_250_000, treasury_amount_vnd: 14_200_000, difference_vnd: -50_000, status: "amount_mismatch", version: 1 },
  { id: rid(4), reconciled_at: "2026-12-08T06:00:00+07:00", treasury_ref: "GL-KB-0004", case_code: "GL-HS-2026-0001", platform_amount_vnd: 500_000, treasury_amount_vnd: 500_000, status: "matched", version: 1 },
  { id: rid(5), reconciled_at: "2026-12-07T18:00:00+07:00", treasury_ref: "GL-KB-0005", case_code: "GL-HS-2026-0003", platform_amount_vnd: 84_000_000, treasury_amount_vnd: 84_000_000, status: "resolved", resolved_at: "2026-12-07T20:00:00+07:00", resolved_by: { id: "2d8b6e3a-0000-4000-8000-000000000001", full_name: "Cán bộ giả lập" }, resolution_note: "Gán thủ công theo xác nhận của người nộp (giả lập).", version: 2 },
];

const MISMATCH: readonly ReconStatus[] = ["unmatched_reference", "amount_mismatch", "missing_in_treasury", "missing_in_platform"];
let resolvedIds: string[] = [];
/** Trạng thái khoản cọc sau ghi nhận tranh chấp trong phiên giả lập (không sửa mảng gốc). */
let escrowPatches: Readonly<Record<string, Partial<EscrowDeposit>>> = {};
const closeReplays = new Map<string, EscrowDeposit>();

function currentEscrow(): EscrowDeposit[] {
  return MOCK_ADMIN_ESCROW.map((e) => (e.id && escrowPatches[e.id] ? { ...e, ...escrowPatches[e.id] } : e));
}

function patchEscrow(id: string, patch: Partial<EscrowDeposit>): EscrowDeposit | undefined {
  const cur = currentEscrow().find((e) => e.id === id);
  if (!cur) return undefined;
  const next = { ...cur, ...patch, version: (cur.version ?? 1) + 1 };
  escrowPatches = { ...escrowPatches, [id]: { ...escrowPatches[id], ...patch, version: next.version } };
  return next;
}

const vnDay = new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Ho_Chi_Minh", year: "numeric", month: "2-digit", day: "2-digit" });
const ESCROW_STATUSES = ["holding", "released", "refunded", "overdue", "disputed"] as const;
const DATE = /^\d{4}-\d{2}-\d{2}$/;

function guard(permission: string): Response | null {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission) ? null : envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
}

function list(params: URLSearchParams, key: string): string[] {
  return params.getAll(key).flatMap((v) => v.split(",")).filter(Boolean);
}

function currentRecons(): Recon[] {
  return MOCK_RECONS.map((r) => (r.id && resolvedIds.includes(r.id) ? { ...r, status: "resolved" as const, resolved_at: new Date().toISOString() } : r));
}

function paged<T>(rows: readonly T[], params: URLSearchParams) {
  const size = Number(params.get("page_size") ?? "20") || 20;
  const page = Number(params.get("page") ?? "1") || 1;
  return { data: rows.slice((page - 1) * size, page * size), meta: { page, page_size: size, total_items: rows.length, total_pages: Math.ceil(rows.length / size) } };
}

export const financeHandlers = [
  http.get(`${BASE}/admin/escrow`, async ({ request }) => {
    const r = (await scenarioResponse(true)) ?? guard("escrow.read");
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const statuses = list(params, "status");
    const code = (params.get("case_code") ?? "").trim().toUpperCase();
    const from = params.get("deposited_from") ?? "";
    const to = params.get("deposited_to") ?? "";
    if ((from && !DATE.test(from)) || (to && !DATE.test(to)) || code.length > 32) return envelope(400, "VALIDATION_FAILED", "Tham số lọc không hợp lệ.");
    if (from && to && to < from) return envelope(400, "VALIDATION_FAILED", "Ngày nộp “đến” trước ngày “từ”.", [{ field: "deposited_to", issue: "before_from" }]);
    const all = isEmpty() ? [] : currentEscrow();
    const rows = all.filter((e) => {
      if (statuses.length && !statuses.includes(e.status ?? "")) return false;
      if (code && !(e.case_code ?? "").startsWith(code)) return false;
      const day = e.deposited_at ? vnDay.format(new Date(e.deposited_at)) : "";
      if (from && day < from) return false;
      if (to && day > to) return false;
      return true;
    });
    const holding = all.filter((e) => e.status === "holding" || e.status === "overdue" || e.status === "disputed");
    const page = paged(rows, params);
    const mismatch = isEmpty() ? 0 : currentRecons().filter((x) => x.status && MISMATCH.includes(x.status)).length;
    return json({
      ...page,
      meta: {
        ...page.meta,
        holding_count: holding.length,
        holding_total_vnd: holding.reduce((s, e) => s + (e.amount_vnd ?? 0), 0),
        pending_reconciliation_count: isEmpty() ? 0 : 2,
        mismatch_count: mismatch,
        last_reconciled_at: isEmpty() ? null : "2026-12-08T06:00:00+07:00",
        treasury_account_masked: "•••• 0001",
      },
    });
  }),

  // EscrowSummary (QT-F24): kỳ thu ngân sách from, to (vắng thì đầu tháng đến hôm nay); đủ năm khoá escrow_by_status.
  http.get(`${BASE}/admin/escrow/summary`, async ({ request }) => {
    const r = (await scenarioResponse(true)) ?? guard("escrow.read");
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const today = vnDay.format(new Date());
    const from = params.get("from") ?? `${today.slice(0, 8)}01`;
    const to = params.get("to") ?? today;
    if (!DATE.test(from) || !DATE.test(to)) return envelope(400, "VALIDATION_FAILED", "Ngày không hợp lệ.");
    if (to < from) return envelope(400, "VALIDATION_FAILED", "Cuối kỳ trước đầu kỳ.", [{ field: "to", issue: "before_from" }]);
    const all = isEmpty() ? [] : currentEscrow();
    const byStatus = Object.fromEntries(
      ESCROW_STATUSES.map((st) => {
        const rows = all.filter((e) => e.status === st);
        return [st, { count: rows.length, total_vnd: rows.reduce((s2, e) => s2 + (e.amount_vnd ?? 0), 0) }];
      }),
    );
    const held = all.filter((e) => e.status === "holding" || e.status === "overdue" || e.status === "disputed");
    const mismatch = isEmpty() ? 0 : currentRecons().filter((x) => x.status && MISMATCH.includes(x.status)).length;
    return json({
      data: {
        escrow_by_status: byStatus,
        holding_total_vnd: held.reduce((s2, e) => s2 + (e.amount_vnd ?? 0), 0),
        revenue_period: { from, to, collected_vnd: isEmpty() ? 0 : 71_350_000 },
        pending_reconciliation_count: isEmpty() ? 0 : 2,
        // Tài khoản tạm giữ đã che (QT-F24, T3.C2); số giả lập.
        treasury_account_masked: "•••• 0001",
        mismatch_count: mismatch,
        last_reconciled_at: isEmpty() ? null : "2026-12-08T06:00:00+07:00",
      },
    });
  }),

  // Ghi nhận mở tranh chấp (QT-F16): holding|overdue -> disputed, If-Match là version khoản cọc.
  http.post(`${BASE}/admin/escrow/:id/dispute`, async ({ params, request }) => {
    const r = guard("escrow.dispute.record");
    if (r) return r;
    const cur = currentEscrow().find((e) => e.id === params.id);
    if (!cur?.id) return envelope(404, "NOT_FOUND", "Không tìm thấy khoản cọc trong phạm vi của bạn.");
    if (normalizeIfMatch(request.headers.get("If-Match")) !== String(cur.version)) return envelope(409, "CONFLICT_STALE_VERSION", "Khoản cọc vừa thay đổi ở nơi khác. Tải lại để xem bản mới nhất.");
    const body = (await request.json()) as Record<string, unknown>;
    const note = typeof body.dispute_note === "string" ? body.dispute_note.trim() : "";
    if (Object.keys(body).some((k) => k !== "dispute_note") || !note || note.length > 2000) {
      return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu không hợp lệ.", [{ field: "dispute_note", issue: "required" }]);
    }
    if (cur.status !== "holding" && cur.status !== "overdue") return envelope(422, "UNPROCESSABLE", "Khoản cọc không ở trạng thái ghi nhận tranh chấp được.");
    const next = patchEscrow(cur.id, { status: "disputed", dispute_opened_at: new Date().toISOString(), dispute_note: note });
    return json({ data: next });
  }),

  // Ghi nhận căn cứ đóng tranh chấp (QT-F17): disputed -> holding, ký số escrow.dispute_close, Idempotency-Key bắt buộc.
  http.post(`${BASE}/admin/escrow/:id/dispute/close`, async ({ params, request }) => {
    const r = guard("escrow.dispute.record");
    if (r) return r;
    const key = request.headers.get("Idempotency-Key");
    if (!key) return envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
    const replay = closeReplays.get(key);
    if (replay) return json({ data: replay });
    const cur = currentEscrow().find((e) => e.id === params.id);
    if (!cur?.id) return envelope(404, "NOT_FOUND", "Không tìm thấy khoản cọc trong phạm vi của bạn.");
    if (normalizeIfMatch(request.headers.get("If-Match")) !== String(cur.version)) return envelope(409, "CONFLICT_STALE_VERSION", "Khoản cọc vừa thay đổi ở nơi khác. Tải lại để xem bản mới nhất.");
    const body = (await request.json()) as Record<string, unknown>;
    const allowed = ["resolution_kind", "resolution_basis", "document_no", "document_date", "document_sha256", "signature"];
    const valid =
      Object.keys(body).every((k) => allowed.includes(k)) &&
      (body.resolution_kind === "parties_agreement_notarized" || body.resolution_kind === "court_judgment") &&
      typeof body.resolution_basis === "string" && body.resolution_basis.trim() !== "" &&
      typeof body.document_no === "string" && body.document_no.trim() !== "" &&
      typeof body.document_date === "string" && DATE.test(body.document_date) &&
      typeof body.document_sha256 === "string" && /^[0-9a-f]{64}$/.test(body.document_sha256);
    if (!valid) return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu không hợp lệ.");
    if (cur.status !== "disputed") return envelope(422, "UNPROCESSABLE", "Khoản cọc không ở trạng thái tranh chấp.");
    const sig = checkMockSignature(request, body, { actionCode: "escrow.dispute_close", targetType: "escrow_deposit", targetId: cur.id, useIfMatch: true });
    if (sig) return sig;
    const next = patchEscrow(cur.id, {
      status: "holding",
      dispute_closed_at: new Date().toISOString(),
      dispute_resolution_kind: body.resolution_kind as EscrowDeposit["dispute_resolution_kind"],
      dispute_resolution_document_no: String(body.document_no),
      dispute_resolution_document_date: String(body.document_date),
      resolution_basis: String(body.resolution_basis),
    });
    if (next) closeReplays.set(key, next);
    return json({ data: next });
  }),

  http.get(`${BASE}/admin/reconciliations`, async ({ request }) => {
    const r = (await scenarioResponse(true)) ?? guard("treasury.reconcile.read");
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const statuses = list(params, "status");
    const rows = (isEmpty() ? [] : currentRecons()).filter((x) => statuses.length === 0 || statuses.includes(x.status ?? ""));
    return json(paged(rows, params));
  }),

  http.post(`${BASE}/admin/reconciliations/run`, async ({ request }) => {
    const r = guard("treasury.reconcile.run");
    if (r) return r;
    const body = (await request.json().catch(() => null)) as Record<string, unknown> | null;
    if (!body || typeof body !== "object" || Object.keys(body).length > 0) {
      return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu phải là đối tượng rỗng; cửa sổ sao kê do hệ thống tính.");
    }
    if (isMockTreasuryDown()) return envelope(502, "INTEGRATION_UNAVAILABLE", "Đầu nối Kho bạc đang không phản hồi.");
    // ReconciliationRunResult (QT-F20); thân phải là đối tượng rỗng. Số liệu giả lập.
    return json({
      data: { statement_from: "2026-12-05", statement_to: "2026-12-08", line_count: 12, already_reconciled_count: 3, matched_count: 6, mismatch_count: 2, missing_in_treasury_count: 1 },
    });
  }),

  http.post(`${BASE}/admin/reconciliations/:id/resolve`, async ({ params, request }) => {
    const r = guard("escrow.manual_match");
    if (r) return r;
    const row = currentRecons().find((x) => x.id === params.id);
    if (!row) return envelope(404, "NOT_FOUND", "Không tìm thấy kết quả đối soát.");
    if (!row.status || !MISMATCH.includes(row.status)) return envelope(422, "UNPROCESSABLE", "Dòng đối soát này không ở trạng thái lệch.");
    const body = (await request.json()) as { resolution_action: string; resolution_note: string };
    if ((body.resolution_note ?? "").trim().length < 10) {
      return envelope(400, "VALIDATION_FAILED", "Ghi chú xử lý tối thiểu 10 ký tự.", [{ field: "resolution_note", issue: "too_short" }]);
    }
    resolvedIds = [...resolvedIds, String(params.id)];
    return json({ data: { ...row, status: "resolved", resolution_note: body.resolution_note, resolved_at: new Date().toISOString() } });
  }),
];

export function resetFinanceMock(): void {
  resolvedIds = [];
  escrowPatches = {};
  closeReplays.clear();
}

// Handler MSW cho A-07 Tài chính và đặt cọc (task T3.3), dựng theo contracts/openapi/transaction-service.openapi.yaml.
// transaction-service chưa hiện thực các đường này (T3.2). DỮ LIỆU GIẢ LẬP: không phải số dư hay số thu thật.
import { http } from "msw";
import type { components as Tx } from "@/api/generated/transaction-service";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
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
    const all = isEmpty() ? [] : MOCK_ADMIN_ESCROW;
    const rows = all.filter((e) => statuses.length === 0 || statuses.includes(e.status ?? ""));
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

  http.get(`${BASE}/admin/reconciliations`, async ({ request }) => {
    const r = (await scenarioResponse(true)) ?? guard("treasury.reconcile.read");
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const statuses = list(params, "status");
    const rows = (isEmpty() ? [] : currentRecons()).filter((x) => statuses.length === 0 || statuses.includes(x.status ?? ""));
    return json(paged(rows, params));
  }),

  http.post(`${BASE}/admin/reconciliations/run`, async () => {
    const r = guard("treasury.reconcile.run");
    if (r) return r;
    if (isMockTreasuryDown()) return envelope(502, "INTEGRATION_UNAVAILABLE", "Đầu nối Kho bạc đang không phản hồi.");
    return json({ data: { started_at: new Date().toISOString() } });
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
}

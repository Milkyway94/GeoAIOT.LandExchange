// Handler MSW cho đợt rà soát quyền (A-08) theo contracts/openapi/identity-service.openapi.yaml:
// GET, POST /admin/access-reviews; POST /admin/access-reviews/{id}/close (If-Match, task T2.C5);
// POST /admin/users/{id}/access-review (task T2.C5). Trạng thái giữ trong phiên chạy giả lập, không sửa fixture.
import { http, HttpResponse } from "msw";
import type { components as Id } from "@/api/generated/identity-service";
import { MOCK_ACCESS_REVIEWS, MOCK_BRANCHES, MOCK_USERS, ROLE_PERMISSIONS } from "./fixtures-admin";
import { mockOfficer } from "./fixtures";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { getMockOfficerRole } from "./scenario";

type AccessReview = Id["schemas"]["AccessReview"];

let reviews: AccessReview[] = [...MOCK_ACCESS_REVIEWS];
/** Tài khoản đã đánh dấu theo đợt: khoá `${reviewId}:${officerId}`. */
let marked = new Set<string>();
/** Ngày rà soát ghi trong phiên giả lập (officer.last_access_review_at), đè lên fixture MOCK_USERS. */
let reviewDates = new Map<string, string>();

export function resetAccessReviewMocks(): void {
  reviews = [...MOCK_ACCESS_REVIEWS];
  marked = new Set();
  reviewDates = new Map();
}

/** Bản sao tài khoản kèm last_access_review_at mới nhất trong phiên giả lập (GET /admin/users). */
export function withReviewDate<T extends { id?: string; last_access_review_at?: string | null }>(u: T): T {
  const d = u.id ? reviewDates.get(u.id) : undefined;
  return d ? { ...u, last_access_review_at: d } : u;
}

function denied(permission: string): Response | null {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission) ? null : envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
}

function self() {
  const o = mockOfficer(getMockOfficerRole());
  return { id: o.id, full_name: o.full_name, unit_name: o.unit_name };
}

function covers(r: AccessReview, officerId: string): boolean {
  const u = MOCK_USERS.find((x) => x.id === officerId);
  if (!u || r.status !== "open") return false;
  return r.scope_kind === "city" || u.registry_branch?.id === r.registry_branch?.id;
}

function replace(next: AccessReview): void {
  reviews = reviews.map((r) => (r.id === next.id ? next : r));
}

export const accessReviewHandlers = [
  http.get(`${BASE}/admin/access-reviews`, async () => {
    const r = (await scenarioResponse(true)) ?? denied("user.list");
    if (r) return r;
    const rows = isEmpty() ? [] : reviews;
    return json({ data: rows, meta: { page: 1, page_size: 20, total_items: rows.length, total_pages: rows.length === 0 ? 0 : 1 } });
  }),
  http.post(`${BASE}/admin/access-reviews`, async ({ request }) => {
    const d = denied("user.review.open");
    if (d) return d;
    const body = (await request.json()) as { scope_kind?: "city" | "branch"; registry_branch_id?: string; due_date?: string; note?: string };
    if (!body.scope_kind || !body.due_date) return envelope(400, "VALIDATION_FAILED", "Cần phạm vi và hạn hoàn thành.");
    const branch = MOCK_BRANCHES.find((b) => b.id === body.registry_branch_id);
    const dup = reviews.some((x) => x.status === "open" && x.scope_kind === body.scope_kind && (x.registry_branch?.id ?? null) === (branch?.id ?? null));
    if (dup) return envelope(409, "CONFLICT", "Phạm vi này đang có một đợt rà soát mở.");
    const created: AccessReview = {
      id: crypto.randomUUID(), scope_kind: body.scope_kind,
      registry_branch: branch ? { id: branch.id, branch_code: branch.branch_code, name: branch.name } : null,
      status: "open", opened_by: self(), opened_at: new Date().toISOString(), due_date: body.due_date, closed_at: null, closed_by: null,
      note: body.note ?? null, account_count: MOCK_USERS.length, reviewed_count: 0, version: 1,
    };
    reviews = [created, ...reviews];
    return HttpResponse.json({ data: created }, { status: 201 });
  }),
  http.post(`${BASE}/admin/access-reviews/:id/close`, async ({ params, request }) => {
    const d = denied("user.review.open");
    if (d) return d;
    const r = reviews.find((x) => x.id === params.id);
    if (!r) return envelope(404, "NOT_FOUND", "Không tìm thấy đợt rà soát.");
    if (request.headers.get("If-Match") !== String(r.version ?? "")) {
      return envelope(409, "CONFLICT_STALE_VERSION", "Đợt rà soát đã được cập nhật ở nơi khác. Tải lại để xem bản mới nhất.");
    }
    if (r.status === "closed") return json({ data: r });
    const body = (await request.json()) as { note?: string | null };
    if (r.reviewed_count < r.account_count && !(body.note ?? "").trim()) {
      return envelope(400, "VALIDATION_FAILED", "Còn tài khoản chưa rà soát: cần ghi chú đóng đợt.", [{ field: "note", issue: "Bắt buộc khi còn tài khoản chưa rà soát." }]);
    }
    const next: AccessReview = { ...r, status: "closed", closed_at: new Date().toISOString(), closed_by: self(), version: (r.version ?? 1) + 1 };
    replace(next);
    return json({ data: next });
  }),
  http.post(`${BASE}/admin/users/:id/access-review`, async ({ params, request }) => {
    const d = denied("user.review.open");
    if (d) return d;
    const officerId = String(params.id);
    if (!MOCK_USERS.some((u) => u.id === officerId)) return envelope(404, "NOT_FOUND", "Không tìm thấy tài khoản.");
    if (officerId === self().id) return envelope(403, "PERMISSION_DENIED", "Không tự rà soát tài khoản của chính mình.");
    const body = (await request.json()) as { access_review_id?: string; outcome?: string; note?: string | null };
    if (body.outcome !== "confirmed" && body.outcome !== "adjusted") {
      return envelope(400, "VALIDATION_FAILED", "Kết quả rà soát không hợp lệ.", [{ field: "outcome", issue: "Chọn confirmed hoặc adjusted." }]);
    }
    const r = reviews.find((x) => x.id === body.access_review_id);
    if (!r || !covers(r, officerId)) {
      return envelope(400, "VALIDATION_FAILED", "Đợt rà soát không mở hoặc không bao tài khoản này.", [{ field: "access_review_id", issue: "Đợt không hợp lệ." }]);
    }
    const key = `${r.id}:${officerId}`;
    if (!marked.has(key)) {
      marked.add(key);
      replace({ ...r, reviewed_count: Math.min(r.account_count, r.reviewed_count + 1) });
    }
    const today = new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Ho_Chi_Minh" }).format(new Date());
    reviewDates.set(officerId, today);
    return json({ data: { officer_id: officerId, last_access_review_at: today, access_review_id: r.id } });
  }),
];

// Logic thuần của rà soát quyền định kỳ ở A-08 (AC-034): chọn đợt đang mở bao tài khoản, kiểm thân
// POST /admin/users/{id}/access-review và POST /admin/access-reviews/{id}/close (task T2.C5, đề xuất).
import type { components as Id, paths as IdPaths } from "@/api/generated/identity-service";

export type AccessReview = Id["schemas"]["AccessReview"];
type Officer = Id["schemas"]["OfficerSelf"];
export type MarkBody = IdPaths["/admin/users/{id}/access-review"]["post"]["requestBody"]["content"]["application/json"];
export type ReviewOutcome = MarkBody["outcome"];
export type CloseBody = IdPaths["/admin/access-reviews/{id}/close"]["post"]["requestBody"]["content"]["application/json"];

/** Độ dài tối đa của ghi chú (maxLength 2000 ở cả hai thân yêu cầu). */
export const REVIEW_NOTE_MAX = 2000;

export const REVIEW_OUTCOME_LABEL: Readonly<Record<ReviewOutcome, { label: string; hint: string }>> = {
  confirmed: { label: "Giữ nguyên quyền", hint: "Vai trò và phạm vi hiện có đúng với nhân sự thực tế." },
  adjusted: { label: "Đã điều chỉnh", hint: "Đã sửa vai trò, phạm vi dữ liệu hoặc khoá tài khoản trong đợt này." },
};

/**
 * Đợt đang mở bao tài khoản: đợt toàn thành phố, hoặc đợt của chi nhánh phụ trách tài khoản.
 * Ưu tiên đợt của chi nhánh khi cả hai cùng mở. Không có thì null (không hiện thao tác rà soát).
 */
export function reviewForOfficer(officer: Pick<Officer, "registry_branch">, reviews: readonly AccessReview[]): AccessReview | null {
  const open = reviews.filter((r) => r.status === "open");
  const branchId = officer.registry_branch?.id;
  const byBranch = branchId ? open.find((r) => r.scope_kind === "branch" && r.registry_branch?.id === branchId) : undefined;
  return byBranch ?? open.find((r) => r.scope_kind === "city") ?? null;
}

const TZ = "Asia/Ho_Chi_Minh";
/** Ngày dạng YYYY-MM-DD theo Asia/Ho_Chi_Minh (en-CA cho đúng thứ tự năm-tháng-ngày). */
const ymdFmt = new Intl.DateTimeFormat("en-CA", { timeZone: TZ, year: "numeric", month: "2-digit", day: "2-digit" });

/** Ngày mở đợt theo Asia/Ho_Chi_Minh; null khi không đọc được. */
export function reviewOpenedDate(review: Pick<AccessReview, "opened_at">): string | null {
  const t = Date.parse(review.opened_at);
  return Number.isNaN(t) ? null : ymdFmt.format(new Date(t));
}

/**
 * Tài khoản đã rà soát trong đợt: last_access_review_at (ngày, Asia/Ho_Chi_Minh) không trước ngày mở đợt
 * (opened_at theo Asia/Ho_Chi_Minh), cùng quy tắc máy chủ đếm reviewed_count (docs/04 mục 3.15, task T2.C8).
 */
export function reviewedInReview(officer: Pick<Officer, "last_access_review_at">, review: Pick<AccessReview, "opened_at">): boolean {
  const reviewed = officer.last_access_review_at;
  const opened = reviewOpenedDate(review);
  if (!reviewed || !opened || !/^\d{4}-\d{2}-\d{2}$/.test(reviewed)) return false;
  return reviewed >= opened;
}

/** Người gọi không tự đánh dấu chính mình (máy chủ trả 403): ẩn thao tác ở giao diện. */
export function canMarkOfficer(officerId: string | undefined, selfId: string | undefined): boolean {
  return Boolean(officerId) && officerId !== selfId;
}

export function buildMarkBody(reviewId: string, outcome: ReviewOutcome, note: string): MarkBody {
  const n = note.trim();
  return { access_review_id: reviewId, outcome, ...(n ? { note: n } : {}) };
}

/** Còn tài khoản chưa rà soát thì ghi chú đóng đợt là bắt buộc. */
export function closeNoteRequired(review: Pick<AccessReview, "account_count" | "reviewed_count">): boolean {
  return review.reviewed_count < review.account_count;
}

/** Lỗi trước khi gửi yêu cầu đóng đợt; null khi hợp lệ. */
export function closeReviewError(review: Pick<AccessReview, "account_count" | "reviewed_count">, note: string): string | null {
  if (note.length > REVIEW_NOTE_MAX) return `Ghi chú tối đa ${REVIEW_NOTE_MAX} ký tự.`;
  if (closeNoteRequired(review) && !note.trim()) return "Còn tài khoản chưa rà soát: ghi rõ lý do đóng đợt.";
  return null;
}

export function buildCloseBody(note: string): CloseBody {
  const n = note.trim();
  return { note: n ? n : null };
}

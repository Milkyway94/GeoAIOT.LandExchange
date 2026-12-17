// Logic hiển thị chi tiết hồ sơ của công dân (C-10). Hàm thuần, có kiểm thử đơn vị.
// rejected và returned kéo theo nghĩa vụ hành chính khác nhau — không dùng lẫn (CLAUDE.md).
import type { components } from "@/api/generated/transaction-service";
import type { BadgeTone, CaseState } from "@/design/status";
import { anchorView, type AnchorView } from "@/features/listing/listingView";

type CaseTimelineEntry = components["schemas"]["CaseTimelineEntry"];
type DocumentReviewStatus = components["schemas"]["DocumentReviewStatus"];
type CitizenCaseDetail = components["schemas"]["CitizenCaseDetail"];

/** Thời hạn khiếu nại quyết định từ chối theo docs/01 và CLAUDE.md: 30 ngày. */
export const COMPLAINT_WINDOW_DAYS = 30;

export type ClosureView =
  | {
      kind: "rejected";
      decidedAt: string | null;
      reasonName: string | null;
      legalBasis: string | null;
      /** Hạn khiếu nại do máy chủ tính theo appeal_days của mẫu lý do; null thì hiển thị quy tắc 30 ngày. */
      appealDeadlineAt: string | null;
    }
  | { kind: "returned"; decidedAt: string | null; note: string | null }
  | { kind: "cancelled"; decidedAt: string | null }
  | { kind: "suspended"; decidedAt: string | null; note: string | null };

function lastEntryTo(timeline: readonly CaseTimelineEntry[], state: CaseState): CaseTimelineEntry | undefined {
  return [...timeline]
    .filter((e) => e.to_state === state)
    .sort((a, b) => Date.parse(b.occurred_at ?? "") - Date.parse(a.occurred_at ?? ""))[0];
}

/**
 * Khối giải thích khi hồ sơ dừng hoặc đóng. Lý do từ chối lấy đúng từ `reject_reason` (lý do mẫu kèm căn cứ pháp lý,
 * ràng buộc 7); không tự dựng lý do. Trạng thái luồng chính trả null.
 */
export function closureView(
  state: CaseState | undefined,
  timeline: readonly CaseTimelineEntry[],
  rejectReason?: CitizenCaseDetail["reject_reason"],
): ClosureView | null {
  if (!state) return null;
  if (state === "rejected") {
    const e = lastEntryTo(timeline, "rejected");
    return {
      kind: "rejected",
      decidedAt: e?.occurred_at ?? null,
      reasonName: rejectReason?.name ?? e?.reject_reason?.name ?? null,
      legalBasis: rejectReason?.legal_basis ?? e?.reject_reason?.legal_basis ?? null,
      appealDeadlineAt: rejectReason?.appeal_deadline_at ?? null,
    };
  }
  if (state === "returned") {
    const e = lastEntryTo(timeline, "returned");
    return { kind: "returned", decidedAt: e?.occurred_at ?? null, note: e?.reason_text ?? null };
  }
  if (state === "cancelled") return { kind: "cancelled", decidedAt: lastEntryTo(timeline, "cancelled")?.occurred_at ?? null };
  if (state === "suspended") {
    const e = lastEntryTo(timeline, "suspended");
    return { kind: "suspended", decidedAt: e?.occurred_at ?? null, note: e?.reason_text ?? null };
  }
  return null;
}

/** Rút hồ sơ chỉ gọi được khi còn ở draft hoặc submitted (docs/07 C-10, BR-007). */
export function canWithdraw(state: CaseState | undefined): boolean {
  return state === "draft" || state === "submitted";
}

/** Số ngày còn lại tới hạn (làm tròn lên); quá hạn trả số âm hoặc 0. */
export function daysLeft(dueIso: string | null | undefined, now: Date): number | null {
  if (!dueIso) return null;
  const due = Date.parse(dueIso);
  if (Number.isNaN(due)) return null;
  return Math.ceil((due - now.getTime()) / (24 * 3600 * 1000));
}

export interface DocumentRowView {
  label: string;
  tone: BadgeTone;
  needsResubmit: boolean;
}

const REVIEW_VIEW: Record<DocumentReviewStatus, DocumentRowView> = {
  pending: { label: "Chờ kiểm tra", tone: "i", needsResubmit: false },
  accepted: { label: "Hợp lệ", tone: "ok", needsResubmit: false },
  rejected: { label: "Không hợp lệ", tone: "e", needsResubmit: true },
  resubmit_required: { label: "Cần nộp lại", tone: "e", needsResubmit: true },
};

export function documentRowView(status: DocumentReviewStatus | undefined): DocumentRowView {
  return status ? REVIEW_VIEW[status] : { label: "Chưa có kết quả", tone: "m", needsResubmit: false };
}

/** Tên hiển thị của bước trong diễn biến xử lý theo trạng thái chuyển tới. */
export const TIMELINE_TITLE: Readonly<Record<CaseState, string>> = {
  draft: "Lập hồ sơ nháp",
  submitted: "Bạn đã nộp hồ sơ",
  received: "Cơ quan đã tiếp nhận hồ sơ",
  verifying: "Bắt đầu xác thực pháp lý",
  pending_leader_approval: "Chờ lãnh đạo đơn vị duyệt",
  published: "Hồ sơ đã được duyệt",
  deposit_held: "Đã đặt cọc",
  contract_signing: "Đang công chứng hợp đồng",
  registering: "Đang đăng bộ, sang tên",
  completed: "Hoàn tất, cấp Giấy chứng nhận mới",
  awaiting_supplement: "Yêu cầu bổ sung hồ sơ",
  suspended: "Hồ sơ tạm dừng",
  rejected: "Hồ sơ bị từ chối",
  returned: "Hồ sơ bị trả lại",
  cancelled: "Bạn đã rút hồ sơ",
};

type PublicAnchorRef = components["schemas"]["PublicAnchorRef"];

/**
 * Mốc sổ cái của hồ sơ theo quy tắc QT-L5 (dùng chung anchorView của C-04): chỉ hiện mã khi status = confirmed
 * VÀ có verification_code; không bao giờ dựng mã giả. Nguồn là CitizenCaseDetail.decision_anchor (mốc của quyết định
 * gần nhất); null khi hồ sơ chưa có quyết định nào cần ghi mốc.
 */
export function caseAnchorView(anchor: PublicAnchorRef | null | undefined): AnchorView {
  const v = anchorView(anchor);
  if (!anchor?.status) return { ...v, label: "Chưa có mã xác minh cho hồ sơ này" };
  return v;
}

/** Diễn biến mới nhất lên đầu; bỏ ghi chú nội bộ (không hiển thị cho công dân). */
export function visibleTimeline(timeline: readonly CaseTimelineEntry[]): CaseTimelineEntry[] {
  return timeline
    .filter((e) => !e.is_internal_note)
    .sort((a, b) => Date.parse(b.occurred_at ?? "") - Date.parse(a.occurred_at ?? ""));
}

/**
 * Địa chỉ tel: cho nút "Gọi" của khối cơ quan đang xử lý (M-CitizenCaseDetail). Số lấy từ
 * handling_agency.registry_branch.phone (RegistryBranchContact, T4.C2); vắng hoặc không đủ chữ số thì không có nút —
 * không hiện số giả.
 */
export function agencyTelUrl(phone: string | null | undefined): string | null {
  if (!phone) return null;
  const trimmed = phone.trim();
  const digits = trimmed.replace(/[\s.()-]/g, "");
  if (!/^\+?[0-9]{3,15}$/.test(digits)) return null;
  return `tel:${digits}`;
}

// Bảng ánh xạ duy nhất từ enum case_state sang nhãn tiếng Việt và sắc thái (UI-02, docs/07 mục 7).
// Enum lấy từ db/common/migrations/V001__init.sql qua kiểu sinh từ contracts/openapi.
// Nhãn theo docs/03 mục 6.1 và docs/01 mục 3.
import type { components } from "@/api/generated/transaction-service";

export type CaseState = components["schemas"]["CaseState"];
export type CaseType = components["schemas"]["CaseType"];
export type BadgeTone = "ok" | "w" | "e" | "i" | "m";

export interface CaseStateView {
  label: string;
  tone: BadgeTone;
  /** Giải thích ngắn hiển thị kèm nhãn khi cần (title, mô tả). */
  hint: string;
}

/** Thứ tự đúng như enum trong migration; kiểm thử so khớp danh sách này. */
export const CASE_STATES: readonly CaseState[] = [
  "draft",
  "submitted",
  "received",
  "verifying",
  "pending_leader_approval",
  "published",
  "deposit_held",
  "contract_signing",
  "registering",
  "completed",
  "awaiting_supplement",
  "suspended",
  "rejected",
  "returned",
  "cancelled",
] as const;

/** Hình thức có bước công bố tin rao bán và đặt cọc (docs/01 mục 3.5). */
const LISTING_CASE_TYPES: readonly CaseType[] = ["transfer"];

const BASE: Record<CaseState, CaseStateView> = {
  draft: { label: "Nháp", tone: "m", hint: "Công dân đang khai, chưa gửi" },
  submitted: {
    label: "Đã gửi, chờ tiếp nhận",
    tone: "i",
    hint: "Chờ Ủy ban nhân dân cấp xã tiếp nhận",
  },
  received: { label: "Đã tiếp nhận", tone: "i", hint: "Đã tiếp nhận, chờ phân công" },
  verifying: {
    label: "Đang xác thực pháp lý",
    tone: "w",
    hint: "Cán bộ xác thực tại chi nhánh Văn phòng Đăng ký đất đai đang xử lý",
  },
  pending_leader_approval: {
    label: "Chờ lãnh đạo duyệt",
    tone: "w",
    hint: "Giá trị vượt ngưỡng, cần lãnh đạo đơn vị duyệt",
  },
  published: { label: "Đang công bố tin", tone: "ok", hint: "Tin rao bán đang công khai trên sàn" },
  deposit_held: { label: "Đã đặt cọc", tone: "i", hint: "Tiền cọc giữ tại Kho bạc Nhà nước" },
  contract_signing: { label: "Đang công chứng", tone: "i", hint: "Tổ chức công chứng đang xử lý" },
  registering: {
    label: "Đang đăng bộ, sang tên",
    tone: "i",
    hint: "Chi nhánh Văn phòng Đăng ký đất đai đang đăng bộ",
  },
  completed: { label: "Hoàn tất", tone: "ok", hint: "Đã cấp Giấy chứng nhận mới" },
  awaiting_supplement: {
    label: "Chờ bổ sung",
    tone: "w",
    hint: "Công dân bổ sung giấy tờ trong 15 ngày",
  },
  suspended: { label: "Tạm dừng", tone: "w", hint: "Tạm dừng do tranh chấp hoặc ngăn chặn" },
  // rejected và returned kéo theo nghĩa vụ hành chính khác nhau — không dùng lẫn (CLAUDE.md).
  rejected: {
    label: "Bị từ chối",
    tone: "e",
    hint: "Từ chối về nội dung; công dân có quyền khiếu nại trong 30 ngày",
  },
  returned: {
    label: "Bị trả lại",
    tone: "w",
    hint: "Trả lại vì quá hạn bổ sung; công dân nộp hồ sơ mới",
  },
  cancelled: { label: "Đã thu hồi", tone: "m", hint: "Công dân tự thu hồi hồ sơ" },
};

/**
 * Nhãn trạng thái hồ sơ. Với bốn hình thức không có bước công bố tin, `published`
 * nghĩa là "đã duyệt, chờ công chứng" (docs/01 mục 3, docs/03 mục 6.1).
 */
export function caseStateView(state: CaseState, caseType: CaseType): CaseStateView {
  // caseType bắt buộc: thiếu nó thì không biết `published` mang nghĩa nào.
  if (state === "published" && !LISTING_CASE_TYPES.includes(caseType)) {
    return {
      label: "Đã duyệt, chờ công chứng",
      tone: "ok",
      hint: "Hồ sơ đã duyệt, không sinh tin rao bán; chờ công chứng hợp đồng",
    };
  }
  return BASE[state];
}

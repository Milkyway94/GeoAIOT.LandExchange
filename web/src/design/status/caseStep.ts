// Tám bước hiển thị và bảy bước nghiệp vụ — bảng ánh xạ docs/07 mục 2 (gốc docs/03 mục 6.1).
// Giao diện ưu tiên step_no máy chủ trả về; chỉ dùng bảng này khi phản hồi không có step_no.
import type { CaseState, CaseType } from "./caseState";

export type StepLabelSet = "main" | "citizen";

/**
 * Hai bộ nhãn trên artboard. CẦN CHỐT: CC-118 — chọn bộ nhãn nào cho cổng nào;
 * tới khi chốt, mỗi màn dùng đúng bộ nhãn trên artboard của nó (docs/07 mục 2).
 */
export const STEP_LABELS: Readonly<Record<StepLabelSet, readonly string[]>> = {
  // Main.dc.html, CaseDetail.dc.html, TransactionCases.dc.html
  main: ["Nháp", "Gửi duyệt", "Xác thực PL", "Đăng sàn", "Đặt cọc", "Ký hợp đồng", "Đăng bộ", "Hoàn tất"],
  // CitizenCaseDetail.dc.html, TransactionTypeSelect.dc.html
  citizen: [
    "Lập hồ sơ",
    "Cơ quan tiếp nhận",
    "Xác thực pháp lý",
    "Công bố trên sàn",
    "Đặt cọc",
    "Công chứng hợp đồng",
    "Nộp thuế và đăng bộ",
    "Nhận GCN mới",
  ],
};

/** case_state ở luồng chính → bước hiển thị 1..8 (cột cuối bảng docs/07 mục 2). */
const STATE_STEP: Partial<Record<CaseState, number>> = {
  draft: 1,
  submitted: 2,
  received: 2,
  verifying: 3,
  pending_leader_approval: 3,
  published: 4,
  deposit_held: 5,
  contract_signing: 6,
  registering: 7,
  completed: 8,
};

/** Trạng thái dừng hoặc đóng: hiển thị tại bước nơi hồ sơ dừng, kèm nhãn trạng thái riêng. */
export const PAUSED_OR_CLOSED: readonly CaseState[] = [
  "awaiting_supplement",
  "suspended",
  "rejected",
  "returned",
  "cancelled",
];

/**
 * Bước hiển thị (1..8). `stepNo` từ phản hồi API thắng; với trạng thái dừng hoặc đóng mà API
 * không trả step_no thì trả null — giao diện không tự suy luận bước đã dừng (docs/07 mục 2).
 */
export function displayStep(state: CaseState, stepNo?: number | null): number | null {
  if (typeof stepNo === "number" && stepNo >= 1 && stepNo <= 8) return stepNo;
  return STATE_STEP[state] ?? null;
}

/** Bốn hình thức không phải chuyển nhượng bỏ bước 4 và 5, đánh số lại thành 6 bước. */
export function hasListingSteps(caseType: CaseType): boolean {
  return caseType === "transfer";
}

export interface ProgressStep {
  /** Số thứ tự hiển thị (đã đánh số lại với hình thức 6 bước). */
  no: number;
  label: string;
  status: "done" | "current" | "todo";
}

const LAST_STEP = 8;

function stepStatus(step: number, current: number | null): ProgressStep["status"] {
  if (current === null || step > current) return "todo";
  // Bước 8 "Hoàn tất" là kết quả: đã tới thì coi như xong, không còn bước đang xử lý.
  if (step < current || current === LAST_STEP) return "done";
  return "current";
}

/** Danh sách bước để vẽ thanh tiến trình theo hình thức giao dịch. */
export function progressSteps(
  caseType: CaseType,
  current: number | null,
  labels: StepLabelSet = "citizen",
): ProgressStep[] {
  const all = STEP_LABELS[labels].map((label, i) => ({ step: i + 1, label }));
  const kept = hasListingSteps(caseType) ? all : all.filter((s) => s.step !== 4 && s.step !== 5);
  return kept.map((s, i) => ({
    no: i + 1,
    label: s.label,
    status: stepStatus(s.step, current),
  }));
}

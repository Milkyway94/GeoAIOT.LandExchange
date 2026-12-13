// Nhóm lọc và nhãn của danh sách "Hồ sơ của tôi" (/ho-so). Trạng thái lấy đúng enum case_state ở db/transaction.
import type { CaseState, CaseType } from "@/design";

export const CASE_TYPE_LABEL: Readonly<Record<CaseType, string>> = {
  transfer: "Chuyển nhượng",
  gift: "Tặng cho",
  mortgage: "Thế chấp",
  inheritance: "Thừa kế",
  lease: "Cho thuê",
};

export type CaseGroup = "all" | "processing" | "action" | "done" | "closed";

/**
 * Nhóm lọc dựa trên tham số state[] của GET /cases. "Đã từ chối" (rejected) và "Trả lại" (returned)
 * cùng nằm nhóm "đã đóng" nhưng vẫn hiển thị nhãn riêng ở từng dòng — hai trạng thái có nghĩa vụ khác nhau.
 */
export const CASE_GROUPS: readonly { key: CaseGroup; label: string; states: readonly CaseState[] }[] = [
  { key: "all", label: "Tất cả", states: [] },
  {
    key: "processing",
    label: "Đang xử lý",
    states: ["submitted", "received", "verifying", "pending_leader_approval", "published", "deposit_held", "contract_signing", "registering"],
  },
  { key: "action", label: "Cần bổ sung", states: ["draft", "awaiting_supplement"] },
  { key: "done", label: "Đã hoàn tất", states: ["completed"] },
  { key: "closed", label: "Đã đóng", states: ["rejected", "returned", "cancelled", "suspended"] },
];

/**
 * Số hồ sơ mỗi nhóm, gộp từ meta.state_counts của GET /cases (đếm mọi hồ sơ của công dân, không theo bộ lọc).
 * Trạng thái vắng mặt là 0. Không có state_counts thì trả null để giao diện hiện dấu gạch.
 */
export function groupCounts(stateCounts: Readonly<Record<string, number>> | undefined): Record<CaseGroup, number> | null {
  if (!stateCounts) return null;
  const sum = (states: readonly string[]) => states.reduce((n, st) => n + (stateCounts[st] ?? 0), 0);
  const all = Object.values(stateCounts).reduce((n, v) => n + v, 0);
  const out = {} as Record<CaseGroup, number>;
  for (const g of CASE_GROUPS) out[g.key] = g.key === "all" ? all : sum(g.states);
  return out;
}

export function readGroup(v: string | null): CaseGroup {
  return CASE_GROUPS.find((g) => g.key === v)?.key ?? "all";
}

export function groupStates(g: CaseGroup): CaseState[] {
  return [...(CASE_GROUPS.find((x) => x.key === g)?.states ?? [])];
}

/** Số bước của hình thức giao dịch: chuyển nhượng 8, bốn hình thức còn lại 6 (bỏ bước 4 và 5). */
export function totalSteps(caseType: CaseType): number {
  return caseType === "transfer" ? 8 : 6;
}

/** Bước hiển thị đã đánh số lại cho hình thức 6 bước: bước 6, 7, 8 của bảng thành 4, 5, 6. */
export function renumberStep(caseType: CaseType, step: number | null): number | null {
  if (step === null || caseType === "transfer") return step;
  if (step === 4 || step === 5) return null;
  return step > 5 ? step - 2 : step;
}

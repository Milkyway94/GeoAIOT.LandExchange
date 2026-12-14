import type { CaseType } from "@/design/status";

/** Tên năm hình thức giao dịch (enum case_type). */
export const SUBMIT_CASE_TYPE_LABEL_ALL: Readonly<Record<CaseType, string>> = {
  transfer: "Chuyển nhượng",
  gift: "Tặng cho",
  mortgage: "Thế chấp",
  inheritance: "Thừa kế",
  lease: "Cho thuê",
};

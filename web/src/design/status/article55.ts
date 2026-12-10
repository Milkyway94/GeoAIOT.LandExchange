// Bốn khoản Điều 55 Luật Kinh doanh bất động sản 2023 — đúng bốn giá trị enum
// verification_condition_code (contracts/openapi/common.yaml). "Không bị hạn chế quyền"
// là kiểm bổ sung thứ năm, KHÔNG thuộc Điều 55, không nằm trong bảng này (CLAUDE.md).
import type { components } from "@/api/generated/transaction-service";
import type { BadgeTone } from "./caseState";

export type ConditionCode = components["schemas"]["VerificationConditionCode"];
export type VerificationResult = components["schemas"]["VerificationResult"];

export const ARTICLE55_LABELS: Readonly<Record<ConditionCode, string>> = {
  has_certificate: "Có Giấy chứng nhận quyền sử dụng đất",
  no_dispute: "Đất không có tranh chấp đang được cơ quan có thẩm quyền thụ lý",
  no_seizure: "Quyền sử dụng đất không bị kê biên, không bị áp dụng biện pháp khác để bảo đảm thi hành án",
  within_term: "Trong thời hạn sử dụng đất",
};

export const ARTICLE55_ORDER: readonly ConditionCode[] = ["has_certificate", "no_dispute", "no_seizure", "within_term"];

export interface Article55ResultView {
  label: string;
  tone: BadgeTone;
}

// manual_check có hình thức riêng, không bao giờ trông giống pass (UI-04, docs/07 C-04).
const RESULT_VIEW: Readonly<Record<VerificationResult, Article55ResultView>> = {
  pass: { label: "Đạt", tone: "ok" },
  fail: { label: "Không đạt", tone: "e" },
  pending: { label: "Đang kiểm tra", tone: "i" },
  manual_check: { label: "Chưa xác định, cán bộ kiểm thủ công", tone: "w" },
};

export function article55ResultView(result: VerificationResult | undefined): Article55ResultView {
  return result ? RESULT_VIEW[result] : { label: "Chưa có kết quả", tone: "m" };
}

/** Đếm số khoản đạt; chỉ `pass` được tính, `manual_check` không bao giờ tính là đạt. */
export function countPassed(results: readonly (VerificationResult | undefined)[]): number {
  return results.filter((r) => r === "pass").length;
}

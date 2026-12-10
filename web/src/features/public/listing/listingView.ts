// Logic hiển thị của C-04 (PropertyDetail.dc.html), tách khỏi thành phần để kiểm thử.
import type { components } from "@/api/generated/transaction-service";
import type { CaseState, ListingStatus } from "@/design";
import { displayStep } from "@/design";

type AnchorRef = components["schemas"]["AnchorRef"];
type OwnershipForm = components["schemas"]["OwnershipForm"];
type TermType = components["schemas"]["LandUseTermType"];

/** Tin đã gỡ hoặc hết hạn: vẫn dựng trang, gắn nhãn "tin không còn hiệu lực" (docs/07 C-04). */
export function isListingInactive(status: ListingStatus): boolean {
  return status === "delisted" || status === "expired";
}

/**
 * Trạng thái khối mốc sổ cái ở cổng công dân (UI-13 rút gọn): chỉ "đã ghi mốc" khi status = confirmed.
 * Mọi trạng thái khác là "đang chờ ghi mốc" — không bao giờ hiển thị đã ghi khi hàng đợi còn chờ,
 * không hiển thị mã băm, tx_hash, số khối hay tên lớp sổ cái (ràng buộc 6, docs/07 C-21).
 */
export function anchorView(anchor: AnchorRef | undefined): { label: string; tone: "ok" | "w" | "m"; anchored: boolean } {
  if (!anchor?.status) return { label: "Chưa có mốc ghi cho tin này", tone: "m", anchored: false };
  if (anchor.status === "confirmed") return { label: "Đã ghi mốc", tone: "ok", anchored: true };
  return { label: "Đang chờ ghi mốc", tone: "w", anchored: false };
}

export const OWNERSHIP_LABEL: Readonly<Record<OwnershipForm, string>> = {
  sole: "Riêng",
  joint_household: "Chung hộ gia đình",
  co_owned: "Sử dụng chung",
};

export const TERM_LABEL: Readonly<Record<TermType, string>> = {
  indefinite: "Lâu dài",
  fixed_term: "Có thời hạn",
};

/**
 * Sáu nhãn tiến trình trên PropertyDetail.dc.html ứng bước hiển thị 2..7 của bảng docs/07 mục 2.
 * CẦN CHỐT: CC-118 — bộ nhãn thứ ba của artboard này chưa nằm trong hai bộ nhãn đã liệt kê.
 */
export const DETAIL_STEP_LABELS: readonly string[] = ["Nộp hồ sơ", "Xác thực PL", "Công bố", "Đặt cọc", "Hợp đồng", "Đăng bộ"];
const FIRST_DISPLAY_STEP = 2;

export interface DetailStep {
  no: number;
  label: string;
  status: "done" | "current" | "todo";
}

/** Bước trên artboard C-04 từ case_state và step_no máy chủ trả. */
export function detailSteps(state: CaseState | undefined, stepNo: number | undefined): DetailStep[] {
  const shown = state ? displayStep(state, stepNo) : null;
  return DETAIL_STEP_LABELS.map((label, i) => {
    const step = i + FIRST_DISPLAY_STEP;
    const status: DetailStep["status"] =
      shown === null ? "todo" : shown >= 8 || step < shown ? "done" : step === shown ? "current" : "todo";
    return { no: i + 1, label, status };
  });
}

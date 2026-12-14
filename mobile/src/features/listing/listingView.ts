// Logic hiển thị của C-04 (PropertyDetail.dc.html), tách khỏi thành phần để kiểm thử.
import type { components } from "@/api/generated/transaction-service";
import type { CaseState, ListingStatus } from "@/design/status";
import { displayStep } from "@/design/status";

type PublicAnchorRef = components["schemas"]["PublicAnchorRef"];
type SupplementaryCheck = components["schemas"]["SupplementaryCheckPublic"];
type OwnershipForm = components["schemas"]["OwnershipForm"];
type TermType = components["schemas"]["LandUseTermType"];

/** Tin đã gỡ hoặc hết hạn: vẫn dựng trang, gắn nhãn "tin không còn hiệu lực" (docs/07 C-04). */
export function isListingInactive(status: ListingStatus): boolean {
  return status === "delisted" || status === "expired";
}

export interface AnchorView {
  label: string;
  tone: "ok" | "w" | "m";
  anchored: boolean;
  /** Mã xác minh máy chủ trả; null thì giao diện ghi "Đang chờ ghi mốc", không bao giờ dựng mã thay. */
  verificationCode: string | null;
  anchoredAt: string | null;
}

/**
 * Khối mốc sổ cái ở cổng công dân theo PublicAnchorRef (docs/04 QT-L5): chỉ trạng thái, mã xác minh, thời điểm.
 * Chỉ coi là "đã ghi mốc" khi status = confirmed VÀ có mã xác minh tra được; mọi trường hợp khác là
 * "đang chờ ghi mốc". Không hiển thị mã băm, tx_hash, số khối hay tên lớp sổ cái (ràng buộc 6, docs/07 C-04).
 * CẦN CHỐT: CC-103 — nguồn mã xác minh; tới khi chốt máy chủ trả null nên khối luôn ở "đang chờ ghi mốc".
 */
export function anchorView(anchor: PublicAnchorRef | null | undefined): AnchorView {
  if (!anchor?.status) {
    return { label: "Chưa có mốc ghi cho tin này", tone: "m", anchored: false, verificationCode: null, anchoredAt: null };
  }
  const code = typeof anchor.verification_code === "string" && anchor.verification_code.trim() !== "" ? anchor.verification_code : null;
  if (anchor.status === "confirmed" && code !== null) {
    return { label: "Đã ghi mốc", tone: "ok", anchored: true, verificationCode: code, anchoredAt: anchor.anchored_at ?? null };
  }
  return { label: "Đang chờ ghi mốc", tone: "w", anchored: false, verificationCode: null, anchoredAt: null };
}

/**
 * Kiểm bổ sung thứ năm "không bị hạn chế quyền" (supplementary_checks, QT-L6). Mảng rỗng hoặc thiếu là
 * chưa kiểm, không phải đạt; không cộng vào số khoản Điều 55.
 */
export function restrictionCheck(checks: readonly SupplementaryCheck[] | null | undefined): SupplementaryCheck | null {
  return (checks ?? []).find((c) => c.check_code === "no_right_restriction") ?? null;
}

/** Dòng tổng kết của khối Điều 55 theo PropertyDetail.dc.html ("Đủ 4/4 khoản Điều 55 và kiểm bổ sung"). */
export function legalSummary(passed: number, supplementary: SupplementaryCheck | null): string {
  const extraPassed = supplementary?.result === "pass";
  if (passed === 4 && extraPassed) return "Đủ 4/4 khoản Điều 55 và kiểm bổ sung";
  if (passed === 4) return "Đủ 4/4 khoản Điều 55 — kiểm bổ sung chưa đạt hoặc chưa kiểm";
  return `Đạt ${passed}/4 khoản Điều 55 — chưa đủ điều kiện công bố`;
}

/** Nguồn lượt xem gửi kèm POST /listings/{id}/views (chk_view_source): search, map, direct, saved. */
export type ViewSource = "search" | "map" | "direct" | "saved";

const VIEW_SOURCE_PARAM: Readonly<Record<string, ViewSource>> = { "tra-cuu": "search", "ban-do": "map", "da-luu": "saved" };

/** Tham số `nguon` trên đường dẫn /tin/:id → source; thiếu hoặc lạ thì là direct. */
export function viewSource(param: string | null | undefined): ViewSource {
  return (param && VIEW_SOURCE_PARAM[param]) || "direct";
}

/** Đường dẫn chi tiết tin, kèm nguồn khi đi từ tra cứu, bản đồ hay tin đã lưu. */
export function listingHref(id: string, from?: "tra-cuu" | "ban-do" | "da-luu"): string {
  return from ? `/tin/${id}?nguon=${from}` : `/tin/${id}`;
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

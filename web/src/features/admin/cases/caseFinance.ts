// Logic thuần khối "Giá, thuế và lệ phí" và "Thời hạn xử lý" của A-03 (CaseDetail.dc.html). Enum FeeStatus lấy đúng từ
// contracts/openapi/transaction-service (khớp db/transaction/migrations); không thêm giá trị mới.
import type { components } from "@/api/generated/transaction-service";
import { formatDate } from "@/lib/format";
import { waivedText } from "@/lib/feeWaive";

type FeeItem = components["schemas"]["FeeItem"];


/** Cột "Trạng thái" của một khoản. Không bao giờ in null, undefined. */
export function feeStatusText(item: FeeItem, taxNoticeNo?: string | null): string {
  switch (item.status) {
    case "paid":
      return item.paid_at ? `Đã thu ${formatDate(item.paid_at)}` : "Đã thu";
    case "waived":
      return waivedText(item, taxNoticeNo);
    case "pending_settlement":
      return "Đã nộp, chờ Kho bạc đối soát";
    case "cancelled":
      return "Đã huỷ";
    default:
      return "Chưa thu";
  }
}

/** Tổng nghĩa vụ (không tính khoản miễn, huỷ) và phần còn chưa thu. */
export function feeTotals(items: readonly FeeItem[]): { total: number; outstanding: number } {
  const counted = items.filter((i) => i.status !== "waived" && i.status !== "cancelled");
  const total = counted.reduce((s, i) => s + (i.amount_vnd ?? 0), 0);
  const outstanding = counted.filter((i) => i.status === "unpaid").reduce((s, i) => s + (i.amount_vnd ?? 0), 0);
  return { total, outstanding };
}

/** "n ngày" hoặc "—" khi máy chủ chưa trả số (null, undefined). Không in "null ngày" (V3 L2). */
export function daysText(n: number | null | undefined, unit = "ngày"): string {
  return typeof n === "number" && Number.isFinite(n) ? `${n} ${unit}` : "—";
}

type Certificate = components["schemas"]["Certificate"];
type CaseState = components["schemas"]["CaseState"];
const BEFORE_COMPLETION: readonly CaseState[] = ["published", "deposit_held", "contract_signing", "registering"];

/**
 * QT-F15a (T3.C4): thửa có từ hai Giấy chứng nhận `issued` thì `current_certificate_id` của hồ sơ giữ null, nên kiểm
 * `same_as_current` không có tác dụng; A-03 cảnh báo để cán bộ tự đối chiếu iLIS trước khi hoàn tất. OfficerCaseDetail chưa
 * trả `current_certificate_id` (xem "Cần sửa hợp đồng" của T3.15) nên suy từ danh sách giấy của thửa; chỉ cảnh báo khi hồ
 * sơ chưa hoàn tất.
 */
export function multipleIssuedWarning(certs: readonly Certificate[] | undefined, state: CaseState | undefined): boolean {
  if (!state || !BEFORE_COMPLETION.includes(state)) return false;
  return (certs ?? []).filter((c) => c.status === "issued").length >= 2;
}

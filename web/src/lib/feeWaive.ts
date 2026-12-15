// Lý do miễn của khoản `waived` (BR-092, QT-F27, task T3.C4, đề xuất). Hợp đồng FeeItem chưa trả `waive_reason` (db có
// `fee_item.waive_reason`, xem "Cần sửa hợp đồng" của T3.15). Khoản 0 đồng: QT-F27 định sẵn câu lý do theo số thông báo,
// nên dựng đúng câu đó. Khoản miễn khác: lý do lấy nguyên văn từ thông báo thuế mà web không đọc được, nên trả null và giao
// diện chỉ ghi "Miễn". Sàn không tự suy ra căn cứ miễn.
import type { components } from "@/api/generated/transaction-service";

type FeeItem = components["schemas"]["FeeItem"];

export function waiveReasonText(item: FeeItem, taxNoticeNo: string | null | undefined): string | null {
  // Từ T4.C0 hợp đồng có FeeItem.waive_reason (nguyên văn lý do trên thông báo thuế): ưu tiên hiển thị trường này.
  const given = item.waive_reason?.trim();
  if (given) return given;
  if (item.amount_vnd !== 0) return null;
  const base = "Số phải nộp 0 đồng theo thông báo của cơ quan thuế";
  return taxNoticeNo ? `${base} số ${taxNoticeNo}` : base;
}

/** "Miễn, 0 đồng — <lý do>" với khoản 0 đồng; "Miễn" khi không biết lý do. */
export function waivedText(item: FeeItem, taxNoticeNo: string | null | undefined): string {
  const reason = waiveReasonText(item, taxNoticeNo);
  return reason ? `Miễn, 0 đồng — ${reason}` : "Miễn";
}

// Giá trị giao dịch đem so ngưỡng duyệt hai cấp (BR-060 theo hình thức, docs/04 QT-AC14; task T3.C2, đề xuất, chờ CC-208).
// Hàm thuần, có kiểm thử đơn vị.
import type { components } from "@/api/generated/transaction-service";
import { formatVnd } from "@/lib/format";

type ApproveResult = components["schemas"]["CaseApproveResult"];
type Basis = NonNullable<ApproveResult["transaction_value_basis"]>;

export const VALUE_BASIS_LABEL: Readonly<Record<Basis, string>> = {
  declared_price: "giá khai trong hồ sơ",
  reference_price: "giá tham chiếu theo bảng giá đất nhân hệ số K",
  secured_amount: "số tiền nghĩa vụ được bảo đảm",
  total_rent: "tổng tiền thuê cả thời hạn",
  none: "không xác định được",
};

/** Câu căn cứ so ngưỡng hiện trong kết quả duyệt; null khi phản hồi không có trường này. */
export function transactionValueLine(d: ApproveResult | undefined): string | null {
  if (!d?.transaction_value_basis) return null;
  if (d.transaction_value_basis === "none" || d.transaction_value_vnd == null) {
    return "Không xác định được giá trị giao dịch nên không coi là vượt ngưỡng duyệt hai cấp.";
  }
  const threshold = d.threshold_vnd != null ? ` Ngưỡng duyệt hai cấp: ${formatVnd(d.threshold_vnd)} đ.` : "";
  return `Giá trị giao dịch so ngưỡng: ${formatVnd(d.transaction_value_vnd)} đ (căn cứ ${VALUE_BASIS_LABEL[d.transaction_value_basis]}).${threshold}`;
}

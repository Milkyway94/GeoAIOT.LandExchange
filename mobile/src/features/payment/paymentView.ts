// Logic thuần của C-11 Nộp nghĩa vụ tài chính và đặt cọc (Payment.dc.html, docs/07 C-11). Enum lấy đúng từ
// contracts/openapi/transaction-service (khớp db/transaction/migrations); không thêm giá trị mới.
// Mọi khoản nộp vào tài khoản Kho bạc Nhà nước; sàn không giữ tiền, không bảo lãnh, không xử tranh chấp.
import type { components } from "@/api/generated/transaction-service";
import type { BadgeTone } from "@/design/status";
import { waivedText } from "@/lib/feeWaive";

export type CaseFees = components["schemas"]["CaseFees"];
export type FeeItem = components["schemas"]["FeeItem"];
export type FeeStatus = components["schemas"]["FeeStatus"];
export type FeePayerRole = components["schemas"]["FeePayerRole"];
export type FeeType = components["schemas"]["FeeType"];
export type PaymentMethod = components["schemas"]["PaymentMethod"];
export type PaymentOrder = components["schemas"]["PaymentOrder"];
export type PaymentOrderStatus = components["schemas"]["PaymentOrderStatus"];
export type EscrowDeposit = components["schemas"]["EscrowDeposit"];
export type EscrowStatus = components["schemas"]["EscrowStatus"];
export type Receipt = components["schemas"]["Receipt"];
export interface ToneLabel {
  label: string;
  tone: BadgeTone;
}

export const PAYMENT_METHODS: readonly PaymentMethod[] = ["online_gateway", "bank_transfer", "counter"];

export const PAYMENT_METHOD_LABEL: Readonly<Record<PaymentMethod, string>> = {
  online_gateway: "Thanh toán trực tuyến",
  bank_transfer: "Chuyển khoản theo mã hồ sơ",
  counter: "Nộp trực tiếp tại quầy",
};

/** Kênh của cổng thanh toán trực tuyến (channel_name của POST /payment-orders/{id}/transactions). */
export const ONLINE_CHANNELS: readonly { value: "atm_card" | "internet_banking" | "qr_code" | "e_wallet"; label: string }[] = [
  { value: "atm_card", label: "Thẻ ATM nội địa" },
  { value: "internet_banking", label: "Internet Banking" },
  { value: "qr_code", label: "Mã QR" },
  { value: "e_wallet", label: "Ví điện tử" },
];

export const FEE_TYPE_SHORT: Readonly<Record<FeeType, string>> = {
  personal_income_tax: "Thuế TNCN",
  registration_fee: "Lệ phí trước bạ",
  appraisal_fee: "Phí thẩm định hồ sơ",
  change_registration_fee: "Phí đăng ký biến động",
  notary_fee: "Phí công chứng",
  other: "Khoản khác",
  mortgage_registration_fee: "Phí đăng ký thế chấp",
};

/** Nhãn bên nộp theo FeePayerRole (transaction V009: vai bên nộp trùng vai case_party, QT-F26). */
export const PAYER_ROLE_LABEL: Readonly<Record<FeePayerRole, string>> = {
  transferor: "Bên chuyển",
  transferee: "Bên nhận",
  donor: "Bên tặng cho",
  donee: "Bên được tặng cho",
  heir: "Người nhận thừa kế",
  mortgagor: "Bên thế chấp",
  mortgagee: "Bên nhận thế chấp",
  lessor: "Bên cho thuê",
  lessee: "Bên thuê",
};

export const FEE_STATUS_VIEW: Readonly<Record<FeeStatus, ToneLabel>> = {
  unpaid: { label: "Chưa nộp", tone: "w" },
  // Thanh toán chưa rõ kết quả: không hiện thành công, không cho nộp lại cùng khoản (docs/07 C-11).
  pending_settlement: { label: "Đang chờ xác nhận", tone: "i" },
  paid: { label: "Đã nộp", tone: "ok" },
  waived: { label: "Được miễn", tone: "m" },
  cancelled: { label: "Đã huỷ", tone: "m" },
};

/** Tiền cọc giữ tại Kho bạc. disputed: giữ nguyên đến khi hai bên thoả thuận hoặc có phán quyết của toà. */
export const ESCROW_STATUS_VIEW: Readonly<Record<EscrowStatus, ToneLabel>> = {
  holding: { label: "Kho bạc đang tạm giữ", tone: "i" },
  released: { label: "Đã giải ngân cho bên chuyển nhượng", tone: "ok" },
  refunded: { label: "Đã hoàn trả", tone: "m" },
  overdue: { label: "Quá hạn giữ", tone: "w" },
  disputed: { label: "Đang có tranh chấp — giữ nguyên tại Kho bạc", tone: "e" },
};

export const ORDER_STATUS_VIEW: Readonly<Record<PaymentOrderStatus, ToneLabel>> = {
  created: { label: "Đã tạo đơn, chờ nộp", tone: "i" },
  pending: { label: "Đang chờ xác nhận", tone: "i" },
  partially_paid: { label: "Đã nộp một phần", tone: "w" },
  paid: { label: "Đã nộp đủ", tone: "ok" },
  expired: { label: "Đơn đã hết hạn", tone: "m" },
  cancelled: { label: "Đơn đã huỷ", tone: "m" },
};

/**
 * Khoản của công dân đang đăng nhập theo cờ FeeItem.is_mine do server tính (case_party của payer_party_id có
 * citizen_id là công dân đang đăng nhập; T3.C1). Web không tự so số định danh đã che.
 * true: khoản của công dân; false: của bên kia; null: khoản chưa gán bên cụ thể (payer_party_id null) hoặc
 * phản hồi thiếu cờ — giao diện không tự gán khoản cho ai.
 */
export function isMine(item: FeeItem): boolean | null {
  if (!item.payer_party_id || typeof item.is_mine !== "boolean") return null;
  return item.is_mine;
}

/** Khoản 0 đồng không tạo đơn nộp được (máy chủ trả not_payable), nên không cho chọn (V3 L3, G-13). */
export function isZeroAmount(item: FeeItem): boolean {
  return typeof item.amount_vnd === "number" && item.amount_vnd <= 0;
}

/** Chọn được khi chưa nộp, có số tiền phải nộp và không phải khoản của bên kia. */
export function isSelectable(item: FeeItem): boolean {
  return item.status === "unpaid" && isMine(item) !== false && typeof item.id === "string" && !isZeroAmount(item);
}

/** Còn khoản nào công dân nộp được không. Không còn (đã nộp đủ, được miễn, hồ sơ đã xong) thì không hiện khung chọn cách nộp. */
export function hasPayableItems(items: readonly FeeItem[]): boolean {
  return items.some((i) => isSelectable(i));
}


/** Các khoản của bên kia (chỉ để xem ở khối "Tình trạng bên ..."). */
export function otherPartyItems(items: readonly FeeItem[]): FeeItem[] {
  return items.filter((i) => isMine(i) === false);
}

/** Tiêu đề khối bên kia theo vai trò nộp của các khoản đó (FeePayerRole), không theo vai trò đoán của công dân. */
export function otherPartyTitle(others: readonly FeeItem[]): string {
  return others.some((i) => i.payer_role === "transferee") ? "Tình trạng bên nhận" : "Tình trạng bên chuyển nhượng";
}

/** Mặc định chọn mọi khoản chọn được (như artboard). */
export function defaultSelection(items: readonly FeeItem[]): string[] {
  return items.filter((i) => isSelectable(i)).map((i) => i.id as string);
}

export function selectedTotal(items: readonly FeeItem[], selected: readonly string[]): number {
  return items.filter((i) => i.id && selected.includes(i.id)).reduce((sum, i) => sum + (i.amount_vnd ?? 0), 0);
}

/**
 * Đã có thông báo nghĩa vụ tài chính của cơ quan thuế thì mới nộp được. Chưa có: số tạm tính, nhãn
 * "chưa đến hạn, tạm tính", vô hiệu hoá nút nộp (docs/07 C-11, trạng thái rỗng).
 */
export function canPay(fees: CaseFees | undefined): boolean {
  return Boolean(fees?.tax_notice);
}

const DAY_MS = 24 * 60 * 60 * 1000;

/** Hạn nộp và số ngày còn lại, theo ngày lịch giờ Việt Nam. */
export function dueText(dueAt: string | null | undefined, now: Date, formatDate: (iso: string) => string): { title: string; overdue: boolean } | null {
  if (!dueAt) return null;
  const due = new Date(dueAt);
  if (Number.isNaN(due.getTime())) return null;
  const days = Math.ceil((due.getTime() - now.getTime()) / DAY_MS);
  if (days < 0) return { title: `Hạn nộp: ${formatDate(dueAt)} — đã quá hạn ${-days} ngày`, overdue: true };
  if (days === 0) return { title: `Hạn nộp: ${formatDate(dueAt)} — hết hạn trong hôm nay`, overdue: false };
  return { title: `Hạn nộp: ${formatDate(dueAt)} — còn ${days} ngày`, overdue: false };
}

/** Dòng mô tả dưới tên khoản: mức thu, tiểu mục ngân sách, hoặc ngày nộp và số biên lai. */
export function feeSubline(item: FeeItem, formatDate: (iso: string) => string, taxNoticeNo?: string | null): string {
  if (item.status === "waived") return waivedText(item, taxNoticeNo);
  if (item.status === "paid") {
    const parts = [item.paid_at ? `Đã nộp ${formatDate(item.paid_at)}` : "Đã nộp", item.receipt_no ? `biên lai ${item.receipt_no}` : ""];
    return parts.filter(Boolean).join(" · ");
  }
  const parts = [item.rate_desc ?? "", item.budget_sub_item ? `tiểu mục ${item.budget_sub_item}` : ""];
  return parts.filter(Boolean).join(" · ");
}

export function receiptFeeLabel(r: Receipt): string {
  const types = r.fee_types ?? [];
  return types.length ? types.map((t) => FEE_TYPE_SHORT[t]).join(", ") : "Khoản nộp";
}

/** Lỗi khi khởi tạo lần nộp trực tuyến mà nên hướng sang chuyển khoản hoặc nộp tại quầy (cổng thanh toán lỗi). */
export function isGatewayFailure(status: number | undefined): boolean {
  return status === undefined || status === 0 || status >= 500;
}

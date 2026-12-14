// Logic thuần của A-07 Tài chính và đặt cọc (Escrow.dc.html, docs/07 A-07). Enum lấy đúng từ
// contracts/openapi/transaction-service (khớp db/transaction/migrations); không thêm giá trị mới.
// Kho bạc Nhà nước là bên giữ và chuyển tiền; sàn chỉ ghi nhận theo trạng thái hồ sơ, không phán quyết tranh chấp.
import type { components } from "@/api/generated/transaction-service";
import type { ToneLabel } from "../common/labels";

export type EscrowDeposit = components["schemas"]["EscrowDeposit"];
export type EscrowStatus = components["schemas"]["EscrowStatus"];
export type EscrowListMeta = components["schemas"]["EscrowListMeta"];
export type TreasuryReconciliation = components["schemas"]["TreasuryReconciliation"];
export type ReconciliationStatus = components["schemas"]["ReconciliationStatus"];
export type ResolveAction = "manual_assign" | "no_action" | "confirm_external" | "confirm_platform";

export const ESCROW_STATUSES: readonly EscrowStatus[] = ["holding", "released", "refunded", "overdue", "disputed"];

export const ESCROW_STATUS_VIEW: Readonly<Record<EscrowStatus, ToneLabel>> = {
  holding: { label: "Đang giữ", tone: "i" },
  released: { label: "Đã giải ngân", tone: "ok" },
  refunded: { label: "Đã hoàn trả", tone: "m" },
  overdue: { label: "Quá hạn giữ", tone: "w" },
  // BR-044: tiền cọc tranh chấp giữ nguyên tại Kho bạc; không có nút giải ngân, hoàn trả.
  disputed: { label: "Tranh chấp — giữ nguyên", tone: "e" },
};

/** Bốn trạng thái lệch cần cán bộ xử lý. matched, resolved không vào khối cảnh báo. */
export const MISMATCH_STATUSES: readonly ReconciliationStatus[] = [
  "unmatched_reference",
  "amount_mismatch",
  "missing_in_treasury",
  "missing_in_platform",
];

export const RECON_STATUS_VIEW: Readonly<Record<ReconciliationStatus, ToneLabel>> = {
  matched: { label: "Khớp", tone: "ok" },
  unmatched_reference: { label: "Sai nội dung chuyển khoản", tone: "e" },
  amount_mismatch: { label: "Lệch số tiền", tone: "e" },
  missing_in_treasury: { label: "Kho bạc chưa ghi nhận", tone: "w" },
  missing_in_platform: { label: "Sàn chưa có giao dịch", tone: "w" },
  resolved: { label: "Đã xử lý", tone: "m" },
};

export const RESOLVE_ACTION_LABEL: Readonly<Record<ResolveAction, string>> = {
  manual_assign: "Gán thủ công vào hồ sơ",
  confirm_external: "Xác nhận theo số liệu Kho bạc",
  confirm_platform: "Xác nhận theo số liệu của sàn",
  no_action: "Ghi nhận, không thay đổi",
};

/**
 * Hành động hợp lệ theo loại lệch. Lệch số tiền: sàn không có thẩm quyền điều chỉnh số thu ngân sách, cán bộ chỉ ghi
 * nhận và chuyển cơ quan thuế (mô tả của POST /admin/reconciliations/{id}/resolve), nên không có gán thủ công.
 */
export function resolveActionsFor(status: ReconciliationStatus | undefined): readonly ResolveAction[] {
  switch (status) {
    case "unmatched_reference":
    case "missing_in_platform":
      return ["manual_assign", "no_action"];
    case "amount_mismatch":
      return ["no_action"];
    case "missing_in_treasury":
      return ["confirm_external", "confirm_platform", "no_action"];
    default:
      return [];
  }
}

export const RESOLVE_NOTE_MIN = 10;

export interface ResolveDraft {
  action: ResolveAction | "";
  caseCode: string;
  note: string;
}

export function validateResolve(d: ResolveDraft): string[] {
  const errs: string[] = [];
  if (!d.action) errs.push("Chọn cách xử lý.");
  if (d.action === "manual_assign" && !d.caseCode.trim()) errs.push("Nhập mã hồ sơ cần gán.");
  if (d.note.trim().length < RESOLVE_NOTE_MIN) errs.push(`Ghi chú xử lý tối thiểu ${RESOLVE_NOTE_MIN} ký tự.`);
  return errs;
}

/** Một câu tóm tắt các dòng lệch theo loại, kiểu artboard: "3 trường hợp … · 1 trường hợp …". */
export function mismatchSummary(rows: readonly TreasuryReconciliation[]): string {
  const counts = new Map<ReconciliationStatus, number>();
  for (const r of rows) {
    if (r.status && MISMATCH_STATUSES.includes(r.status)) counts.set(r.status, (counts.get(r.status) ?? 0) + 1);
  }
  const text: Partial<Record<ReconciliationStatus, string>> = {
    unmatched_reference: "người nộp ghi sai nội dung chuyển khoản nên không khớp được mã hồ sơ",
    amount_mismatch: "số tiền lệch giữa sàn và Kho bạc",
    missing_in_treasury: "sàn ghi nhận nhưng Kho bạc chưa có",
    missing_in_platform: "Kho bạc có nhưng sàn chưa có giao dịch tương ứng",
  };
  return MISMATCH_STATUSES.filter((s) => counts.has(s))
    .map((s) => `${counts.get(s)} trường hợp ${text[s]}`)
    .join(" · ");
}

/** Đầu nối Kho bạc lỗi thì vô hiệu hoá nút chạy đối soát (docs/07 A-07). Mã đầu nối theo bảng integration_endpoint. */
export const TREASURY_CONNECTOR = "treasury";

export function treasuryUnavailable(status: string | null | undefined): boolean {
  return status === "down" || status === "not_connected";
}

/** Ghi chú dưới mã hồ sơ trong bảng tiền cọc (artboard: "Hợp đồng đã công chứng 06/12", "Giao dịch dừng do tranh chấp"). */
export function escrowNote(e: EscrowDeposit): string | null {
  if (e.status === "disputed") return e.dispute_note ?? "Đang có tranh chấp — tiền giữ nguyên tại Kho bạc";
  return e.resolution_basis ?? null;
}

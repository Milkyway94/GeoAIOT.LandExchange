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

// ---------- Bổ sung T3.3b theo hợp đồng T3.C1 (QT-F16, QT-F17, QT-F20, QT-F24) ----------

export type EscrowSummary = components["schemas"]["EscrowSummary"];
export type ReconciliationRunResult = components["schemas"]["ReconciliationRunResult"];
export type EscrowDisputeResolutionKind = components["schemas"]["EscrowDisputeResolutionKind"];

/** Bộ lọc bảng tiền cọc (GET /admin/escrow): trạng thái, mã hồ sơ (khớp đúng hoặc tiền tố), ngày nộp cọc từ, đến. */
export interface EscrowFilters {
  status: EscrowStatus | "";
  caseCode: string;
  /** yyyy-mm-dd theo giờ Việt Nam, tính cả; rỗng là không giới hạn. */
  from: string;
  to: string;
}

export const EMPTY_ESCROW_FILTERS: EscrowFilters = { status: "", caseCode: "", from: "", to: "" };

export const CASE_CODE_MAX = 32;

export function escrowFilterError(f: EscrowFilters): string | null {
  if (f.caseCode.trim().length > CASE_CODE_MAX) return `Mã hồ sơ tối đa ${CASE_CODE_MAX} ký tự.`;
  if (f.from && f.to && f.to < f.from) return "Ngày nộp “đến” phải sau hoặc bằng ngày “từ”.";
  return null;
}

/** Tham số truy vấn đúng tên của hợp đồng; bỏ tham số rỗng. */
export function escrowQuery(f: EscrowFilters, fixed?: readonly EscrowStatus[]) {
  const statuses = fixed ?? (f.status ? [f.status] : []);
  const code = f.caseCode.trim().toUpperCase();
  return {
    ...(statuses.length ? { status: [...statuses] } : {}),
    ...(code ? { case_code: code } : {}),
    ...(f.from ? { deposited_from: f.from } : {}),
    ...(f.to ? { deposited_to: f.to } : {}),
  };
}

export function hasEscrowFilters(f: EscrowFilters): boolean {
  return Boolean(f.status || f.caseCode.trim() || f.from || f.to);
}

const vnDayFmt = new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Ho_Chi_Minh", year: "numeric", month: "2-digit", day: "2-digit" });

/** Kỳ thu ngân sách mặc định như máy chủ: từ ngày đầu tháng hiện tại đến hôm nay, theo giờ Việt Nam. */
export function defaultRevenuePeriod(now: Date): { from: string; to: string } {
  const today = vnDayFmt.format(now);
  return { from: `${today.slice(0, 8)}01`, to: today };
}

export function periodError(p: { from: string; to: string }): string | null {
  if (!p.from || !p.to) return "Chọn đủ ngày đầu và ngày cuối kỳ.";
  if (p.to < p.from) return "Ngày cuối kỳ phải sau hoặc bằng ngày đầu kỳ.";
  return null;
}

/** dd/mm/yyyy từ yyyy-mm-dd (ngày, không đổi múi giờ). */
export function dayText(d: string | null | undefined): string {
  if (!d || !/^\d{4}-\d{2}-\d{2}$/.test(d)) return "—";
  const [y, m, day] = d.split("-");
  return `${day}/${m}/${y}`;
}

/** Số khoản theo trạng thái; khoá thiếu thì null (không hiện 0 thay cho không biết). */
export function countOf(s: EscrowSummary | undefined, status: EscrowStatus): number | null {
  const v = s?.escrow_by_status?.[status];
  return v && typeof v.count === "number" ? v.count : null;
}

/** Câu kết quả lần chạy đối soát (QT-F20); cửa sổ sao kê do hệ thống tính, không do cán bộ chọn. */
export function runResultText(r: ReconciliationRunResult): string {
  const parts = [
    `${r.line_count} dòng sao kê`,
    `${r.matched_count} khớp`,
    `${r.mismatch_count} lệch`,
    `${r.missing_in_treasury_count} Kho bạc chưa ghi nhận`,
  ];
  const again = r.already_reconciled_count > 0 ? `; ${r.already_reconciled_count} dòng đã đối soát trước đó, bỏ qua` : "";
  return `Đã đối soát sao kê ${dayText(r.statement_from)}–${dayText(r.statement_to)}: ${parts.join(", ")}${again}.`;
}

/** Ghi nhận mở tranh chấp chỉ ở holding, overdue; ghi nhận căn cứ đóng chỉ ở disputed (QT-F16, QT-F17). */
export function disputeActionOf(status: EscrowStatus | undefined): "open" | "close" | null {
  if (status === "holding" || status === "overdue") return "open";
  if (status === "disputed") return "close";
  return null;
}

/** Hai căn cứ do bên khác lập để ra khỏi tranh chấp (BR-045); sàn không phán quyết. */
export const DISPUTE_KIND_LABEL: Readonly<Record<EscrowDisputeResolutionKind, string>> = {
  parties_agreement_notarized: "Văn bản thoả thuận của hai bên có công chứng",
  court_judgment: "Bản án, quyết định của toà án",
};

export const DISPUTE_KINDS: readonly EscrowDisputeResolutionKind[] = ["parties_agreement_notarized", "court_judgment"];

export const DISPUTE_NOTE_MAX = 2000;
export const DOCUMENT_NO_MAX = 100;

export function disputeOpenError(note: string): string | null {
  const n = note.trim();
  if (!n) return "Ghi nội dung hai bên không thống nhất.";
  if (n.length > DISPUTE_NOTE_MAX) return `Nội dung tối đa ${DISPUTE_NOTE_MAX} ký tự.`;
  return null;
}

export interface DisputeCloseDraft {
  kind: EscrowDisputeResolutionKind | "";
  basis: string;
  documentNo: string;
  documentDate: string;
  sha256: string;
}

export function disputeCloseErrors(d: DisputeCloseDraft, today: string): string[] {
  const errs: string[] = [];
  if (!d.kind) errs.push("Chọn loại căn cứ.");
  if (!d.documentNo.trim()) errs.push("Nhập số văn bản.");
  else if (d.documentNo.trim().length > DOCUMENT_NO_MAX) errs.push(`Số văn bản tối đa ${DOCUMENT_NO_MAX} ký tự.`);
  if (!d.documentDate) errs.push("Chọn ngày văn bản.");
  else if (d.documentDate > today) errs.push("Ngày văn bản không được sau hôm nay.");
  if (!d.basis.trim()) errs.push("Tóm tắt nội dung văn bản.");
  else if (d.basis.trim().length > DISPUTE_NOTE_MAX) errs.push(`Tóm tắt tối đa ${DISPUTE_NOTE_MAX} ký tự.`);
  if (!/^[0-9a-f]{64}$/.test(d.sha256)) errs.push("Chọn tệp văn bản để tính mã băm SHA-256.");
  return errs;
}

export function disputeCloseBody(d: DisputeCloseDraft) {
  return {
    resolution_kind: d.kind as EscrowDisputeResolutionKind,
    resolution_basis: d.basis.trim(),
    document_no: d.documentNo.trim(),
    document_date: d.documentDate,
    document_sha256: d.sha256,
  };
}

export function todayVn(now: Date): string {
  return vnDayFmt.format(now);
}

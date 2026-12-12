// Logic quyết định trên hồ sơ (A-03, A-04), tách khỏi giao diện để kiểm thử đơn vị.
import type { components as Tx } from "@/api/generated/transaction-service";
import { ARTICLE55_ORDER, type ConditionCode } from "@/design/status/article55";

export type VerificationDetail = Tx["schemas"]["VerificationDetail"];
export type VerificationCheck = Tx["schemas"]["VerificationCheck"];
export type SupplementaryCheck = Tx["schemas"]["SupplementaryCheck"];
export type ParcelRestriction = Tx["schemas"]["ParcelRestriction"];
export type Signature = Tx["schemas"]["Signature"];

/** Mẫu lý do từ chối (bảng reject_reason, docs/03 mục 3.10). Hợp đồng trả `type: object`, nên đọc phòng thủ. */
export interface RejectReason {
  code: string;
  name: string;
  legalBasis: string;
  description: string | null;
  relatedCondition: ConditionCode | null;
  appealDays: number | null;
  isAppealable: boolean;
}

function str(v: unknown): string | null {
  return typeof v === "string" && v.trim() !== "" ? v : null;
}

/**
 * Lọc mẫu lý do hợp lệ: bỏ mẫu thiếu mã, tên hoặc căn cứ pháp lý (CHECK length(legal_basis) > 0),
 * và mẫu đã ngừng dùng. CẦN CHỐT: T2.9-REJECT-REASON-SCHEMA — hợp đồng chưa có lược đồ phần tử.
 */
export function parseRejectReasons(items: readonly unknown[] | undefined): RejectReason[] {
  const out: RejectReason[] = [];
  for (const raw of items ?? []) {
    if (typeof raw !== "object" || raw === null) continue;
    const r = raw as Record<string, unknown>;
    const code = str(r.code);
    const name = str(r.name);
    const legalBasis = str(r.legal_basis);
    if (!code || !name || !legalBasis || r.is_active === false) continue;
    const rc = str(r.related_condition);
    out.push({
      code,
      name,
      legalBasis,
      description: str(r.description),
      relatedCondition: rc && (ARTICLE55_ORDER as readonly string[]).includes(rc) ? (rc as ConditionCode) : null,
      appealDays: typeof r.appeal_days === "number" ? r.appeal_days : null,
      isAppealable: r.is_appealable !== false,
    });
  }
  return out;
}

export interface RejectDraft {
  reasonCode: string;
}

/** Thân yêu cầu từ chối: chỉ mã lý do theo mẫu và chữ ký số — không có lý do tự do (ràng buộc 7, QT-AC10). */
export function buildRejectBody(
  draft: RejectDraft,
  reasons: readonly RejectReason[],
  signature: Signature,
): { reject_reason_code: string; signature: Signature } {
  if (!reasons.some((r) => r.code === draft.reasonCode)) {
    throw new Error("Phải chọn một lý do theo mẫu chuẩn trước khi từ chối.");
  }
  return { reject_reason_code: draft.reasonCode, signature };
}

export function rejectError(draft: RejectDraft, reasons: readonly RejectReason[]): string | null {
  return reasons.some((r) => r.code === draft.reasonCode) ? null : "Chọn một lý do theo mẫu chuẩn kèm căn cứ pháp lý.";
}

/** Bốn điều kiện Điều 55 theo đúng thứ tự khoản 1..4; thiếu điều kiện nào thì giữ chỗ "chưa có kết quả". */
export function orderedConditions(
  conditions: readonly VerificationCheck[] | undefined,
): { code: ConditionCode; clause: number; check: VerificationCheck | null }[] {
  return ARTICLE55_ORDER.map((code, i) => ({
    code,
    clause: i + 1,
    check: (conditions ?? []).find((c) => c.condition_code === code) ?? null,
  }));
}

/** Số khoản đạt trên tổng 4 — kiểm bổ sung thứ năm không bao giờ cộng vào (QT-V55-1, QT-V55-2). */
export function article55Score(conditions: readonly VerificationCheck[] | undefined): { passed: number; total: 4 } {
  const passed = orderedConditions(conditions).filter((c) => c.check?.result === "pass").length;
  return { passed, total: 4 };
}

export type ApproveGate = { allowed: true; label: string } | { allowed: false; label: string; reason: string };

/**
 * Nút duyệt (A-04): vô hiệu khi còn điều kiện khác `pass` (BR-013) hoặc thửa đất đang bị ngăn chặn
 * (BR-030); chuyển thành "trình lãnh đạo duyệt" khi vượt ngưỡng (BR-060). Máy chủ vẫn kiểm lại.
 */
export function approveGate(v: VerificationDetail, requiresTwoLevel: boolean): ApproveGate {
  const label = requiresTwoLevel ? "Trình lãnh đạo duyệt" : "Duyệt hồ sơ";
  const blocking = (v.active_restrictions ?? []).filter((r) => r.impact === "block_all" && r.status !== "released");
  if (blocking.length > 0) {
    return { allowed: false, label, reason: "Thửa đất đang bị ngăn chặn: mọi hành động duyệt bị chặn cho tới khi gỡ chặn." };
  }
  const rows = orderedConditions(v.conditions);
  const missing = rows.filter((r) => !r.check);
  if (missing.length > 0) return { allowed: false, label, reason: "Chưa có đủ kết quả cho bốn khoản của Điều 55." };
  const manual = rows.filter((r) => r.check?.result === "manual_check" || r.check?.result === "pending");
  if (manual.length > 0) {
    return { allowed: false, label, reason: `Còn ${manual.length} khoản Điều 55 chờ kết luận thủ công: kết luận xong mới duyệt được.` };
  }
  const failed = rows.filter((r) => r.check?.result === "fail");
  if (failed.length > 0) {
    return { allowed: false, label, reason: "Có khoản Điều 55 không đạt: hồ sơ chỉ có thể từ chối theo mẫu lý do tương ứng." };
  }
  // CẦN CHỐT (docs/04 mục 3.7): kiểm bổ sung thứ năm có chặn duyệt hay chỉ cảnh báo. Tới khi chốt,
  // còn chờ kiểm bổ sung thì cũng chưa cho duyệt, vì approve gửi kèm kết quả kiểm bổ sung.
  const supp = (v.supplementary_checks ?? []).filter((s) => s.result !== "pass");
  if (supp.length > 0) {
    return { allowed: false, label, reason: "Kiểm bổ sung “Không bị hạn chế quyền” chưa có kết luận đạt." };
  }
  return { allowed: true, label };
}

/** Thân yêu cầu duyệt: kết quả đủ bốn khoản và mảng kiểm bổ sung riêng (QT-AC4, QT-V55-2). */
export function buildApproveBody(v: VerificationDetail, signature: Signature, note: string) {
  const verification_results = orderedConditions(v.conditions).map(({ code, check }) => ({
    condition_code: code,
    result: check?.result ?? "pending",
    data_source: check?.data_source ?? "officer_manual",
    ...(check?.source_reference ? { source_reference: check.source_reference } : {}),
  }));
  const supplementary_check_results = (v.supplementary_checks ?? []).map((s) => ({
    check_code: s.check_code ?? "no_right_restriction",
    result: s.result ?? "pending",
    data_source: s.data_source ?? "officer_manual",
    ...(s.source_reference ? { source_reference: s.source_reference } : {}),
  }));
  return { verification_results, supplementary_check_results, signature, ...(note.trim() ? { note: note.trim() } : {}) };
}

export const SUPPLEMENT_MIN_REASON = 10;

export function supplementError(docTypes: readonly string[], reason: string): string | null {
  if (docTypes.length === 0) return "Chọn ít nhất một loại giấy tờ cần bổ sung.";
  if (reason.trim().length < SUPPLEMENT_MIN_REASON) return `Nêu nội dung cần bổ sung, tối thiểu ${SUPPLEMENT_MIN_REASON} ký tự.`;
  return null;
}

/** Khoá chống xử lý trùng cho mỗi lần bấm (Idempotency-Key, docs/04 mục 1.6). */
export function newIdempotencyKey(): string {
  return crypto.randomUUID();
}

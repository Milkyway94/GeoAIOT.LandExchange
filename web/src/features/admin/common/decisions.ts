// Logic quyết định trên hồ sơ (A-03, A-04), tách khỏi giao diện để kiểm thử đơn vị.
import { ApiError, errorMessage } from "@/api/errors";
import type { components as Tx } from "@/api/generated/transaction-service";
import { ARTICLE55_ORDER, type ConditionCode } from "@/design/status/article55";

export type VerificationDetail = Tx["schemas"]["VerificationDetail"];
export type VerificationCheck = Tx["schemas"]["VerificationCheck"];
export type SupplementaryCheck = Tx["schemas"]["SupplementaryCheck"];
export type ParcelRestriction = Tx["schemas"]["ParcelRestriction"];
export type Signature = Tx["schemas"]["Signature"];
export type DataSource = Tx["schemas"]["VerificationDataSource"];

/**
 * Kết luận thủ công của cán bộ cho một dòng còn chờ (docs/07 A-04, UI-04). Khoản Điều 55 ghi ngay bằng
 * PATCH /admin/cases/{id}/verification/{condition_code}; kiểm bổ sung thứ năm không có endpoint riêng nên giữ ở
 * trình duyệt và gửi trong supplementary_check_results của quyết định duyệt (QT-V55-2).
 */
export interface ManualConclusion {
  result: "pass" | "fail";
  dataSource: DataSource;
  sourceReference: string;
  evidenceNote: string;
}

export const MIN_SOURCE_REFERENCE = 5;

export function conclusionError(c: Pick<ManualConclusion, "sourceReference">): string | null {
  return c.sourceReference.trim().length < MIN_SOURCE_REFERENCE
    ? `Ghi căn cứ đã tra cứu (văn bản, nguồn, thời điểm), tối thiểu ${MIN_SOURCE_REFERENCE} ký tự.`
    : null;
}

/** Thân PATCH verification/{condition_code}: result, data_source bắt buộc; căn cứ và ghi chú bỏ khoảng trắng thừa. */
export function buildConclusionBody(c: ManualConclusion): {
  result: "pass" | "fail";
  data_source: DataSource;
  source_reference: string;
  evidence_note?: string;
} {
  const note = c.evidenceNote.trim();
  return { result: c.result, data_source: c.dataSource, source_reference: c.sourceReference.trim(), ...(note ? { evidence_note: note } : {}) };
}

/** Nguồn dữ liệu mặc định của từng khoản (docs/04 mục 3.7 bảng bốn điều kiện). */
export const DEFAULT_SOURCE: Readonly<Record<ConditionCode | "no_right_restriction", DataSource>> = {
  has_certificate: "ilis",
  no_dispute: "ward_committee",
  no_seizure: "enforcement_agency",
  within_term: "ilis",
  no_right_restriction: "planning_db",
};

/** Dòng còn chờ kết luận thủ công: chưa có kết quả, `manual_check` hoặc `pending`. */
export function needsConclusion(result: string | null | undefined): boolean {
  return !result || result === "manual_check" || result === "pending";
}

/** Mẫu lý do từ chối đã lọc để hiển thị (bảng reject_reason, docs/03 mục 3.10; lược đồ RejectReason). */
export interface RejectReason {
  code: string;
  name: string;
  legalBasis: string;
  description: string | null;
  relatedCondition: ConditionCode | null;
  appealDays: number | null;
  isAppealable: boolean;
}

type RejectReasonDto = Tx["schemas"]["RejectReason"];

/**
 * Mã thuộc nhóm "trả lại" (quá hạn bổ sung → `returned`), không bao giờ là lý do từ chối (`rejected`): ngừng dùng ở
 * transaction V007, QT-AC10a. Lọc thêm ở giao diện phòng khi danh mục trả về sai.
 */
export const RETURN_GROUP_REASON_CODES: readonly string[] = ["supplement_expired"];

/**
 * Lọc mẫu lý do hợp lệ: chỉ mẫu đang hiệu lực, bỏ mẫu nhóm trả lại, mẫu thiếu căn cứ pháp lý (CHECK length(legal_basis) > 0),
 * xếp theo sort_order.
 */
export function parseRejectReasons(items: readonly RejectReasonDto[] | undefined): RejectReason[] {
  return [...(items ?? [])]
    .filter((r) => r.is_active && !RETURN_GROUP_REASON_CODES.includes(r.code))
    .filter((r) => r.code.trim() !== "" && r.name.trim() !== "" && r.legal_basis.trim() !== "")
    .sort((a, b) => (a.sort_order ?? 0) - (b.sort_order ?? 0))
    .map((r) => ({
      code: r.code,
      name: r.name,
      legalBasis: r.legal_basis,
      description: r.description?.trim() ? r.description : null,
      relatedCondition: r.related_condition && (ARTICLE55_ORDER as readonly string[]).includes(r.related_condition) ? r.related_condition : null,
      appealDays: r.appeal_days,
      isAppealable: r.is_appealable,
    }));
}

export interface RejectDraft {
  reasonCode: string;
}

/**
 * Thân yêu cầu từ chối (phần được ký, chưa có khối signature): chỉ mã lý do theo mẫu — không có lý do tự do
 * (ràng buộc 7, QT-AC10). Khối signature gắn sau khi ký (signing.ts).
 */
export function buildRejectBody(draft: RejectDraft, reasons: readonly RejectReason[]): { reject_reason_code: string } {
  if (!reasons.some((r) => r.code === draft.reasonCode)) {
    throw new Error("Phải chọn một lý do theo mẫu chuẩn trước khi từ chối.");
  }
  return { reject_reason_code: draft.reasonCode };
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
export function approveGate(v: VerificationDetail, requiresTwoLevel: boolean, suppDraft: ManualConclusion | null = null): ApproveGate {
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
  // CẦN CHỐT: CC-167 — kiểm bổ sung thứ năm không đạt thì chặn duyệt hay chỉ cảnh báo. Tới khi chốt, còn chờ
  // (chưa có kết luận) thì chưa cho duyệt, vì approve gửi kèm kết quả kiểm bổ sung; đã có kết luận của cán bộ
  // (kể cả không đạt) thì để máy chủ quyết theo cấu hình (mặc định của transaction-service là cảnh báo).
  const supp = (v.supplementary_checks ?? []).filter((s) => s.result !== "pass" && !suppDraft);
  if (supp.length > 0) {
    return { allowed: false, label, reason: "Kiểm bổ sung “Không bị hạn chế quyền” chưa có kết luận: kết luận ở khối kiểm bổ sung trước khi duyệt." };
  }
  return { allowed: true, label };
}

/** Căn cứ và ghi chú chứng cứ của một dòng, giữ nguyên khi gửi lại (G-APPROVE-NOTE: không làm mất evidence_note). */
function evidenceOf(x: { source_reference?: string | null; evidence_note?: string | null }) {
  return {
    ...(x.source_reference ? { source_reference: x.source_reference } : {}),
    ...(x.evidence_note ? { evidence_note: x.evidence_note } : {}),
  };
}

/**
 * Thân yêu cầu duyệt (phần được ký): kết quả đủ bốn khoản và mảng kiểm bổ sung riêng (QT-AC4, QT-V55-2), mỗi dòng
 * mang lại `source_reference` và `evidence_note` đã ghi khi kết luận để máy chủ không ghi đè chúng thành rỗng.
 * `suppDraft` là kết luận thủ công kiểm bổ sung thứ năm của cán bộ (không có endpoint ghi riêng).
 */
export function buildApproveBody(v: VerificationDetail, note: string, suppDraft: ManualConclusion | null = null) {
  const verification_results = orderedConditions(v.conditions).map(({ code, check }) => ({
    condition_code: code,
    result: check?.result ?? "pending",
    data_source: check?.data_source ?? "officer_manual",
    ...evidenceOf(check ?? {}),
  }));
  const supplementary_check_results = (v.supplementary_checks ?? []).map((s) => {
    const check_code = s.check_code ?? "no_right_restriction";
    if (suppDraft && s.result !== "pass") {
      const b = buildConclusionBody(suppDraft);
      return { check_code, result: b.result, data_source: b.data_source, source_reference: b.source_reference, ...(b.evidence_note ? { evidence_note: b.evidence_note } : {}) };
    }
    return { check_code, result: s.result ?? "pending", data_source: s.data_source ?? "officer_manual", ...evidenceOf(s) };
  });
  return { verification_results, supplementary_check_results, ...(note.trim() ? { note: note.trim() } : {}) };
}

function hasIssue(e: ApiError, issue: string): boolean {
  return e.details.some((d) => d.issue === issue);
}

/** Câu lỗi của "Tiếp nhận hồ sơ" (docs/07 A-03): 409 báo hồ sơ vừa đổi, 403 CASE_TYPE_NOT_ASSIGNED nêu rõ hình thức. */
export function receiveErrorText(e: unknown): string {
  if (e instanceof ApiError && e.code === "CONFLICT_STALE_VERSION") {
    return "Hồ sơ vừa được thay đổi ở nơi khác. Hồ sơ đã được tải lại; kiểm tra trạng thái mới rồi thao tác lại.";
  }
  if (e instanceof ApiError && e.code === "CASE_TYPE_NOT_ASSIGNED") {
    return "Hình thức giao dịch của hồ sơ này chưa được giao cho tài khoản của bạn nên chưa tiếp nhận được. Đề nghị lãnh đạo đơn vị phân công cán bộ phụ trách hình thức này.";
  }
  if (e instanceof ApiError && e.code === "CASE_INVALID_TRANSITION") {
    return "Hồ sơ không còn ở trạng thái chờ tiếp nhận. Tải lại trang để xem trạng thái mới.";
  }
  return errorMessage(e);
}

/** Câu lỗi kết luận thủ công một khoản Điều 55. */
export function conclusionErrorText(e: unknown): string {
  if (e instanceof ApiError && e.code === "CONFLICT_STALE_VERSION") {
    return "Hồ sơ vừa được thay đổi ở nơi khác (có thể một cán bộ khác vừa ghi kết luận). Hồ sơ và bảng kiểm đã được tải lại; xem kết quả mới rồi ghi lại kết luận nếu vẫn cần.";
  }
  if (e instanceof ApiError && e.code === "CASE_TYPE_NOT_ASSIGNED") {
    return "Hình thức giao dịch của hồ sơ này chưa được giao cho tài khoản của bạn nên chưa kết luận được.";
  }
  if (e instanceof ApiError && e.code === "CASE_INVALID_TRANSITION") {
    return "Hồ sơ không còn ở bước xác thực pháp lý nên không ghi được kết luận. Tải lại để xem trạng thái mới.";
  }
  return errorMessage(e);
}

/**
 * Lỗi 422 CASE_REJECT_REASON_REQUIRED (QT-AC10a): `inactive` là mẫu vừa ngừng dùng, `unknown` là mã không có trong
 * danh mục; cả hai đều phải tải lại danh mục và chọn lại. Trả null nếu không phải lỗi này.
 */
export function rejectReasonErrorText(e: unknown): string | null {
  if (!(e instanceof ApiError) || e.code !== "CASE_REJECT_REASON_REQUIRED") return null;
  if (hasIssue(e, "inactive")) {
    return "Mẫu lý do vừa chọn đã ngừng sử dụng. Danh mục đã được tải lại; chọn một lý do đang hiệu lực rồi ký lại.";
  }
  return "Mẫu lý do vừa chọn không có trong danh mục. Danh mục đã được tải lại; chọn một lý do đang hiệu lực rồi ký lại.";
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

/** Lỗi do không tới được máy chủ (mất kết nối): yêu cầu có thể đã được xử lý hoặc chưa. */
export function isNetworkError(e: unknown): boolean {
  return e instanceof ApiError && e.kind === "network";
}

/**
 * Khoá Idempotency-Key cho lần gửi tiếp theo của một thao tác (docs/04 mục 1.6, QT-RC1): lần trước hỏng do mạng thì
 * dùng lại khoá cũ (máy chủ có thể đã xử lý, gửi lại cùng khoá thì nhận kết quả lần đầu thay vì 409); còn lại, mỗi lần
 * cán bộ bấm chủ động là một khoá mới.
 */
export function nextIdempotencyKey(previousKey: string | null, previousError: unknown): string {
  return previousKey !== null && isNetworkError(previousError) ? previousKey : newIdempotencyKey();
}

/**
 * Version hồ sơ trong header ETag (docs/04 mục 1.8: `"<version>"`, chấp nhận cả dạng không ngoặc kép và tiền tố W/).
 * Không có hoặc sai dạng: null, bên gọi tải lại hồ sơ để lấy version.
 */
export function versionFromEtag(etag: string | null | undefined): number | null {
  if (!etag) return null;
  let t = etag.trim();
  if (t.startsWith("W/")) t = t.slice(2);
  if (t.length >= 2 && t.startsWith('"') && t.endsWith('"')) t = t.slice(1, -1);
  return /^\d+$/.test(t) ? Number(t) : null;
}

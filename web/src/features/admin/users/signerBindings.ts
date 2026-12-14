// Logic khối chứng thư ký số cá nhân của tài khoản cán bộ (A-08; docs/04 QT-SB1–QT-SB5; task T2.13d).
// Đề xuất của tài liệu, CẦN CHỐT: CC-176 (gắn chứng thư với cán bộ).
import type { components as Doc } from "@/api/generated/document-service";

export type SignerBinding = Doc["schemas"]["SignerBinding"];
export type SignerBindingCreate = Doc["schemas"]["SignerBindingCreate"];

export interface BindingDraft {
  providerCode: string;
  providerSignerRef: string;
  declareReason: string;
}

export const EMPTY_BINDING_DRAFT: BindingDraft = { providerCode: "", providerSignerRef: "", declareReason: "" };

const PROVIDER_CODE = /^[a-z][a-z0-9_]*$/;
const REF_MAX = 200;
const REASON_MAX = 500;

/** Lỗi theo trường của biểu mẫu khai; rỗng là hợp lệ (ràng buộc theo lược đồ SignerBindingCreate). */
export function bindingDraftErrors(d: BindingDraft): Partial<Record<keyof BindingDraft, string>> {
  const out: Partial<Record<keyof BindingDraft, string>> = {};
  if (!PROVIDER_CODE.test(d.providerCode.trim())) out.providerCode = "Nhập mã nhà cung cấp: chữ thường, số, dấu gạch dưới, bắt đầu bằng chữ.";
  const ref = d.providerSignerRef.trim();
  if (ref === "") out.providerSignerRef = "Nhập mã tài khoản ký ở nhà cung cấp.";
  else if (ref.length > REF_MAX) out.providerSignerRef = `Tối đa ${REF_MAX} ký tự.`;
  const reason = d.declareReason.trim();
  if (reason === "") out.declareReason = "Nêu căn cứ khai, ví dụ số văn bản cấp chứng thư.";
  else if (reason.length > REASON_MAX) out.declareReason = `Tối đa ${REASON_MAX} ký tự.`;
  return out;
}

export function buildBindingCreate(officerId: string, d: BindingDraft): SignerBindingCreate {
  return {
    officer_id: officerId,
    provider_code: d.providerCode.trim(),
    provider_signer_ref: d.providerSignerRef.trim(),
    declare_reason: d.declareReason.trim(),
  };
}

/** Không khai chứng thư cho chính mình (QT-SB2, chk_scb_not_self_declared). */
export function canDeclareFor(officerId: string | undefined, selfId: string | undefined): boolean {
  return Boolean(officerId) && officerId !== selfId;
}

/** Dòng còn dùng được để ký: active và chưa hết hiệu lực (QT-SR2). */
export function isUsable(b: SignerBinding, nowMs: number): boolean {
  return b.status === "active" && Date.parse(b.certificate_valid_to) > nowMs;
}

/**
 * Lý do 422 khi khai (details.issue, cùng mã failure_reason của VerifySignature). Hợp đồng chưa liệt kê đủ tập mã
 * (ghi ở "Cần sửa hợp đồng" của T2.13d): mã chưa có câu thì hiện nguyên mã.
 */
export function declareIssueText(issue: string | undefined): string {
  if (issue === "certificate_revoked") return "Chứng thư đã bị thu hồi.";
  return issue ? `Chứng thư không đạt kiểm tra (mã lý do: ${issue}).` : "Chứng thư không đạt kiểm tra.";
}

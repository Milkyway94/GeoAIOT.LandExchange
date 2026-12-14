// Logic màn Nộp hồ sơ giao dịch (C-09) cho chuyển nhượng và tặng cho. Hàm thuần, có kiểm thử đơn vị.
import type { components } from "@/api/generated/transaction-service";
import { documentTypesFor, type DocumentType } from "../shared/documents";

type CaseType = components["schemas"]["CaseType"];
type VerificationSummary = components["schemas"]["VerificationSummary"];
type CaseDocument = components["schemas"]["CaseDocument"];
type CasePartyRole = components["schemas"]["CasePartyRole"];

/** C-09 phục vụ hai hình thức này; thế chấp, thừa kế, cho thuê có màn riêng (C-18..C-20). */
export const SUBMIT_CASE_TYPES = ["transfer", "gift"] as const;
export type SubmitCaseType = (typeof SUBMIT_CASE_TYPES)[number];

export function isSubmitCaseType(t: CaseType | undefined | null): t is SubmitCaseType {
  return t === "transfer" || t === "gift";
}

export const SUBMIT_CASE_TYPE_LABEL: Readonly<Record<SubmitCaseType, string>> = {
  transfer: "Chuyển nhượng",
  gift: "Tặng cho",
};

export const SUBMIT_STEPS = [
  "Thửa đất và hình thức",
  "Giá và điều kiện",
  "Giấy tờ",
  "Kiểm tra và phí",
  "Ký số và gửi",
] as const;

export type SubmitStep = 1 | 2 | 3 | 4 | 5;

/** Bước trên URL (?buoc=). Chưa có hồ sơ nháp thì luôn ở bước 1. */
export function parseStep(value: string | null, hasDraft: boolean): SubmitStep {
  if (!hasDraft) return 1;
  const n = Number(value);
  return n === 2 || n === 3 || n === 4 || n === 5 ? n : 2;
}

/** Bên nhận theo hình thức: chuyển nhượng là bên nhận chuyển nhượng, tặng cho là bên được tặng cho. */
export function counterpartRole(t: SubmitCaseType): CasePartyRole {
  return t === "transfer" ? "transferee" : "donee";
}

export function counterpartLabel(t: SubmitCaseType): string {
  return t === "transfer" ? "Số định danh cá nhân của bên nhận chuyển nhượng" : "Số định danh cá nhân của bên được tặng cho";
}

export const NATIONAL_ID_PATTERN = /^[0-9]{12}$/;

/** Giá nhập có dấu chấm, dấu cách: chỉ giữ chữ số. Tiền là số nguyên đồng. */
export function parsePriceInput(raw: string): number | null {
  const digits = raw.replace(/[^0-9]/g, "");
  if (digits === "") return null;
  const n = Number(digits);
  return Number.isSafeInteger(n) ? n : null;
}

export function formatPriceInput(n: number | null): string {
  return n === null ? "" : new Intl.NumberFormat("vi-VN").format(n);
}

export interface PrecheckGate {
  /** Có khoản Điều 55 hoặc kiểm bổ sung "không bị hạn chế quyền" không đạt: chặn gửi. */
  blocked: boolean;
  /** Có khoản chưa xác định (manual_check, pending): không chặn, cán bộ kiểm thủ công sau khi nộp. */
  undetermined: number;
  passed: number;
}

export function precheckGate(s: VerificationSummary | undefined): PrecheckGate {
  const conditions = s?.conditions ?? [];
  const supplementary = s?.supplementary_checks ?? [];
  const all = [...conditions.map((c) => c.result), ...supplementary.map((c) => c.result)];
  return {
    blocked: all.some((r) => r === "fail"),
    undetermined: all.filter((r) => r === "manual_check" || r === "pending" || r === undefined).length,
    // Chỉ đếm `pass`; manual_check không bao giờ tính là đạt.
    passed: conditions.filter((c) => c.result === "pass").length,
  };
}

export interface DocRow {
  code: string;
  name: string;
  required: boolean;
  type: DocumentType;
  uploaded: CaseDocument | null;
}

/** Danh sách thành phần hồ sơ theo hình thức (GET /document-types), không có loại giấy tờ nhân thân (lấy từ VNeID). */
export function documentRows(t: SubmitCaseType, docs: readonly CaseDocument[], types: readonly DocumentType[]): DocRow[] {
  return documentTypesFor(t, types).map((d) => ({
    code: d.code,
    name: d.name,
    required: d.is_required,
    type: d,
    uploaded: docs.find((x) => x.document_type?.code === d.code) ?? null,
  }));
}

export function missingRequired(rows: readonly DocRow[]): DocRow[] {
  return rows.filter((r) => r.required && !r.uploaded);
}

// Mô hình màn A-17 Yêu cầu của chủ thể dữ liệu (DataSubjectRequests.dc.html), task T4.7.
// Hạn trả lời 72 giờ liên tục là thời hạn luật định, không phải tham số (CLAUDE.md, luật chung của task): web chỉ hiển thị
// due_at máy chủ trả, không tự tính hay nới hạn.
import type { components as Id } from "@/api/generated/identity-service";
import type { BadgeTone } from "@/design";

export type PrivacyRequest = Id["schemas"]["PrivacyRequest"];
export type PrivacyType = Id["schemas"]["PrivacyRequestType"];
export type PrivacyStatus = Id["schemas"]["PrivacyRequestStatus"];

export const PRIVACY_TYPE_LABEL: Readonly<Record<PrivacyType, string>> = {
  access: "Xem dữ liệu",
  export: "Kết xuất bản sao",
  consent_withdrawal: "Rút lại đồng ý",
  deletion: "Yêu cầu xoá",
  correction: "Chỉnh sửa dữ liệu",
  restriction: "Hạn chế xử lý",
  objection: "Phản đối xử lý",
};

/** Bốn loại trên artboard, theo thứ tự thẻ số liệu. */
export const MAIN_TYPES: readonly PrivacyType[] = ["access", "export", "consent_withdrawal", "deletion"];

export const PRIVACY_STATUS_VIEW: Readonly<Record<PrivacyStatus, { label: string; tone: BadgeTone }>> = {
  submitted: { label: "Mới nhận", tone: "i" },
  assigned: { label: "Đã phân công", tone: "i" },
  processing: { label: "Đang xử lý", tone: "w" },
  answered: { label: "Đã trả lời", tone: "ok" },
  refused: { label: "Từ chối có căn cứ", tone: "m" },
  overdue: { label: "Quá hạn", tone: "e" },
};

export const DUE_BASIS_LABEL: Readonly<Record<string, string>> = {
  khoan_5_dieu_16_nd_13_2023: "khoản 5 Điều 16 Nghị định 13/2023/NĐ-CP",
  khoan_6_dieu_9_nd_13_2023: "khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP",
};

export function isClosedRequest(s: PrivacyStatus | undefined): boolean {
  return s === "answered" || s === "refused";
}

export interface TypeCount {
  type: PrivacyType;
  total: number;
  overdue: number;
}

export function countByType(rows: readonly PrivacyRequest[]): TypeCount[] {
  return MAIN_TYPES.map((type) => {
    const of = rows.filter((r) => r.request_type === type);
    return { type, total: of.length, overdue: of.filter((r) => r.is_overdue).length };
  });
}

/** Quyết định từng nhóm dữ liệu của yêu cầu xoá (BR-028): không được trả lời chung chung. */
export interface ScopeDecision {
  group: string;
  erasable: boolean | null;
  basis: string;
}

/** Nhóm dữ liệu hồ sơ địa chính ở VNPT iLIS: luôn ngoài thẩm quyền của sàn. */
export const ILIS_GROUP = "Thông tin chủ sử dụng trên hồ sơ địa chính (VNPT iLIS)";
export const ILIS_BASIS =
  "Lưu tại VNPT iLIS, không thuộc thẩm quyền của sàn. Công dân liên hệ Chi nhánh Văn phòng Đăng ký đất đai phụ trách địa bàn.";

/** Mọi nhóm đã có quyết định và nhóm không xoá được có căn cứ. Trả câu lỗi hoặc null. */
export function scopeError(decisions: readonly ScopeDecision[]): string | null {
  const undecided = decisions.filter((d) => d.erasable === null).map((d) => d.group);
  if (undecided.length) return `Chưa xác định xoá được hay không với: ${undecided.join(", ")}.`;
  const noBasis = decisions.filter((d) => d.erasable === false && !d.basis.trim()).map((d) => d.group);
  if (noBasis.length) return `Nêu căn cứ không xoá được cho: ${noBasis.join(", ")}.`;
  return null;
}

/** Văn bản trả lời tách rõ phần xoá được và phần không xoá được kèm căn cứ từng nhóm. */
export function scopeResponseText(decisions: readonly ScopeDecision[], note: string): string {
  const yes = decisions.filter((d) => d.erasable === true);
  const no = decisions.filter((d) => d.erasable === false);
  const lines = [
    "Phần dữ liệu xoá được:",
    ...(yes.length ? yes.map((d) => `- ${d.group}${d.basis.trim() ? ` (${d.basis.trim()})` : ""}`) : ["- Không có"]),
    "Phần dữ liệu không xoá được và căn cứ:",
    ...(no.length ? no.map((d) => `- ${d.group}: ${d.basis.trim()}`) : ["- Không có"]),
  ];
  if (note.trim()) lines.push(note.trim());
  return lines.join("\n");
}

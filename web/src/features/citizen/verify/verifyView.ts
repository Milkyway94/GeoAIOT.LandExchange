// Tra cứu mã xác minh (C-21). Phản hồi là lược đồ đóng đúng bốn trường: is_valid, anchored_at, event_category,
// integrity_status. Giao diện không hiển thị mã hồ sơ, tên người, giá, mã băm, số khối hay tên lớp sổ cái.
import type { components } from "@/api/generated/blockchain-service";

type VerificationCodeResult = components["schemas"]["VerificationCodeResult"];
type AuditCategory = components["schemas"]["AuditCategory"];

/** Định dạng mã theo hợp đồng: 22–64 ký tự chữ, số, gạch nối, gạch dưới. */
export const CODE_PATTERN = /^[A-Za-z0-9_-]{22,64}$/;

/** Bỏ khoảng trắng đầu cuối và khoảng trắng chèn giữa khi dán. Không đổi hoa thường. */
export function normalizeCode(raw: string): string {
  return raw.replace(/\s+/g, "");
}

export function isCodeFormat(code: string): boolean {
  return CODE_PATTERN.test(code);
}

export type VerifyOutcome = "verified" | "mismatch" | "pending" | "not_found";

/**
 * Kết luận hiển thị. "verified" chỉ khi mã hợp lệ VÀ trạng thái toàn vẹn là confirmed; sai lệch (failed) báo rõ,
 * không bao giờ hiển thị thành đã xác minh. Không tìm thấy và không được tra cứu là cùng một nhánh.
 */
export function verifyOutcome(r: VerificationCodeResult | null | undefined): VerifyOutcome {
  if (!r || !r.is_valid) return "not_found";
  if (r.integrity_status === "confirmed") return "verified";
  if (r.integrity_status === "failed") return "mismatch";
  return "pending";
}

/** Loại sự kiện ở mức danh mục (enum AuditCategory). */
export const EVENT_CATEGORY_LABEL: Readonly<Record<AuditCategory, string>> = {
  auth: "Đăng nhập, xác thực",
  case_decision: "Quyết định xử lý hồ sơ",
  data_edit: "Sửa dữ liệu pháp lý",
  export: "Kết xuất dữ liệu",
  config_change: "Thay đổi cấu hình",
  permission_change: "Thay đổi phân quyền",
  integration: "Trao đổi dữ liệu với hệ thống khác",
  data_access: "Truy cập dữ liệu",
};

/** Che giữa mã khi nhắc lại trong thông báo không tìm thấy: không lặp lại nguyên mã. */
export function maskCode(code: string): string {
  if (code.length <= 10) return code;
  return `${code.slice(0, 6)}••••${code.slice(-4)}`;
}

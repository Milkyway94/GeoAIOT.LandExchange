// Hàm dựng phản hồi dùng chung cho handler MSW: ErrorEnvelope, PageMeta, ReportMeta, kịch bản ?msw=.
import { delay, HttpResponse, type JsonBodyType } from "msw";
import { getMockScenario } from "./scenario";

export const BASE = "*/api/v1";
const NEVER_RESOLVES_MS = 60 * 60 * 1000;

export function envelope(status: number, code: string, message: string, details?: readonly { field: string; issue: string }[]) {
  return HttpResponse.json(
    { error: { code, message, request_id: "gia-lap-msw", occurred_at: new Date().toISOString(), ...(details ? { details: [...details] } : {}) } },
    { status },
  );
}

export function pageMeta(total: number, pageSize: number) {
  return { page: 1, page_size: pageSize, total_items: total, total_pages: total === 0 ? 0 : 1 };
}

/** Mốc tổng hợp cố định để ảnh chụp ổn định giữa các lần chạy. */
export function reportMeta() {
  return { aggregated_at: "2026-12-08T13:00:00+07:00" };
}

/**
 * Áp kịch bản chung trước khi trả dữ liệu bình thường.
 * `officer` = true với đường dẫn /admin/** (401 dùng mã của OfficerUnauthorized).
 */
export async function scenarioResponse(officer: boolean): Promise<Response | null> {
  switch (getMockScenario()) {
    case "loading":
      await delay(NEVER_RESOLVES_MS);
      return null;
    case "error":
      return envelope(503, "SERVICE_UNAVAILABLE", "Dịch vụ tạm thời không phản hồi. Vui lòng thử lại sau ít phút.");
    case "forbidden":
      return envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
    case "unauthorized":
      return envelope(401, "AUTH_REQUIRED", officer ? "Phiên đăng nhập cán bộ đã hết hạn." : "Phiên đăng nhập đã hết hạn.");
    default:
      return null;
  }
}

export function isEmpty(): boolean {
  return getMockScenario() === "empty";
}

export function json(body: JsonBodyType) {
  return HttpResponse.json(body);
}

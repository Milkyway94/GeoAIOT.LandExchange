// Logic thuần của A-14 Nhật ký gọi kết nối (ApiCallLog.dc.html, docs/07 A-14, docs/04 mục 3.18).
// Nhật ký chỉ chứa mã tham chiếu, không dữ liệu cá nhân nguyên bản.
import type { components as Ig } from "@/api/generated/integration-gateway";
import type { BadgeTone } from "@/design";

export type ApiCall = Ig["schemas"]["IntegrationApiCall"];

/** Mã kết quả trên bộ lọc của artboard. */
export const RESULT_CODES: readonly { value: number; label: string }[] = [
  { value: 200, label: "200 — thành công" },
  { value: 400, label: "400 — dữ liệu gửi không hợp lệ" },
  { value: 403, label: "403 — bị từ chối quyền" },
  { value: 404, label: "404 — không tìm thấy" },
  { value: 409, label: "409 — xung đột dữ liệu" },
  { value: 429, label: "429 — vượt hạn mức gọi" },
  { value: 500, label: "500 — lỗi hệ thống đối tác" },
  { value: 504, label: "504 — quá thời gian chờ" },
];

export interface ApiCallFilters {
  endpoint: string;
  status: string;
  /** yyyy-mm-dd theo giờ Việt Nam; rỗng là không giới hạn. */
  from: string;
  to: string;
}

export const EMPTY_FILTERS: ApiCallFilters = { endpoint: "", status: "", from: "", to: "" };

const dayFmt = new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Ho_Chi_Minh", year: "numeric", month: "2-digit", day: "2-digit" });

/** Ngày yyyy-mm-dd theo giờ Việt Nam của một mốc ISO. */
export function vnDay(iso: string | undefined): string {
  if (!iso) return "";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "" : dayFmt.format(d);
}

export function isSuccess(c: ApiCall): boolean {
  return typeof c.http_status === "number" && c.http_status >= 200 && c.http_status < 300;
}

/** 403 (đầu nối chưa được cấp quyền) hoặc không có mã HTTP: độ trễ hiện dấu gạch, không 0 ms (docs/07 A-14). */
export function latencyText(c: ApiCall, fmt: (n: number) => string): string {
  if (c.http_status === 403 || c.http_status === null || c.http_status === undefined) return "—";
  return typeof c.latency_ms === "number" ? `${fmt(c.latency_ms)} ms` : "—";
}

export function statusTone(code: number | null | undefined): BadgeTone {
  if (typeof code !== "number") return "m";
  if (code >= 200 && code < 300) return "ok";
  if (code === 403 || code === 429 || code === 409 || code === 404) return "w";
  return "e";
}

export function applyFilters(rows: readonly ApiCall[], f: ApiCallFilters): ApiCall[] {
  return rows.filter((c) => {
    if (f.endpoint && c.endpoint_code !== f.endpoint) return false;
    if (f.status && String(c.http_status ?? "") !== f.status) return false;
    const day = vnDay(c.occurred_at);
    if (f.from && day < f.from) return false;
    if (f.to && day > f.to) return false;
    return true;
  });
}

export function hasFilters(f: ApiCallFilters): boolean {
  return Boolean(f.endpoint || f.status || f.from || f.to);
}

export interface ConnectorStat {
  code: string;
  calls: number;
  /** Phần trăm; null khi không có lượt gọi nào. */
  successPct: number | null;
  /** Độ trễ phân vị 95 trên các lượt có mã HTTP khác 403; null khi không có. */
  p95: number | null;
}

/** Phân vị 95 theo cách lấy hạng gần nhất (nearest-rank). */
export function p95(values: readonly number[]): number | null {
  if (values.length === 0) return null;
  const sorted = [...values].sort((a, b) => a - b);
  const rank = Math.ceil(0.95 * sorted.length);
  return sorted[Math.max(0, rank - 1)] ?? null;
}

/** Thống kê theo đầu nối trên các lượt gọi đã tải (API chưa có số liệu tổng hợp theo đầu nối). */
export function statsByConnector(rows: readonly ApiCall[], codes: readonly string[]): ConnectorStat[] {
  return codes.map((code) => {
    const mine = rows.filter((r) => r.endpoint_code === code);
    const ok = mine.filter(isSuccess).length;
    const lat = mine.filter((r) => r.http_status !== 403 && typeof r.latency_ms === "number").map((r) => r.latency_ms as number);
    return { code, calls: mine.length, successPct: mine.length ? (ok / mine.length) * 100 : null, p95: p95(lat) };
  });
}

/** Phần dữ liệu trả về của POST /admin/integrations/api-calls/export (khai `type: object`), đọc phòng thủ. */
export function exportOutcome(data: unknown): { code: string | null; pendingApproval: boolean } {
  if (!data || typeof data !== "object") return { code: null, pendingApproval: false };
  const d = data as Record<string, unknown>;
  return {
    code: typeof d.export_code === "string" ? d.export_code : null,
    pendingApproval: d.status === "pending_approval",
  };
}

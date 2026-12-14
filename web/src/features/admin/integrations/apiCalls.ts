// Logic thuần của A-14 Nhật ký gọi kết nối (ApiCallLog.dc.html, docs/07 A-14, docs/04 mục 3.18).
// Nhật ký chỉ chứa mã tham chiếu, không dữ liệu cá nhân nguyên bản.
import type { components as Ig } from "@/api/generated/integration-gateway";
import type { BadgeTone } from "@/design";

export type ApiCall = Ig["schemas"]["IntegrationApiCall"];

export type IntegrationCallFilter = Ig["schemas"]["IntegrationCallFilter"];
export type IntegrationCallExport = Ig["schemas"]["IntegrationCallExport"];

/**
 * Mã kết quả trên bộ lọc của artboard, ánh xạ sang result_code (QT-IL8). result_code là "mã theo quy ước đầu nối"
 * (land_parcel V001), hợp đồng chưa có danh mục; ánh xạ theo hiện thực T3.1: ok, http_<mã>, not_found, timeout.
 * CẦN CHỐT: T3.3b-RESULT-CODE-MAP — danh mục result_code hoặc tham số lọc theo http_status.
 */
export const RESULT_CODES: readonly { value: string; label: string }[] = [
  { value: "ok", label: "200 — thành công" },
  { value: "http_400", label: "400 — dữ liệu gửi không hợp lệ" },
  { value: "http_403", label: "403 — bị từ chối quyền" },
  { value: "not_found", label: "404 — không tìm thấy" },
  { value: "http_409", label: "409 — xung đột dữ liệu" },
  { value: "http_429", label: "429 — vượt hạn mức gọi" },
  { value: "http_500", label: "500 — lỗi hệ thống đối tác" },
  { value: "timeout", label: "504 — quá thời gian chờ" },
];

export interface ApiCallFilters {
  endpoint: string;
  /** result_code */
  status: string;
  /** yyyy-mm-dd theo giờ Việt Nam; rỗng là không giới hạn. */
  from: string;
  to: string;
  caseCode: string;
  /** Số nguyên ms dạng chuỗi; rỗng là không giới hạn. */
  minLatency: string;
}

export const EMPTY_FILTERS: ApiCallFilters = { endpoint: "", status: "", from: "", to: "", caseCode: "", minLatency: "" };

/** Mẫu mã hồ sơ của tham số case_code (integration-gateway.openapi.yaml). */
export const CASE_CODE_PATTERN = /^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$/;

export function apiCallFilterError(f: ApiCallFilters): string | null {
  const code = f.caseCode.trim().toUpperCase();
  if (code && !CASE_CODE_PATTERN.test(code)) return "Mã hồ sơ có dạng XX-XX-000-0000 (ví dụ CT-NK-025-148).";
  if (f.minLatency.trim() && !/^\d+$/.test(f.minLatency.trim())) return "Độ trễ tối thiểu là số nguyên mili giây, không âm.";
  if (f.from && f.to && f.to < f.from) return "Ngày “đến” phải sau hoặc bằng ngày “từ”.";
  return null;
}

/**
 * Tham số lọc gửi lên máy chủ (QT-IL8), cũng là thân kết xuất IntegrationCallFilter. Ngày theo giờ Việt Nam:
 * từ 00:00:00 ngày đầu đến 23:59:59 ngày cuối, kèm múi giờ +07:00.
 */
export function toCallFilter(f: ApiCallFilters): IntegrationCallFilter {
  const code = f.caseCode.trim().toUpperCase();
  const lat = f.minLatency.trim();
  return {
    ...(f.endpoint ? { endpoint_code: f.endpoint } : {}),
    ...(f.status ? { result_code: f.status } : {}),
    ...(f.from ? { occurred_from: `${f.from}T00:00:00+07:00` } : {}),
    ...(f.to ? { occurred_to: `${f.to}T23:59:59+07:00` } : {}),
    ...(lat ? { min_latency_ms: Number(lat) } : {}),
    ...(code ? { case_code: code } : {}),
  };
}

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

export function hasFilters(f: ApiCallFilters): boolean {
  return Boolean(f.endpoint || f.status || f.from || f.to || f.caseCode.trim() || f.minLatency.trim());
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

/** Tổng hợp 24 giờ theo đầu nối từ GET /admin/integrations (QT-IL8): tổng lượt gọi, tổng bị từ chối, p95 cao nhất. */
export interface Totals24h {
  calls: number | null;
  rejected: number | null;
  /** p95 cao nhất trong các đầu nối có lượt gọi; null khi không đầu nối nào có số. */
  worstP95: { code: string; ms: number } | null;
}

interface EndpointStats {
  code?: string;
  calls_24h?: number;
  p95_latency_ms_24h?: number | null;
  rejected_24h?: number;
}

export function totals24h(endpoints: readonly EndpointStats[]): Totals24h {
  const withCalls = endpoints.filter((e) => typeof e.calls_24h === "number");
  const withRejected = endpoints.filter((e) => typeof e.rejected_24h === "number");
  let worst: { code: string; ms: number } | null = null;
  for (const e of endpoints) {
    const ms = e.p95_latency_ms_24h;
    if (typeof ms === "number" && (worst === null || ms > worst.ms)) worst = { code: e.code ?? "", ms };
  }
  return {
    calls: withCalls.length ? withCalls.reduce((s, e) => s + (e.calls_24h ?? 0), 0) : null,
    rejected: withRejected.length ? withRejected.reduce((s, e) => s + (e.rejected_24h ?? 0), 0) : null,
    worstP95: worst,
  };
}

/** Lỗi 422 EXPORT_APPROVAL_REQUIRED: vượt ngưỡng, chuyển sang luồng POST /admin/exports (QT-IL7). */
export function needsExportApproval(e: unknown): boolean {
  return typeof e === "object" && e !== null && (e as { code?: unknown }).code === "EXPORT_APPROVAL_REQUIRED";
}

const CSV_COLUMNS: readonly (keyof ApiCall)[] = [
  "occurred_at", "endpoint_code", "operation", "direction", "case_code", "http_status", "result_code", "latency_ms", "retry_count", "trace_id",
];

function csvCell(v: unknown): string {
  if (v === null || v === undefined) return "";
  const s = String(v);
  // Chặn công thức bảng tính (CSV injection) và thoát dấu nháy.
  const safe = /^[=+\-@\t\r]/.test(s) ? `'${s}` : s;
  return /[",\n\r]/.test(safe) ? `"${safe.replace(/"/g, '""')}"` : safe;
}

/** Tệp CSV siêu dữ liệu lượt gọi (không có nội dung thông điệp, QT-IL4). */
export function callsToCsv(items: readonly ApiCall[]): string {
  const head = CSV_COLUMNS.join(",");
  const rows = items.map((c) => CSV_COLUMNS.map((k) => csvCell(c[k])).join(","));
  return [head, ...rows].join("\r\n");
}

// Mô hình màn A-09 Báo cáo và thống kê (Reports.dc.html), task T4.7. Bốn endpoint case-volume, by-case-type,
// article55-pass-rate, revenue có `data: object` và không khai báo tham số kỳ trong hợp đồng; trường đọc theo
// reporting-service T4.1 (AdminReportQueries). Cần sửa hợp đồng: khai báo period_from, period_to, case_type và lược đồ.
import type { components as Rp } from "@/api/generated/reporting-service";
import type { CaseType } from "@/design";

export type AreaRow = Rp["schemas"]["AdminUnitReportRow"];

export interface CaseVolume {
  case_count: number;
  total_value_vnd: number | null;
  monthly: { month: string; case_count: number; total_value_vnd: number | null }[];
}

export interface CaseTypeRow {
  case_type: CaseType;
  case_count: number;
  total_value_vnd: number | null;
  completed_count?: number;
  rejected_count?: number;
  returned_count?: number;
}

export interface Article55Row {
  condition_code: string;
  pass_count: number;
  fail_count: number;
  pending_count?: number;
  manual_check_count?: number;
  pass_rate_pct: number | null;
  rejected_case_count?: number;
}

export interface ReportFilters {
  from: string;
  to: string;
  /** "" là toàn bộ địa bàn; "b:<uuid>" chi nhánh (khu vực đăng ký); "l:<mã>" địa bàn trước sắp xếp. */
  area: string;
  caseType: CaseType | "";
}

/** Tham số kỳ gửi kèm (reporting-service đọc period_from, period_to, case_type cho mọi báo cáo). */
export function periodQuery(f: Pick<ReportFilters, "from" | "to" | "caseType">): Record<string, string | string[]> {
  const q: Record<string, string | string[]> = {};
  if (f.from) q.period_from = f.from;
  if (f.to) q.period_to = f.to;
  if (f.caseType) q.case_type = [f.caseType];
  return q;
}

/** Bộ lọc địa bàn sang tham số của by-admin-unit. */
export function areaQuery(area: string): { legacy_province_code?: string; registry_branch_id?: string } {
  if (area.startsWith("b:")) return { registry_branch_id: area.slice(2) };
  if (area.startsWith("l:")) return { legacy_province_code: area.slice(2) };
  return {};
}

const DAY_MS = 86_400_000;

/** Kỳ trước cùng độ dài, liền trước kỳ đang xem (để so sánh "so với kỳ trước"). */
export function previousPeriod(from: string, to: string): { from: string; to: string } | null {
  const a = Date.parse(`${from}T00:00:00Z`);
  const b = Date.parse(`${to}T00:00:00Z`);
  if (!Number.isFinite(a) || !Number.isFinite(b) || b < a) return null;
  const days = Math.round((b - a) / DAY_MS) + 1;
  const prevTo = new Date(a - DAY_MS);
  const prevFrom = new Date(a - days * DAY_MS);
  return { from: prevFrom.toISOString().slice(0, 10), to: prevTo.toISOString().slice(0, 10) };
}

/** Giá trị đồng sang tỷ đồng, một chữ số thập phân; null thì dấu gạch. */
export function toBillion(vnd: number | null | undefined): string {
  if (vnd === null || vnd === undefined) return "—";
  return new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(vnd / 1_000_000_000);
}

/** Tăng trưởng so với kỳ trước, dạng "+9,2%"; không có số kỳ trước hoặc kỳ trước bằng 0 thì null. */
export function growth(current: number | null | undefined, previous: number | null | undefined): string | null {
  if (current === null || current === undefined || previous === null || previous === undefined || previous === 0) return null;
  const pct = ((current - previous) / previous) * 100;
  const text = new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(Math.abs(pct));
  return `${pct >= 0 ? "+" : "−"}${text}%`;
}

/** Nhãn tháng "T1".."T12" từ "YYYY-MM". */
export function monthLabel(ym: string): string {
  const m = Number(ym.slice(5, 7));
  return Number.isFinite(m) && m > 0 ? `T${m}` : ym;
}

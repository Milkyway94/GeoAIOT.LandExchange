// Mô hình màn A-20 Báo cáo định kỳ theo biểu mẫu (PeriodicReports.dc.html), task T4.7.
import type { components as Rp } from "@/api/generated/reporting-service";
import type { BadgeTone, CaseType } from "@/design";

export type PeriodicReport = Rp["schemas"]["PeriodicReport"];
export type PeriodicStatus = NonNullable<PeriodicReport["status"]>;
export type Schedule = Rp["schemas"]["PeriodicReportSchedule"];
export type Frequency = NonNullable<Schedule["frequency"]>;

export const PERIODIC_STATUS_VIEW: Readonly<Record<PeriodicStatus, { label: string; tone: BadgeTone }>> = {
  not_started: { label: "Chưa lập", tone: "m" },
  preparing: { label: "Đã lập, chưa nộp", tone: "i" },
  finalized: { label: "Đã nộp", tone: "ok" },
  overdue: { label: "Quá hạn", tone: "e" },
  adjusted: { label: "Đã đính chính", tone: "w" },
};

export const FREQUENCY_LABEL: Readonly<Record<Frequency, string>> = {
  monthly: "Kỳ tháng",
  quarterly: "Kỳ quý",
  semiannual: "Kỳ sáu tháng",
  annual: "Kỳ năm",
};

/** Số liệu đã chốt của kỳ (figures; trường theo reporting-service PeriodicReportCommands.ComputeFiguresAsync). */
export interface PeriodicFigures {
  case_count?: number;
  total_value_vnd?: number | null;
  by_case_type?: { case_type: CaseType; case_count: number; total_value_vnd?: number | null; completed_count?: number; rejected_count?: number; returned_count?: number }[];
  article55?: { condition_code: string; pass_count?: number; fail_count?: number }[];
  revenue_total_vnd?: number | null;
  notes?: string | null;
}

export function figuresOf(r: Pick<PeriodicReport, "figures">): PeriodicFigures {
  return (r.figures ?? {}) as PeriodicFigures;
}

/** Kỳ đã khoá chỉ đọc: đã nộp hoặc đã đính chính (sửa phải lập bản đính chính, không sửa bản cũ). */
export function isClosed(status: PeriodicStatus | undefined): boolean {
  return status === "finalized" || status === "adjusted";
}

/** Kỳ cho phép lập hoặc lập lại số liệu (periodic_report.prepare). */
export function canPrepare(status: PeriodicStatus | undefined): boolean {
  return status === "not_started" || status === "overdue" || status === "preparing";
}

export interface PeriodicCounts {
  total: number;
  finalized: number;
  notStarted: number;
  overdue: number;
  byFrequency: Partial<Record<Frequency, number>>;
}

export function countReports(rows: readonly PeriodicReport[], schedules: readonly Schedule[]): PeriodicCounts {
  const freqOf = (code: string | undefined) => schedules.find((s) => s.code === code)?.frequency;
  const byFrequency: Partial<Record<Frequency, number>> = {};
  for (const r of rows) {
    const fq = freqOf(r.schedule_code);
    if (fq) byFrequency[fq] = (byFrequency[fq] ?? 0) + 1;
  }
  return {
    total: rows.length,
    finalized: rows.filter((r) => r.status === "finalized" || r.status === "adjusted").length,
    notStarted: rows.filter((r) => r.status === "not_started").length,
    overdue: rows.filter((r) => r.status === "overdue").length,
    byFrequency,
  };
}

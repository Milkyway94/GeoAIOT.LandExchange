// Kỳ báo cáo theo ngày lịch giờ Asia/Ho_Chi_Minh. Hợp đồng reporting-service còn CẦN CHỐT kỳ mặc định
// khi không truyền period_from, period_to; tới khi chốt, client truyền tường minh (contracts/openapi).
const TZ = "Asia/Ho_Chi_Minh";

export type PeriodKind = "last_30_days" | "this_month" | "this_quarter";

export interface Period {
  from: string;
  to: string;
}

const ymdFmt = new Intl.DateTimeFormat("en-CA", { timeZone: TZ, year: "numeric", month: "2-digit", day: "2-digit" });

/** Ngày lịch Việt Nam dạng YYYY-MM-DD của một thời điểm. */
export function vnDate(at: Date): string {
  return ymdFmt.format(at);
}

function pad(n: number): string {
  return String(n).padStart(2, "0");
}

/** Kỳ tính đến hết ngày `now` theo giờ Việt Nam. */
export function periodOf(kind: PeriodKind, now: Date): Period {
  const to = vnDate(now);
  const [y, m] = to.split("-").map(Number) as [number, number, number];
  if (kind === "this_month") return { from: `${y}-${pad(m)}-01`, to };
  if (kind === "this_quarter") return { from: `${y}-${pad(Math.floor((m - 1) / 3) * 3 + 1)}-01`, to };
  const DAY_MS = 86_400_000;
  return { from: vnDate(new Date(now.getTime() - 29 * DAY_MS)), to };
}

/** Kỳ gồm `months` tháng lịch gần nhất tính cả tháng hiện tại (khối giá giao dịch thực tế, C-12). */
export function lastMonths(months: number, now: Date): Period {
  const to = vnDate(now);
  const [y, m] = to.split("-").map(Number) as [number, number, number];
  const startIndex = y * 12 + (m - 1) - (months - 1);
  return { from: `${Math.floor(startIndex / 12)}-${pad((startIndex % 12) + 1)}-01`, to };
}

export const PERIOD_LABELS: Readonly<Record<PeriodKind, string>> = {
  last_30_days: "30 ngày qua",
  this_month: "Tháng này",
  this_quarter: "Quý này",
};

// Logic hiển thị của C-12 (LandPriceLookup.dc.html), tách để kiểm thử.
// Hợp đồng GET /land-prices để `zone` và `period` là object chưa đặc tả trường (xem báo cáo, Cần sửa hợp đồng);
// đọc phòng thủ, thiếu thì coi như không xác định.
import { formatDate } from "@/lib/format";

function str(o: unknown, key: string): string | null {
  if (typeof o !== "object" || o === null) return null;
  const v = (o as Record<string, unknown>)[key];
  return typeof v === "string" && v.trim() !== "" ? v : null;
}

/**
 * Nhãn kỳ bảng giá đang áp dụng. Trả null khi không xác định được kỳ hoặc ngày hiệu lực:
 * khi đó giao diện chặn hiển thị số, vì một con số giá không rõ kỳ là thông tin sai (docs/07 C-12).
 */
export function periodLabel(period: unknown): { name: string; effectiveFrom: string } | null {
  const effective = str(period, "effective_from");
  if (!effective) return null;
  const date = formatDate(effective);
  if (date === "—") return null;
  return { name: str(period, "name") ?? "Bảng giá đất", effectiveFrom: date };
}

export function zoneName(zone: unknown): string | null {
  return str(zone, "name");
}

const POSITION_LABEL: Readonly<Record<string, string>> = {
  position_1: "Vị trí 1",
  position_2: "Vị trí 2",
  position_3: "Vị trí 3",
  position_4: "Vị trí 4",
};

export function positionLabel(code: string | undefined): string {
  return (code && POSITION_LABEL[code]) ?? "—";
}

const kFmt = new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export function formatK(k: number | null | undefined): string {
  return k === null || k === undefined ? "—" : kFmt.format(k);
}

/** "2026-12" → "12/2026"; "T12" cho trục biểu đồ. */
export function monthLabel(month: string): { full: string; short: string } {
  const [y, m] = month.split("-");
  if (!y || !m) return { full: month, short: month };
  return { full: `${m}/${y}`, short: `T${Number(m)}` };
}

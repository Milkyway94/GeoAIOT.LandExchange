// Logic hiển thị của C-12 (LandPriceLookup.dc.html), tách để kiểm thử.
// Lược đồ theo contracts/openapi/pricing-service.openapi.yaml sau task T1.C6: LandPricePeriod
// (period_name, valid_from), LandPriceZone (zone_code, name). Đọc phòng thủ: thiếu thì coi như không xác định.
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
  const effective = str(period, "valid_from");
  if (!effective) return null;
  const date = formatDate(effective);
  if (date === "—") return null;
  return { name: str(period, "period_name") ?? "Bảng giá đất", effectiveFrom: date };
}

/** Tiêu đề bảng kiểu artboard: "Đường Nguyễn Văn Cừ — Phường Tân An". */
export function zoneName(zone: unknown): string | null {
  const name = str(zone, "name");
  if (!name) return null;
  const unit = typeof zone === "object" && zone !== null ? str((zone as Record<string, unknown>).admin_unit, "name") : null;
  return unit ? `${name} — ${unit}` : name;
}

/** Giá trị ô chọn "Tất cả các đường": gọi GET /land-prices/compare thay cho GET /land-prices (docs/04 mục 3.10). */
export const ALL_ZONES = "__tat-ca";

export interface PriceSelection {
  unit: string;
  zone: string;
  landType: string;
}

/**
 * Lựa chọn hiệu lực của bộ lọc: giá trị người dùng chọn, thiếu thì lấy mục đầu của danh mục
 * (loại đất ưu tiên ODT như artboard). Trả null khi chưa đủ ba giá trị.
 */
export function resolveSelection(
  draft: PriceSelection,
  units: readonly { code: string }[],
  zones: readonly { zone_code: string }[],
  landTypes: readonly { code: string }[],
): PriceSelection | null {
  const unit = draft.unit || units[0]?.code || "";
  const landType = draft.landType || (landTypes.find((t) => t.code === "ODT") ?? landTypes[0])?.code || "";
  const zoneOk = draft.zone === ALL_ZONES || zones.some((z) => z.zone_code === draft.zone);
  const zone = (zoneOk ? draft.zone : "") || zones[0]?.zone_code || "";
  return unit && landType && zone ? { unit, zone, landType } : null;
}

/** Độ dài thanh so sánh theo giá cao nhất, phần trăm nguyên. */
export function barPercent(value: number, max: number): number {
  if (!(max > 0) || !(value > 0)) return 0;
  return Math.max(1, Math.round((value / max) * 100));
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

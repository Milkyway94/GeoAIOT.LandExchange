// Định dạng hiển thị: giờ Asia/Ho_Chi_Minh, tiền là số nguyên đồng, diện tích m² hai chữ số thập phân.
const TZ = "Asia/Ho_Chi_Minh";

const dateFmt = new Intl.DateTimeFormat("vi-VN", {
  timeZone: TZ,
  day: "2-digit",
  month: "2-digit",
  year: "numeric",
});

const timeFmt = new Intl.DateTimeFormat("vi-VN", {
  timeZone: TZ,
  hour: "2-digit",
  minute: "2-digit",
  hour12: false,
});

const partsFmt = new Intl.DateTimeFormat("en-GB", {
  timeZone: TZ,
  day: "2-digit",
  month: "2-digit",
  year: "numeric",
});

const areaFmt = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 2 });
const intFmt = new Intl.NumberFormat("vi-VN");
const twoDecFmt = new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

function toDate(iso: string | null | undefined): Date | null {
  if (!iso) return null;
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? null : d;
}

/** Ngày dạng 05/12/2026 theo giờ Việt Nam. Thiếu giá trị thì trả dấu gạch. */
export function formatDate(iso: string | null | undefined): string {
  const d = toDate(iso);
  return d ? dateFmt.format(d) : "—";
}

/** Ngày giờ dạng "06/12/2026 14:32" theo giờ Việt Nam. */
export function formatDateTime(iso: string | null | undefined): string {
  const d = toDate(iso);
  return d ? `${dateFmt.format(d)} ${timeFmt.format(d)}` : "—";
}

/** Tách ngày và tháng/năm theo giờ Việt Nam, dùng cho cột ngày ở danh sách tin (News.dc.html). */
export function datePartsVn(iso: string | null | undefined): { day: string; monthYear: string } | null {
  const d = toDate(iso);
  if (!d) return null;
  const [day, month, year] = partsFmt.format(d).split("/");
  return { day: day ?? "", monthYear: `${month ?? ""}/${year ?? ""}` };
}

/** Diện tích lưu bằng m² hai chữ số thập phân; hiển thị tối đa hai chữ số, bỏ số 0 thừa. */
export function formatArea(m2: number | null | undefined): string {
  if (m2 === null || m2 === undefined || Number.isNaN(m2)) return "—";
  return `${areaFmt.format(Math.round(m2 * 100) / 100)} m²`;
}

const BILLION = 1_000_000_000;
const MILLION = 1_000_000;

/** Giá dạng rút gọn như thiết kế: "2,80 tỷ", "980 triệu". Đầu vào là số nguyên đồng. */
export function formatPriceShort(vnd: number | null | undefined): string {
  if (vnd === null || vnd === undefined) return "—";
  if (vnd >= BILLION) return `${twoDecFmt.format(vnd / BILLION)} tỷ`;
  if (vnd >= MILLION) return `${intFmt.format(Math.round(vnd / MILLION))} triệu`;
  return `${intFmt.format(vnd)} đồng`;
}

/** Đơn giá trên m² dạng "23,75 tr/m²". Đầu vào là số nguyên đồng trên m². */
export function formatPricePerM2(vndPerM2: number | null | undefined): string {
  if (vndPerM2 === null || vndPerM2 === undefined) return "—";
  return `${twoDecFmt.format(vndPerM2 / MILLION)} tr/m²`;
}

/** Số tiền đầy đủ theo đồng, nhóm ba chữ số: "8.400.000". */
export function formatVnd(vnd: number | null | undefined): string {
  if (vnd === null || vnd === undefined) return "—";
  return intFmt.format(Math.round(vnd));
}

/**
 * Tên phường, xã của một AdminUnitRef. `name` có thể null khi service chưa tra được tên (hợp đồng
 * T2.C1/T2.C2): hiển thị mã đơn vị thay tên, không tự suy tên; không có cả hai thì dấu gạch.
 */
export function unitName(ref: { code?: string | null; name?: string | null } | null | undefined): string {
  return ref?.name || ref?.code || "—";
}

export function formatInt(n: number | null | undefined): string {
  return n === null || n === undefined ? "—" : intFmt.format(n);
}

/** Phần trăm hai chữ số thập phân: "55,09%". null thì dấu gạch, không hiển thị 0. */
export function formatPercent(pct: number | null | undefined): string {
  if (pct === null || pct === undefined || Number.isNaN(pct)) return "—";
  return `${twoDecFmt.format(pct)}%`;
}

/** Tỷ lệ thay đổi giữa kỳ này và kỳ trước, dạng "+12,4%". Thiếu một vế hoặc kỳ trước bằng 0 thì null. */
export function changeRatio(current: number | null | undefined, previous: number | null | undefined): string | null {
  if (current === null || current === undefined || previous === null || previous === undefined || previous === 0) {
    return null;
  }
  const pct = ((current - previous) / previous) * 100;
  const s = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 1, minimumFractionDigits: 1 }).format(
    Math.abs(pct),
  );
  return `${pct >= 0 ? "+" : "−"}${s}%`;
}

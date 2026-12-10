// Định dạng hiển thị: giờ Asia/Ho_Chi_Minh, tiền là số nguyên đồng, diện tích m² hai chữ số thập phân.
const TZ = "Asia/Ho_Chi_Minh";

const dateFmt = new Intl.DateTimeFormat("vi-VN", {
  timeZone: TZ,
  day: "2-digit",
  month: "2-digit",
  year: "numeric",
});

const areaFmt = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 2 });
const intFmt = new Intl.NumberFormat("vi-VN");

/** Ngày dạng 05/12/2026 theo giờ Việt Nam. Thiếu giá trị thì trả dấu gạch. */
export function formatDate(iso: string | null | undefined): string {
  if (!iso) return "—";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "—" : dateFmt.format(d);
}

export function formatArea(m2: number | null | undefined): string {
  if (m2 === null || m2 === undefined) return "—";
  return `${areaFmt.format(m2)} m²`;
}

const BILLION = 1_000_000_000;
const MILLION = 1_000_000;

/** Giá dạng rút gọn như thiết kế: "2,80 tỷ", "980 triệu". Đầu vào là số nguyên đồng. */
export function formatPriceShort(vnd: number | null | undefined): string {
  if (vnd === null || vnd === undefined) return "—";
  if (vnd >= BILLION) {
    return `${new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(vnd / BILLION)} tỷ`;
  }
  if (vnd >= MILLION) return `${intFmt.format(Math.round(vnd / MILLION))} triệu`;
  return `${intFmt.format(vnd)} đồng`;
}

export function formatInt(n: number | null | undefined): string {
  return n === null || n === undefined ? "—" : intFmt.format(n);
}

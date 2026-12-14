// Bộ lọc tra cứu tin rao bán (M-Search, M-MapSearch). Hàm thuần, có kiểm thử đơn vị.
// Khoảng giá, diện tích là lựa chọn hiển thị của bộ lọc, gửi đúng tham số price_min/price_max/area_min/area_max của GET /listings.

export interface Band {
  value: string;
  label: string;
  min?: number;
  max?: number;
}

const BILLION = 1_000_000_000;

export const PRICE_BANDS: readonly Band[] = [
  { value: "", label: "Mọi mức giá" },
  { value: "lt1", label: "Dưới 1 tỷ", max: BILLION },
  { value: "1-3", label: "1 – 3 tỷ", min: BILLION, max: 3 * BILLION },
  { value: "lt3", label: "Dưới 3 tỷ", max: 3 * BILLION },
  { value: "3-5", label: "3 – 5 tỷ", min: 3 * BILLION, max: 5 * BILLION },
  { value: "gt5", label: "Trên 5 tỷ", min: 5 * BILLION },
];

export const AREA_BANDS: readonly Band[] = [
  { value: "", label: "Mọi diện tích" },
  { value: "lt100", label: "Dưới 100 m²", max: 100 },
  { value: "100-500", label: "100 – 500 m²", min: 100, max: 500 },
  { value: "500-1000", label: "500 – 1.000 m²", min: 500, max: 1000 },
  { value: "gt1000", label: "Trên 1.000 m²", min: 1000 },
];

export interface ListingFilter {
  q: string;
  unit: string;
  landType: string;
  price: string;
  area: string;
}

export const EMPTY_FILTER: ListingFilter = { q: "", unit: "", landType: "", price: "", area: "" };

export interface ListingQuery {
  q?: string;
  admin_unit_code?: string[];
  land_type_code?: string[];
  price_min?: number;
  price_max?: number;
  area_min?: number;
  area_max?: number;
  status: ["published"];
  page_size: number;
  sort: string;
}

/** Tham số GET /listings từ bộ lọc. Chỉ tin đang rao bán (published) hiện ở cổng công dân. */
export function toListingQuery(f: ListingFilter, pageSize = 20): ListingQuery {
  const price = PRICE_BANDS.find((b) => b.value === f.price);
  const area = AREA_BANDS.find((b) => b.value === f.area);
  return {
    ...(f.q.trim() ? { q: f.q.trim() } : {}),
    ...(f.unit ? { admin_unit_code: [f.unit] } : {}),
    ...(f.landType ? { land_type_code: [f.landType] } : {}),
    ...(price?.min !== undefined ? { price_min: price.min } : {}),
    ...(price?.max !== undefined ? { price_max: price.max } : {}),
    ...(area?.min !== undefined ? { area_min: area.min } : {}),
    ...(area?.max !== undefined ? { area_max: area.max } : {}),
    status: ["published"],
    page_size: pageSize,
    sort: "-published_at",
  };
}

/** Số bộ lọc đang bật (hiện trên chip "Lọc thêm"). */
export function activeFilterCount(f: ListingFilter): number {
  return [f.unit, f.landType, f.price, f.area].filter(Boolean).length;
}

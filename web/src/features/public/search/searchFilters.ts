// Bộ lọc tra cứu tin rao bán (C-02, Search.dc.html) ↔ tham số URL ↔ tham số GET /listings.
// Khoảng giá và diện tích lấy đúng các mức trên artboard; tiền là số nguyên đồng, diện tích m².
import type { ListingStatus } from "@/design";

const MILLION = 1_000_000;
const BILLION = 1_000_000_000;

export interface RangeOption {
  value: string;
  label: string;
  min?: number;
  max?: number;
}

export const PRICE_RANGES: readonly RangeOption[] = [
  { value: "duoi-500tr", label: "Dưới 500 triệu", max: 500 * MILLION },
  { value: "500tr-1ty", label: "500 triệu — 1 tỷ", min: 500 * MILLION, max: BILLION },
  { value: "1-3ty", label: "1 tỷ — 3 tỷ", min: BILLION, max: 3 * BILLION },
  { value: "3-5ty", label: "3 tỷ — 5 tỷ", min: 3 * BILLION, max: 5 * BILLION },
  { value: "tren-5ty", label: "Trên 5 tỷ", min: 5 * BILLION },
];

export const AREA_RANGES: readonly RangeOption[] = [
  { value: "duoi-50", label: "Dưới 50 m²", max: 50 },
  { value: "50-100", label: "50 — 100 m²", min: 50, max: 100 },
  { value: "100-200", label: "100 — 200 m²", min: 100, max: 200 },
  { value: "200-500", label: "200 — 500 m²", min: 200, max: 500 },
  { value: "tren-500", label: "Trên 500 m²", min: 500 },
];

export const STATUS_OPTIONS: readonly { value: string; label: string; statuses: readonly ListingStatus[] }[] = [
  { value: "cong-bo", label: "Đang công bố", statuses: ["published"] },
  { value: "dat-coc", label: "Đã đặt cọc", statuses: ["deposited"] },
  { value: "hoan-tat", label: "Đã hoàn tất", statuses: ["completed"] },
];

export const SORT_OPTIONS: readonly { value: string; label: string; sort: string }[] = [
  { value: "moi-nhat", label: "Mới nhất", sort: "-published_at" },
  { value: "gia-tang", label: "Giá tăng dần", sort: "price_vnd" },
  { value: "gia-giam", label: "Giá giảm dần", sort: "-price_vnd" },
  { value: "dien-tich", label: "Diện tích", sort: "-area_m2" },
];

export const PAGE_SIZE = 10;

export interface SearchState {
  q: string;
  /** admin_unit_code, chọn từ GET /admin-units. */
  unit: string;
  /** land_type_code, chọn từ GET /land-types. */
  landType: string;
  price: string;
  area: string;
  status: string;
  sort: string;
  page: number;
}

export const EMPTY_FILTERS: Omit<SearchState, "q" | "sort" | "page"> = { unit: "", landType: "", price: "", area: "", status: "" };

/** Mã danh mục nhận từ URL: chữ, số, gạch nối, gạch dưới; giá trị khác bị bỏ. Danh mục thật do máy chủ kiểm. */
const CODE_RE = /^[A-Za-z0-9_-]{1,32}$/;

function code(v: string | null): string {
  return v && CODE_RE.test(v) ? v : "";
}

/** Đọc trạng thái từ URL; giá trị lạ bị bỏ qua, không làm hỏng trang. */
export function readSearchState(params: URLSearchParams): SearchState {
  const pick = (key: string, options: readonly { value: string }[]): string => {
    const v = params.get(key) ?? "";
    return options.some((o) => o.value === v) ? v : "";
  };
  const page = Number(params.get("trang") ?? "1");
  return {
    q: (params.get("q") ?? "").slice(0, 200),
    unit: code(params.get("phuong-xa")),
    landType: code(params.get("loai-dat")),
    price: pick("gia", PRICE_RANGES),
    area: pick("dien-tich", AREA_RANGES),
    status: pick("trang-thai", STATUS_OPTIONS),
    sort: pick("sap-xep", SORT_OPTIONS) || "moi-nhat",
    page: Number.isInteger(page) && page >= 1 ? page : 1,
  };
}

/** Ghi trạng thái ra URL; bỏ tham số mặc định để đường dẫn gọn. */
export function writeSearchState(s: SearchState): string {
  const p = new URLSearchParams();
  if (s.q) p.set("q", s.q);
  if (s.unit) p.set("phuong-xa", s.unit);
  if (s.landType) p.set("loai-dat", s.landType);
  if (s.price) p.set("gia", s.price);
  if (s.area) p.set("dien-tich", s.area);
  if (s.status) p.set("trang-thai", s.status);
  if (s.sort && s.sort !== "moi-nhat") p.set("sap-xep", s.sort);
  if (s.page > 1) p.set("trang", String(s.page));
  return p.toString();
}

export interface ListingsQuery {
  q?: string;
  admin_unit_code?: string[];
  land_type_code?: string[];
  price_min?: number;
  price_max?: number;
  area_min?: number;
  area_max?: number;
  status?: ListingStatus[];
  sort: string;
  page: number;
  page_size: number;
}

/** Tham số GET /listings tương ứng (docs/04 mục 3.3). */
export function toListingsQuery(s: SearchState): ListingsQuery {
  const price = PRICE_RANGES.find((r) => r.value === s.price);
  const area = AREA_RANGES.find((r) => r.value === s.area);
  const status = STATUS_OPTIONS.find((o) => o.value === s.status);
  const sort = SORT_OPTIONS.find((o) => o.value === s.sort)?.sort ?? "-published_at";
  return {
    ...(s.q ? { q: s.q } : {}),
    ...(s.unit ? { admin_unit_code: [s.unit] } : {}),
    ...(s.landType ? { land_type_code: [s.landType] } : {}),
    ...(price?.min !== undefined ? { price_min: price.min } : {}),
    ...(price?.max !== undefined ? { price_max: price.max } : {}),
    ...(area?.min !== undefined ? { area_min: area.min } : {}),
    ...(area?.max !== undefined ? { area_max: area.max } : {}),
    ...(status ? { status: [...status.statuses] } : {}),
    sort,
    page: s.page,
    page_size: PAGE_SIZE,
  };
}

/** Tên hiển thị của mã phường xã, loại đất lấy từ danh mục; chưa tải xong thì dùng mã. */
export interface FilterNames {
  unit?: (code: string) => string | undefined;
  landType?: (code: string) => string | undefined;
}

/** Nhãn các bộ lọc đang áp, dùng cho trạng thái rỗng (docs/07 C-02). */
export function activeFilterLabels(s: SearchState, names: FilterNames = {}): string[] {
  return [
    s.q ? `từ khoá “${s.q}”` : "",
    s.unit ? (names.unit?.(s.unit) ?? s.unit) : "",
    s.landType ? (names.landType?.(s.landType) ?? s.landType) : "",
    PRICE_RANGES.find((r) => r.value === s.price)?.label ?? "",
    AREA_RANGES.find((r) => r.value === s.area)?.label ?? "",
    STATUS_OPTIONS.find((o) => o.value === s.status)?.label ?? "",
  ].filter(Boolean);
}

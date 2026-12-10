// Cấu hình bản đồ C-03 (MapSearch.dc.html): lớp, nguồn tile, khung nhìn. Tách khỏi MapLibre để kiểm thử.
import { API_BASE_URL } from "@/api/client";

export type LayerKey = "admin-units" | "listings" | "planning" | "price-zones" | "satellite";

export interface LayerDef {
  key: LayerKey;
  label: string;
  /** null: lớp không đi qua pg_tileserv của sàn. */
  sourceLayer: string | null;
  defaultOn: boolean;
}

/**
 * Năm lớp trên artboard. Tên source-layer trong tile vector là đề xuất theo tên đường dẫn /tiles/*,
 * CẦN CHỐT: TILE-LAYER — tên bảng hoặc hàm pg_tileserv phát hành (task T1.9).
 */
export const MAP_LAYERS: readonly LayerDef[] = [
  { key: "admin-units", label: "Ranh giới phường, xã", sourceLayer: "admin_units", defaultOn: true },
  { key: "listings", label: "Thửa đất đang rao bán", sourceLayer: "listings", defaultOn: true },
  { key: "planning", label: "Quy hoạch sử dụng đất", sourceLayer: "planning", defaultOn: false },
  { key: "price-zones", label: "Bảng giá đất theo vùng", sourceLayer: "price_zones", defaultOn: false },
  // Ảnh vệ tinh là dịch vụ ngoài, chưa có giả lập trong infra/mocks: không gọi ra ngoài.
  { key: "satellite", label: "Ảnh vệ tinh", sourceLayer: null, defaultOn: false },
];

/** Tâm và mức thu phóng ban đầu: trung tâm TP. Cần Thơ (phường Ninh Kiều). */
export const INITIAL_VIEW = { center: [105.78, 10.03] as [number, number], zoom: 11 };

export interface TileConfig {
  /** Mẫu URL tile vector cho một lớp, có {z}/{x}/{y}. */
  urlFor: (layer: LayerKey) => string;
  /** true khi dùng tile giả lập rỗng vì chưa cấu hình pg_tileserv. */
  isMock: boolean;
}

/** Nguồn tile: NEXT_PUBLIC_TILE_URL (pg_tileserv qua gateway); chưa đặt thì /tiles của API giả lập trả tile rỗng. */
export function tileConfig(envUrl: string | undefined): TileConfig {
  const configured = envUrl?.trim();
  const base = (configured || `${API_BASE_URL}/tiles`).replace(/\/+$/, "");
  return { urlFor: (layer) => `${base}/${layer}/{z}/{x}/{y}`, isMock: !configured };
}

export interface Bounds {
  west: number;
  south: number;
  east: number;
  north: number;
}

/** Khung nhìn theo quy ước tham số bbox: minLon,minLat,maxLon,maxLat, làm tròn 5 chữ số (≈1 m). */
export function toBboxParam(b: Bounds): string {
  const r = (n: number) => Math.round(n * 1e5) / 1e5;
  return [r(b.west), r(b.south), r(b.east), r(b.north)].join(",");
}

/** Khung nhìn ban đầu tương ứng INITIAL_VIEW trước khi bản đồ dựng xong (để tải danh sách thay thế ngay). */
export const INITIAL_BOUNDS: Bounds = { west: 105.3, south: 9.5, east: 106.2, north: 10.35 };

export const PRICE_BANDS: readonly { value: string; label: string; min?: number; max?: number }[] = [
  { value: "duoi-1ty", label: "Dưới 1 tỷ", max: 1_000_000_000 },
  { value: "1-3ty", label: "1 — 3 tỷ", min: 1_000_000_000, max: 3_000_000_000 },
  { value: "3-5ty", label: "3 — 5 tỷ", min: 3_000_000_000, max: 5_000_000_000 },
  { value: "tren-5ty", label: "Trên 5 tỷ", min: 5_000_000_000 },
];

export const AREA_BANDS: readonly { value: string; label: string; min?: number; max?: number }[] = [
  { value: "duoi-100", label: "Dưới 100 m²", max: 100 },
  { value: "100-500", label: "100 — 500 m²", min: 100, max: 500 },
  { value: "tren-500", label: "Trên 500 m²", min: 500 },
];

/** Hai điểm coi là cùng vị trí khi lệch dưới khoảng này (độ), dùng để nối ghim giá với tin rao bán. */
const SAME_POINT_EPS = 1e-4;

export function samePoint(a: { lon?: number; lat?: number } | undefined, b: { lon?: number; lat?: number } | undefined): boolean {
  if (a?.lon === undefined || a.lat === undefined || b?.lon === undefined || b.lat === undefined) return false;
  return Math.abs(a.lon - b.lon) < SAME_POINT_EPS && Math.abs(a.lat - b.lat) < SAME_POINT_EPS;
}

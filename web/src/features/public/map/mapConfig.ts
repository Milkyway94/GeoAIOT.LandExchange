// Cấu hình bản đồ C-03 (MapSearch.dc.html): lớp, nguồn tile, khung nhìn. Tách khỏi MapLibre để kiểm thử.
import { API_BASE_URL } from "@/api/client";

export type LayerKey = "admin-units" | "listings" | "planning" | "price-zones" | "satellite";

export interface LayerDef {
  key: LayerKey;
  label: string;
  /** null: lớp không có nguồn tile vector của sàn. */
  sourceLayer: string | null;
  defaultOn: boolean;
  /** Lý do lớp chưa tải được, hiển thị cạnh ô chọn (docs/07 C-03: không vẽ dữ liệu minh hoạ). */
  unavailable?: string;
}

/**
 * Năm lớp trên artboard. Ba lớp listings, admin-units (và parcels) do pg_tileserv phục vụ qua gateway; tên
 * source-layer khớp ST_AsMVT trong infra/geo-tile/sql/020-ham-mvt.sql (task T1.9). Hai lớp quy hoạch và vùng giá
 * chưa có nguồn tile (docs/04 mục 1.9, CẦN CHỐT: T1.9-PLANNING-LAYER, T1.9-PRICE-ZONE-LAYER): hiển thị là không
 * tải được, không vẽ dữ liệu minh hoạ.
 */
export const MAP_LAYERS: readonly LayerDef[] = [
  { key: "listings", label: "Thửa đất đang rao bán", sourceLayer: "listings", defaultOn: true },
  { key: "admin-units", label: "Ranh giới phường, xã", sourceLayer: "admin_units", defaultOn: true },
  { key: "planning", label: "Quy hoạch sử dụng đất", sourceLayer: null, defaultOn: false, unavailable: "lớp chưa tải được: chưa có nguồn dữ liệu" },
  { key: "price-zones", label: "Bản đồ giá đất theo vùng", sourceLayer: null, defaultOn: false, unavailable: "lớp chưa tải được: chưa có nguồn dữ liệu" },
  // Ảnh vệ tinh là dịch vụ ngoài, chưa có giả lập trong infra/mocks: không gọi ra ngoài.
  { key: "satellite", label: "Ảnh vệ tinh", sourceLayer: null, defaultOn: false, unavailable: "chưa cấu hình nguồn lớp" },
];

/** Tâm và mức thu phóng ban đầu: trung tâm TP. Cần Thơ (phường Ninh Kiều). */
export const INITIAL_VIEW = { center: [105.78, 10.03] as [number, number], zoom: 11 };

export interface TileConfig {
  /** Mẫu URL tile vector cho một lớp, có {z}/{x}/{y}. */
  urlFor: (layer: LayerKey) => string;
  /** true khi dùng tile giả lập rỗng vì chưa cấu hình pg_tileserv. */
  isMock: boolean;
}

/** Nguồn tile: TILE_URL đọc lúc chạy (src/lib/runtimeConfig.ts) (pg_tileserv qua gateway); chưa đặt thì /tiles của API giả lập trả tile rỗng. */
export function tileConfig(envUrl: string | undefined): TileConfig {
  const configured = envUrl?.trim();
  const base = (configured || `${API_BASE_URL}/tiles`).replace(/\/+$/, "");
  return { urlFor: (layer) => `${base}/${layer}/{z}/{x}/{y}.mvt`, isMock: !configured };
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

export function samePoint(a: { lon?: number; lat?: number } | null | undefined, b: { lon?: number; lat?: number } | null | undefined): boolean {
  if (a?.lon === undefined || a.lat === undefined || b?.lon === undefined || b.lat === undefined) return false;
  return Math.abs(a.lon - b.lon) < SAME_POINT_EPS && Math.abs(a.lat - b.lat) < SAME_POINT_EPS;
}

export type PinTone = "ok" | "w" | "e" | "m";

/** Sắc thái chú giải theo listing_status: đã xác thực pháp lý, đang chờ xác thực, bị hạn chế quyền. */
const STATUS_TONE: Readonly<Record<string, PinTone>> = {
  published: "ok",
  deposited: "ok",
  completed: "ok",
  pending_verification: "w",
  restricted: "e",
  delisted: "m",
  expired: "m",
};

/**
 * Màu ghim theo MapCluster (QT-M5): ghim một thửa theo `status`; cụm nhiều thửa có thửa bị hạn chế quyền thì tô
 * cảnh báo đỏ, còn lại theo trạng thái nhiều thửa nhất trong `status_counts`.
 */
export function pinTone(status: string | null | undefined, counts: Readonly<Record<string, number>> | null | undefined): PinTone {
  if (status) return STATUS_TONE[status] ?? "m";
  const entries = Object.entries(counts ?? {}).filter(([, n]) => n > 0);
  if (entries.length === 0) return "m";
  if (entries.some(([s]) => STATUS_TONE[s] === "e")) return "e";
  const [top] = [...entries].sort((a, b) => b[1] - a[1]);
  return (top && STATUS_TONE[top[0]]) ?? "m";
}

/** Khung nhìn quanh kết quả geocode: dùng bbox máy chủ trả; thiếu thì lấy quanh điểm theo mức thu phóng. */
export function boundsAround(point: { lon: number; lat: number }, zoom: number, bbox?: string | null): Bounds {
  const parts = (bbox ?? "").split(",").map(Number);
  if (parts.length === 4 && parts.every((n) => Number.isFinite(n))) {
    const [west, south, east, north] = parts as [number, number, number, number];
    return { west, south, east, north };
  }
  const half = 180 / 2 ** Math.max(zoom, 1);
  return { west: point.lon - half, south: point.lat - half / 2, east: point.lon + half, north: point.lat + half / 2 };
}

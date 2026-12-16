// Phép chiếu khung nhìn bản đồ đơn giản (kinh độ, vĩ độ → toạ độ khung vẽ) và thu phóng. Hàm thuần, có kiểm thử.
// Chỉ đặt ghim theo toạ độ máy chủ trả; không suy diễn pháp lý hay quy hoạch từ hình ảnh (8.6 F9).

export interface Bbox {
  w: number;
  s: number;
  e: number;
  n: number;
}

export interface MapView {
  center: [number, number];
  zoom: number;
}

/** Khung nhìn trung tính khi bản triển khai chưa cấu hình: toàn lãnh thổ đất liền Việt Nam (cùng giá trị với web). */
export const NEUTRAL_MAP_VIEW: MapView = { center: [106.0, 16.0], zoom: 5 };
export const NEUTRAL_BBOX: Bbox = { w: 102.1, s: 8.4, e: 109.5, n: 23.4 };

function numbers(raw: string | undefined, count: number): number[] | null {
  const parts = (raw ?? "").split(",").map((x) => Number(x.trim()));
  if (parts.length !== count || !parts.every((x) => Number.isFinite(x))) return null;
  return parts;
}

/** EXPO_PUBLIC_MAP_INITIAL_VIEW "kinh độ,vĩ độ,mức thu phóng"; sai dạng hoặc ngoài phạm vi thì khung trung tính (như web). */
export function parseMapView(raw: string | undefined): MapView {
  const n = numbers(raw, 3);
  if (!n) return NEUTRAL_MAP_VIEW;
  const [lon, lat, zoom] = n as [number, number, number];
  if (Math.abs(lon) > 180 || Math.abs(lat) > 90 || zoom < 0 || zoom > 22) return NEUTRAL_MAP_VIEW;
  return { center: [lon, lat], zoom };
}

/**
 * Khung nhìn ban đầu theo EXPO_PUBLIC_MAP_INITIAL_BOUNDS "tây,nam,đông,bắc". Chưa đặt (hoặc sai) mà có
 * EXPO_PUBLIC_MAP_INITIAL_VIEW thì suy khung quanh tâm theo mức thu phóng; không có cả hai thì khung trung tính.
 * Cùng cách đọc với web (parseMapBounds trong web/src/lib/locality.ts).
 * CẦN CHỐT: MOB-04 — thư viện nền bản đồ trên ứng dụng (MapLibre Native với tile của sàn); tới khi chốt chỉ vẽ ghim.
 */
export function parseMapBounds(raw: string | undefined, viewRaw: string | undefined): Bbox {
  const n = numbers(raw, 4);
  if (n) {
    const [w, s, e, nn] = n as [number, number, number, number];
    if (w < e && s < nn) return { w, s, e, n: nn };
  }
  if (!numbers(viewRaw, 3)) return NEUTRAL_BBOX;
  const v = parseMapView(viewRaw);
  const half = 180 / 2 ** Math.max(v.zoom, 1);
  return { w: v.center[0] - half, s: v.center[1] - half / 2, e: v.center[0] + half, n: v.center[1] + half / 2 };
}

export const DEFAULT_BBOX: Bbox = parseMapBounds(process.env.EXPO_PUBLIC_MAP_INITIAL_BOUNDS, process.env.EXPO_PUBLIC_MAP_INITIAL_VIEW);

export const MIN_SPAN_DEG = 0.02;
/** Thu nhỏ tối đa: 1,4 độ, hoặc rộng bằng khung ban đầu nếu khung đó rộng hơn (khung trung tính toàn quốc). */
export const MAX_SPAN_DEG = Math.max(1.4, DEFAULT_BBOX.e - DEFAULT_BBOX.w);

export function bboxParam(b: Bbox): string {
  const r = (x: number) => Math.round(x * 10000) / 10000;
  return `${r(b.w)},${r(b.s)},${r(b.e)},${r(b.n)}`;
}

/** Mức thu phóng kiểu web Mercator ước theo độ rộng khung nhìn (máy chủ trả cụm khi zoom < 12). */
export function zoomOf(b: Bbox): number {
  const span = Math.max(b.e - b.w, 1e-6);
  return Math.max(0, Math.min(20, Math.round(Math.log2(360 / span))));
}

/** Thu (factor < 1) hoặc phóng (factor > 1) quanh tâm khung nhìn, giữ trong giới hạn. */
export function zoomBbox(b: Bbox, factor: number): Bbox {
  const cx = (b.w + b.e) / 2;
  const cy = (b.s + b.n) / 2;
  const span = Math.min(MAX_SPAN_DEG, Math.max(MIN_SPAN_DEG, (b.e - b.w) * factor));
  const ratio = (b.n - b.s) / (b.e - b.w);
  const half = span / 2;
  return { w: cx - half, e: cx + half, s: cy - half * ratio, n: cy + half * ratio };
}

/** Dời tâm khung nhìn về một điểm (khi chọn ghim). */
export function centerOn(b: Bbox, lon: number, lat: number): Bbox {
  const hw = (b.e - b.w) / 2;
  const hh = (b.n - b.s) / 2;
  return { w: lon - hw, e: lon + hw, s: lat - hh, n: lat + hh };
}

/** Toạ độ điểm trong khung vẽ rộng width, cao height. Ngoài khung nhìn trả null. */
export function project(b: Bbox, lon: number, lat: number, width: number, height: number): { x: number; y: number } | null {
  if (lon < b.w || lon > b.e || lat < b.s || lat > b.n) return null;
  return { x: ((lon - b.w) / (b.e - b.w)) * width, y: ((b.n - lat) / (b.n - b.s)) * height };
}

/** Khung nhỏ quanh một ghim để lấy đúng tin của thửa đó qua GET /listings?bbox=. */
export function pinBbox(lon: number, lat: number, radiusDeg = 0.002): string {
  return bboxParam({ w: lon - radiusDeg, e: lon + radiusDeg, s: lat - radiusDeg, n: lat + radiusDeg });
}

/**
 * Chuỗi hiển thị riêng địa phương (task T4.27, M-22, docs/11 mục 11.6 F.5). Mọi tên địa phương, tên Văn phòng Đăng ký đất
 * đai, tổng đài, địa chỉ, mã tỉnh cũ và khung nhìn bản đồ lấy từ cấu hình lúc chạy (src/lib/runtimeConfig.ts), không viết
 * cứng. Giá trị chưa đặt thì hiển thị trung tính: bỏ phần tên địa phương, ẩn dòng tổng đài và địa chỉ, không tự suy tên.
 */
import { getRuntimeConfig, type RuntimeConfig } from "./runtimeConfig";

const SITE_BASE = "Sàn giao dịch đất đai";
const AGENCY_BASE = "Sở Nông nghiệp và Môi trường";
const AGENCY_SHORT_BASE = "Sở NN&MT";
const REGISTRY_OFFICE_BASE = "Văn phòng Đăng ký đất đai";

/** Nối tên địa phương vào sau cụm từ chung; chưa đặt tên địa phương thì giữ nguyên cụm từ chung. */
export function withLocality(base: string, cfg: RuntimeConfig = getRuntimeConfig()): string {
  return cfg.localityName ? `${base} ${cfg.localityName}` : base;
}

export interface LocalityText {
  /** Tên địa phương, rỗng khi chưa cấu hình. */
  locality: string;
  /** Tên địa phương viết hoa cho dòng phụ của thương hiệu ("TP. CẦN THƠ"); rỗng khi chưa cấu hình. */
  localityUpper: string;
  /** "Sàn giao dịch đất đai <địa phương>". */
  siteName: string;
  /** "Sở Nông nghiệp và Môi trường <địa phương>". */
  agencyName: string;
  /** "Sở NN&MT <địa phương>". */
  agencyShort: string;
  /** REGISTRY_OFFICE_NAME, hoặc "Văn phòng Đăng ký đất đai <địa phương>". */
  registryOffice: string;
  /** Tổng đài hỗ trợ; rỗng thì không hiển thị. */
  hotline: string;
  /** Địa chỉ cơ quan chủ quản; rỗng thì không hiển thị. */
  address: string;
}

export function localityText(cfg: RuntimeConfig = getRuntimeConfig()): LocalityText {
  return {
    locality: cfg.localityName,
    localityUpper: cfg.localityName.toLocaleUpperCase("vi-VN"),
    siteName: withLocality(SITE_BASE, cfg),
    agencyName: withLocality(AGENCY_BASE, cfg),
    agencyShort: withLocality(AGENCY_SHORT_BASE, cfg),
    registryOffice: cfg.registryOfficeName || withLocality(REGISTRY_OFFICE_BASE, cfg),
    hotline: cfg.supportHotline,
    address: cfg.supportAddress,
  };
}

export interface LegacyProvince {
  code: string;
  name: string;
}

/**
 * Đọc LEGACY_PROVINCES dạng "mã:tên,mã:tên" (ví dụ "92:TP Cần Thơ,93:Tỉnh Hậu Giang"). Mục chỉ có mã thì tên là
 * "Mã <mã>" (không tự suy tên); mục rỗng hoặc trùng mã bị bỏ.
 */
export function parseLegacyProvinces(raw: string): LegacyProvince[] {
  const out: LegacyProvince[] = [];
  for (const part of raw.split(",")) {
    const [codeRaw = "", ...rest] = part.split(":");
    const code = codeRaw.trim();
    if (!code || out.some((p) => p.code === code)) continue;
    const name = rest.join(":").trim();
    out.push({ code, name: name || `Mã ${code}` });
  }
  return out;
}

export function legacyProvinces(cfg: RuntimeConfig = getRuntimeConfig()): LegacyProvince[] {
  return parseLegacyProvinces(cfg.legacyProvinces);
}

export interface MapView {
  center: [number, number];
  zoom: number;
}

export interface MapBounds {
  west: number;
  south: number;
  east: number;
  north: number;
}

/** Khung nhìn trung tính khi bản triển khai chưa cấu hình: toàn lãnh thổ đất liền Việt Nam. */
export const NEUTRAL_MAP_VIEW: MapView = { center: [106.0, 16.0], zoom: 5 };
export const NEUTRAL_MAP_BOUNDS: MapBounds = { west: 102.1, south: 8.4, east: 109.5, north: 23.4 };

function numbers(raw: string, count: number): number[] | null {
  const parts = raw.split(",").map((s) => Number(s.trim()));
  if (parts.length !== count || !parts.every((n) => Number.isFinite(n))) return null;
  return parts;
}

/** MAP_INITIAL_VIEW "kinh độ,vĩ độ,mức thu phóng"; sai dạng hoặc ngoài phạm vi thì dùng khung trung tính. */
export function parseMapView(raw: string): MapView {
  const n = numbers(raw, 3);
  if (!n) return NEUTRAL_MAP_VIEW;
  const [lon, lat, zoom] = n as [number, number, number];
  if (Math.abs(lon) > 180 || Math.abs(lat) > 90 || zoom < 0 || zoom > 22) return NEUTRAL_MAP_VIEW;
  return { center: [lon, lat], zoom };
}

/**
 * MAP_INITIAL_BOUNDS "tây,nam,đông,bắc". Chưa đặt mà có MAP_INITIAL_VIEW thì suy khung quanh tâm theo mức thu phóng;
 * không có cả hai thì khung trung tính.
 */
export function parseMapBounds(raw: string, viewRaw: string): MapBounds {
  const n = numbers(raw, 4);
  if (n) {
    const [west, south, east, north] = n as [number, number, number, number];
    if (west < east && south < north) return { west, south, east, north };
  }
  if (!numbers(viewRaw, 3)) return NEUTRAL_MAP_BOUNDS;
  const v = parseMapView(viewRaw);
  const half = 180 / 2 ** Math.max(v.zoom, 1);
  return { west: v.center[0] - half, south: v.center[1] - half / 2, east: v.center[0] + half, north: v.center[1] + half / 2 };
}

export function mapInitialView(cfg: RuntimeConfig = getRuntimeConfig()): MapView {
  return parseMapView(cfg.mapInitialView);
}

export function mapInitialBounds(cfg: RuntimeConfig = getRuntimeConfig()): MapBounds {
  return parseMapBounds(cfg.mapInitialBounds, cfg.mapInitialView);
}

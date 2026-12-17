// Giá trị riêng của bản triển khai (docs/10 mục 10.8, NB-04): tên địa phương, cơ quan, tổng đài, địa chỉ, mã tỉnh cũ,
// lược đồ ứng dụng. Không viết cứng trong mã; đặt qua biến EXPO_PUBLIC_* lúc đóng gói (xem mobile/env/*.env và README).
// Tên khoá và định dạng trùng web (web/src/lib/runtimeConfig.ts, web/src/lib/locality.ts — T4.27), thêm tiền tố EXPO_PUBLIC_:
// LOCALITY_NAME, REGISTRY_OFFICE_NAME, SUPPORT_HOTLINE, SUPPORT_ADDRESS, LEGACY_PROVINCES ("mã:tên,mã:tên"),
// MAP_INITIAL_VIEW, MAP_INITIAL_BOUNDS (đọc ở src/features/map/mapView.ts). APP_SCHEME, APP_SLUG, APP_BUNDLE_ID chỉ có ở mobile.
// Truy cập nguyên văn process.env.EXPO_PUBLIC_* để Expo nhúng giá trị lúc build. Giá trị chưa đặt thì hiển thị trung tính
// như web: bỏ phần tên địa phương, ẩn tổng đài và địa chỉ, không tự suy tên.

/**
 * Lược đồ mặc định khi chưa đặt EXPO_PUBLIC_APP_SCHEME: tên trung tính, không mang tên địa phương (docs/10 mục 10.8.5).
 * Chỉ dùng cho chạy thử và kiểm thử; mỗi bản triển khai đặt lược đồ riêng trong env/<bản>.env.
 * CẦN CHỐT: CC-228 (lược đồ riêng hay App Link/Universal Link, docs/04 QT-VR7).
 */
export const DEFAULT_APP_SCHEME = "sangdd";

/** Tên chung của cơ quan chủ quản theo mô hình sau sắp xếp; tên đầy đủ ghép thêm tên địa phương. */
const OPERATOR_BASE = "Sở Nông nghiệp và Môi trường";
const REGISTRY_BASE = "Văn phòng Đăng ký đất đai";
const PLATFORM_BASE = "Sàn giao dịch đất đai";

const SCHEME_RE = /^[a-z][a-z0-9+.-]*$/;

function clean(value: string | undefined): string | null {
  const v = value?.trim();
  return v ? v : null;
}

/** Lược đồ hợp lệ theo RFC 3986 (chữ thường); sai thì dùng mặc định thay vì sinh liên kết hỏng. */
export function parseScheme(value: string | undefined): string {
  const v = clean(value)?.toLowerCase();
  return v && SCHEME_RE.test(v) ? v : DEFAULT_APP_SCHEME;
}

export interface LegacyProvince {
  code: string;
  name: string;
}

/**
 * Đọc LEGACY_PROVINCES dạng "mã:tên,mã:tên" (ví dụ "M1:Tỉnh Mẫu Một,M2:Tỉnh Mẫu Hai"), cùng cách đọc với web
 * (parseLegacyProvinces). Mục chỉ có mã thì tên là "Mã <mã>" (không tự suy tên); mục rỗng hoặc trùng mã bị bỏ.
 */
export function parseLegacyProvinces(value: string | undefined): readonly LegacyProvince[] {
  const out: LegacyProvince[] = [];
  for (const part of (value ?? "").split(",")) {
    const [codeRaw = "", ...rest] = part.split(":");
    const code = codeRaw.trim();
    if (!code || out.some((p) => p.code === code)) continue;
    const name = rest.join(":").trim();
    out.push(Object.freeze({ code, name: name || `Mã ${code}` }));
  }
  return Object.freeze(out);
}

/** Liên kết gọi điện từ chuỗi tổng đài hiển thị (vd "1900 0000 (nhánh 1)" → "tel:19000000"). Không có số thì null. */
export function telHref(hotline: string | null): string | null {
  const m = hotline ? /^\s*(\+?[0-9][0-9 .]*)/.exec(hotline) : null;
  const digits = m?.[1]?.replace(/[ .]/g, "");
  return digits ? `tel:${digits}` : null;
}

export interface LocalityConfig {
  localityName: string | null;
  registryOfficeName: string | null;
  supportHotline: string | null;
  supportAddress: string | null;
  legacyProvinces: readonly LegacyProvince[];
  appScheme: string;
}

export function readLocality(env: Record<string, string | undefined>): LocalityConfig {
  return Object.freeze({
    localityName: clean(env.LOCALITY_NAME),
    registryOfficeName: clean(env.REGISTRY_OFFICE_NAME),
    supportHotline: clean(env.SUPPORT_HOTLINE),
    supportAddress: clean(env.SUPPORT_ADDRESS),
    legacyProvinces: parseLegacyProvinces(env.LEGACY_PROVINCES),
    appScheme: parseScheme(env.APP_SCHEME),
  });
}

export const LOCALITY: LocalityConfig = readLocality({
  LOCALITY_NAME: process.env.EXPO_PUBLIC_LOCALITY_NAME,
  REGISTRY_OFFICE_NAME: process.env.EXPO_PUBLIC_REGISTRY_OFFICE_NAME,
  SUPPORT_HOTLINE: process.env.EXPO_PUBLIC_SUPPORT_HOTLINE,
  SUPPORT_ADDRESS: process.env.EXPO_PUBLIC_SUPPORT_ADDRESS,
  LEGACY_PROVINCES: process.env.EXPO_PUBLIC_LEGACY_PROVINCES,
  APP_SCHEME: process.env.EXPO_PUBLIC_APP_SCHEME,
});

function withLocality(base: string, cfg: LocalityConfig): string {
  return cfg.localityName ? `${base} ${cfg.localityName}` : base;
}

/** "Sàn giao dịch đất đai <địa phương>"; chưa đặt địa phương thì chỉ tên chung. */
export function platformName(cfg: LocalityConfig = LOCALITY): string {
  return withLocality(PLATFORM_BASE, cfg);
}

/** "Sở Nông nghiệp và Môi trường <địa phương>". */
export function operatorName(cfg: LocalityConfig = LOCALITY): string {
  return withLocality(OPERATOR_BASE, cfg);
}

/** REGISTRY_OFFICE_NAME; chưa đặt thì "Văn phòng Đăng ký đất đai" kèm tên địa phương (nếu có), như web. */
export function registryOfficeName(cfg: LocalityConfig = LOCALITY): string {
  return cfg.registryOfficeName ?? withLocality(REGISTRY_BASE, cfg);
}

/** Dòng liên hệ ở chân trang: địa chỉ và tổng đài, phần nào chưa đặt thì bỏ; cả hai chưa đặt thì null. */
export function contactLine(cfg: LocalityConfig = LOCALITY): string | null {
  const parts = [cfg.supportAddress, cfg.supportHotline ? `Tổng đài ${cfg.supportHotline}` : null].filter(Boolean);
  return parts.length > 0 ? parts.join(" · ") : null;
}

// Giá trị riêng của bản triển khai (docs/10 mục 10.8, NB-04): tên địa phương, cơ quan, tổng đài, địa chỉ, mã tỉnh cũ,
// lược đồ ứng dụng. Không viết cứng trong mã; đặt qua biến EXPO_PUBLIC_* lúc đóng gói (xem mobile/env/*.env và README).
// Tên khoá tương ứng web: LOCALITY_NAME, REGISTRY_OFFICE_NAME, SUPPORT_HOTLINE, SUPPORT_ADDRESS, LEGACY_PROVINCE_CODES, APP_SCHEME.
// Truy cập nguyên văn process.env.EXPO_PUBLIC_* để Expo nhúng giá trị lúc build. Giá trị chưa đặt thì hiển thị trung tính.

/** Lược đồ mặc định khi chưa đặt EXPO_PUBLIC_APP_SCHEME. CẦN CHỐT: CC-228 (đề xuất đang áp của docs/04 QT-VR7). */
export const DEFAULT_APP_SCHEME = "sangddcantho";

/** Tên chung của cơ quan chủ quản theo mô hình sau sắp xếp; tên đầy đủ ghép thêm tên địa phương. */
const OPERATOR_BASE = "Sở Nông nghiệp và Môi trường";
const REGISTRY_BASE = "Văn phòng Đăng ký đất đai";
const PLATFORM_BASE = "Sàn giao dịch đất đai";

const SCHEME_RE = /^[a-z][a-z0-9+.-]*$/;
const LEGACY_CODE_RE = /^[A-Za-z0-9-]{1,16}$/;

function clean(value: string | undefined): string | null {
  const v = value?.trim();
  return v ? v : null;
}

/** Lược đồ hợp lệ theo RFC 3986 (chữ thường); sai thì dùng mặc định thay vì sinh liên kết hỏng. */
export function parseScheme(value: string | undefined): string {
  const v = clean(value)?.toLowerCase();
  return v && SCHEME_RE.test(v) ? v : DEFAULT_APP_SCHEME;
}

/** Danh sách mã tỉnh cũ, phân tách bằng dấu phẩy; bỏ phần tử rỗng, trùng hoặc sai mẫu. */
export function parseLegacyCodes(value: string | undefined): readonly string[] {
  const parts = (value ?? "").split(",").map((p) => p.trim()).filter((p) => LEGACY_CODE_RE.test(p));
  return Object.freeze([...new Set(parts)]);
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
  legacyProvinceCodes: readonly string[];
  appScheme: string;
}

export function readLocality(env: Record<string, string | undefined>): LocalityConfig {
  return Object.freeze({
    localityName: clean(env.LOCALITY_NAME),
    registryOfficeName: clean(env.REGISTRY_OFFICE_NAME),
    supportHotline: clean(env.SUPPORT_HOTLINE),
    supportAddress: clean(env.SUPPORT_ADDRESS),
    legacyProvinceCodes: parseLegacyCodes(env.LEGACY_PROVINCE_CODES),
    appScheme: parseScheme(env.APP_SCHEME),
  });
}

export const LOCALITY: LocalityConfig = readLocality({
  LOCALITY_NAME: process.env.EXPO_PUBLIC_LOCALITY_NAME,
  REGISTRY_OFFICE_NAME: process.env.EXPO_PUBLIC_REGISTRY_OFFICE_NAME,
  SUPPORT_HOTLINE: process.env.EXPO_PUBLIC_SUPPORT_HOTLINE,
  SUPPORT_ADDRESS: process.env.EXPO_PUBLIC_SUPPORT_ADDRESS,
  LEGACY_PROVINCE_CODES: process.env.EXPO_PUBLIC_LEGACY_PROVINCE_CODES,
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

/** Tên Văn phòng Đăng ký đất đai của bản triển khai; chưa đặt thì tên chung. */
export function registryOfficeName(cfg: LocalityConfig = LOCALITY): string {
  return cfg.registryOfficeName ?? REGISTRY_BASE;
}

/** Dòng liên hệ ở chân trang: địa chỉ và tổng đài, phần nào chưa đặt thì bỏ; cả hai chưa đặt thì null. */
export function contactLine(cfg: LocalityConfig = LOCALITY): string | null {
  const parts = [cfg.supportAddress, cfg.supportHotline ? `Tổng đài ${cfg.supportHotline}` : null].filter(Boolean);
  return parts.length > 0 ? parts.join(" · ") : null;
}

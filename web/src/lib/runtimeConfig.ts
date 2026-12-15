/**
 * Cấu hình công khai của bản triển khai, đọc lúc chạy (task T4.20, docs/02 mục 6.4, M-22): một ảnh web dùng cho mọi
 * bản triển khai, giá trị phụ thuộc tên miền không nhúng lúc build.
 *
 * Cách làm: layout gốc (server component, dựng động mỗi request) gọi readRuntimeConfig(process.env) rồi truyền xuống
 * RuntimeConfigProvider (client component); provider ghi vào kho trong mô-đun này trước khi dựng cây con. Mã phía
 * trình duyệt đọc bằng getRuntimeConfig(). Phía máy chủ, getRuntimeConfig() đọc process.env lúc gọi.
 *
 * Tên biến KHÔNG có tiền tố NEXT_PUBLIC_: Next.js thay nguyên văn process.env.NEXT_PUBLIC_* bằng giá trị lúc build, kể
 * cả trong mã máy chủ, nên tiền tố đó làm mất tính đọc lúc chạy. Chỉ đặt ở đây giá trị công khai (URL, client id công
 * khai); không bao giờ đưa bí mật vào danh sách này vì toàn bộ được gửi xuống trình duyệt.
 */
export interface RuntimeConfig {
  /** Mẫu URL gốc tile vector (pg_tileserv qua gateway công khai); rỗng thì dùng tile giả lập rỗng. */
  tileUrl: string;
  /** URL tuyệt đối cổng quản trị cho liên kết ở /dang-nhap của citizen-web; rỗng thì ẩn liên kết. */
  adminPortalUrl: string;
  /** Issuer realm cán bộ (Keycloak sau gateway quản trị); rỗng thì báo chưa cấu hình. CẦN CHỐT: T2.1. */
  officerOidcIssuer: string;
  /** Client công khai realm cán bộ; rỗng thì dùng mặc định officer-portal. */
  officerOidcClientId: string;
  /** URL style lớp nền bản đồ; rỗng thì nền xám trơn, không gọi dịch vụ bản đồ ngoài. */
  mapStyleUrl: string;
}

/** Tên biến môi trường lúc chạy của từng khoá. */
export const RUNTIME_ENV_NAMES: Readonly<Record<keyof RuntimeConfig, string>> = {
  tileUrl: "TILE_URL",
  adminPortalUrl: "ADMIN_PORTAL_URL",
  officerOidcIssuer: "OFFICER_OIDC_ISSUER",
  officerOidcClientId: "OFFICER_OIDC_CLIENT_ID",
  mapStyleUrl: "MAP_STYLE_URL",
};

type Env = Readonly<Record<string, string | undefined>>;

/** Dựng cấu hình từ một bộ biến môi trường; chỉ lấy đúng các khoá công khai đã khai, cắt khoảng trắng. */
export function readRuntimeConfig(env: Env): RuntimeConfig {
  const pick = (key: keyof RuntimeConfig): string => (env[RUNTIME_ENV_NAMES[key]] ?? "").trim();
  return {
    tileUrl: pick("tileUrl"),
    adminPortalUrl: pick("adminPortalUrl"),
    officerOidcIssuer: pick("officerOidcIssuer"),
    officerOidcClientId: pick("officerOidcClientId"),
    mapStyleUrl: pick("mapStyleUrl"),
  };
}

let current: RuntimeConfig | null = null;

/** Do RuntimeConfigProvider gọi với giá trị máy chủ đọc lúc request. */
export function setRuntimeConfig(config: RuntimeConfig): void {
  current = config;
}

/** Chỉ dùng trong kiểm thử: bỏ giá trị đã ghi để quay về đọc process.env. */
export function resetRuntimeConfig(): void {
  current = null;
}

/** Giá trị provider đã ghi; chưa có (máy chủ, kiểm thử) thì đọc process.env lúc gọi. */
export function getRuntimeConfig(): RuntimeConfig {
  if (current) return current;
  const env: Env = typeof process !== "undefined" && process.env ? process.env : {};
  return readRuntimeConfig(env);
}

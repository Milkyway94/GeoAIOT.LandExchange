// Cấu hình môi trường của ứng dụng. Giá trị đọc từ biến EXPO_PUBLIC_* lúc đóng gói.
// Truy cập nguyên văn process.env.EXPO_PUBLIC_* để Expo nhúng giá trị lúc build.

/**
 * Đường dẫn gốc API qua API Gateway (APISIX, cổng 9080 ở máy phát triển — infra/gateway/apisix/config.yaml).
 * CẦN CHỐT: MOB-03 — địa chỉ gateway công khai cho ứng dụng di động ở môi trường thật.
 */
export const API_BASE_URL: string = process.env.EXPO_PUBLIC_API_BASE_URL ?? "http://localhost:9080/api/v1";

/** Bật giả lập API (dữ liệu giả lập, không gọi máy chủ). Dùng khi chạy thử và chụp ảnh màn hình. */
export function isApiMocking(): boolean {
  return process.env.EXPO_PUBLIC_API_MOCKING === "enabled";
}

/**
 * Địa chỉ cổng công dân bản web: bước ký số và nộp hồ sơ, khai báo lần đầu làm trên cổng web.
 * CẦN CHỐT: MOB-02 — ký số trên ứng dụng di động; tới khi chốt, ứng dụng chuyển sang cổng web cùng route.
 */
export const WEB_PORTAL_URL: string = process.env.EXPO_PUBLIC_WEB_PORTAL_URL ?? "http://localhost:3000";

/**
 * redirect_uri gửi cho GET /auth/vneid/authorize-url. Cổng web dùng `<origin>/dang-nhap/xu-ly`; ứng dụng di động cần
 * một giá trị riêng được khai trong CitizenLogin:AllowedRedirectUris và client Keycloak realm công dân.
 * CẦN CHỐT: MOB-01 — redirect_uri của ứng dụng di động (lược đồ riêng hay App Link/Universal Link).
 */
export const MOBILE_REDIRECT_URI: string = process.env.EXPO_PUBLIC_VNEID_REDIRECT_URI ?? "sangddcantho://dang-nhap/xu-ly";

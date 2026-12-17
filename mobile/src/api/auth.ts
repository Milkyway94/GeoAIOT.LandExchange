// Gắn token truy cập vào lời gọi API (docs/04 mục 2.3: Authorization: Bearer).
// Token chỉ giữ trong bộ nhớ của tiến trình ứng dụng: không ghi xuống thiết bị (không AsyncStorage, không SecureStore),
// nên đóng ứng dụng là phải đăng nhập lại qua VNeID. Số định danh không bao giờ lưu trên máy (docs/07 mục 6.2 ý 5).
import type { Middleware } from "openapi-fetch";

let accessToken: string | null = null;

export function setAccessToken(token: string | null): void {
  accessToken = token;
}

export function getAccessToken(): string | null {
  return accessToken;
}

export const authMiddleware: Middleware = {
  onRequest({ request }) {
    if (accessToken && !request.headers.has("Authorization")) {
      request.headers.set("Authorization", `Bearer ${accessToken}`);
    }
    return request;
  },
};

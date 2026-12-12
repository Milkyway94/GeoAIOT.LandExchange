// Gắn token truy cập vào lời gọi API (docs/04 mục 2.3: Authorization: Bearer). Token chỉ giữ trong bộ nhớ của
// trang; nguồn là cookie httpOnly do route /dang-nhap/phien đặt và đọc lại (T2.8). Không ghi localStorage.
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

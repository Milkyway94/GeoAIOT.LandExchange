// Đăng nhập công dân chỉ bằng VNeID qua realm công dân của Keycloak (CLAUDE.md ràng buộc 4, D-08).
// Không có form mật khẩu, không đăng ký, không OTP, không chữ ký số hay Cổng DVCQG làm đường đăng nhập.
import * as WebBrowser from "expo-web-browser";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/identity-service";
import { isApiMocking, MOBILE_REDIRECT_URI } from "@/lib/env";

export type TokenPair = components["schemas"]["TokenPair"];

export class LoginCancelled extends Error {
  constructor() {
    super("Bạn đã đóng trang VNeID trước khi đăng nhập xong.");
    this.name = "LoginCancelled";
  }
}

export class LoginStateMismatch extends Error {
  constructor() {
    super("Phiên đăng nhập không khớp. Vui lòng đăng nhập lại.");
    this.name = "LoginStateMismatch";
  }
}

/** Đọc code và state từ địa chỉ quay về; thiếu một trong hai thì null. */
export function parseCallback(url: string): { code: string; state: string } | null {
  const q = url.indexOf("?");
  if (q < 0) return null;
  const params = new URLSearchParams(url.slice(q + 1).split("#")[0]);
  const code = params.get("code");
  const state = params.get("state");
  return code && state ? { code, state } : null;
}

/**
 * Luồng: GET /auth/vneid/authorize-url → mở trang uỷ quyền trong phiên trình duyệt hệ thống → nhận code, state ở
 * redirect_uri của ứng dụng → đối chiếu state → POST /auth/vneid/callback. Ở chế độ giả lập không mở trình duyệt:
 * máy chủ giả lập đóng vai Keycloak và VNeID (infra/mocks), mã uỷ quyền là "gia-lap".
 */
export async function loginWithVneid(): Promise<TokenPair> {
  const auth = await unwrap(
    api.identity.GET("/auth/vneid/authorize-url", { params: { query: { redirect_uri: MOBILE_REDIRECT_URI } } }),
  );
  const url = auth.data?.authorize_url;
  const state = auth.data?.state;
  if (!url || !state) throw new Error("Thiếu địa chỉ uỷ quyền");

  let returned: { code: string; state: string } | null;
  if (isApiMocking()) {
    returned = { code: "gia-lap", state };
  } else {
    const result = await WebBrowser.openAuthSessionAsync(url, MOBILE_REDIRECT_URI);
    if (result.type !== "success") throw new LoginCancelled();
    returned = parseCallback(result.url);
  }
  if (!returned || returned.state !== state) throw new LoginStateMismatch();

  const body = await unwrap(api.identity.POST("/auth/vneid/callback", { body: { code: returned.code, state: returned.state } }));
  if (!body.data) throw new Error("Thiếu token");
  return body.data;
}

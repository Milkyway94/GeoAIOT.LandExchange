// Phiên cán bộ phía trình duyệt: giữ token trong bộ nhớ và sessionStorage của thẻ (đóng thẻ là mất),
// gắn Bearer vào lời gọi /admin/** qua middleware của openapi-fetch. Không lưu vào localStorage.
import type { Middleware } from "openapi-fetch";
import { api } from "@/api/client";
import {
  buildAuthorizeUrl,
  buildLogoutUrl,
  officerOidcConfig,
  pkceChallenge,
  randomString,
  refreshTokens,
  safeAdminReturn,
  type PendingLogin,
  type TokenSet,
} from "./oidc";

const TOKEN_KEY = "san_officer_tokens";
const PENDING_KEY = "san_officer_pending_login";
/** Làm mới trước khi hết hạn để lời gọi không rơi vào 401 giữa chừng. */
const REFRESH_MARGIN_MS = 30_000;

let tokens: TokenSet | null = null;

function storage(): Storage | null {
  return typeof window === "undefined" ? null : window.sessionStorage;
}

export function loadTokens(): TokenSet | null {
  if (tokens) return tokens;
  const raw = storage()?.getItem(TOKEN_KEY);
  if (!raw) return null;
  try {
    tokens = JSON.parse(raw) as TokenSet;
  } catch {
    tokens = null;
  }
  return tokens;
}

export function saveTokens(next: TokenSet): void {
  tokens = next;
  storage()?.setItem(TOKEN_KEY, JSON.stringify(next));
}

export function clearTokens(): void {
  tokens = null;
  storage()?.removeItem(TOKEN_KEY);
}

export function savePending(p: PendingLogin): void {
  storage()?.setItem(PENDING_KEY, JSON.stringify(p));
}

export function takePending(): PendingLogin | null {
  const s = storage();
  const raw = s?.getItem(PENDING_KEY);
  s?.removeItem(PENDING_KEY);
  if (!raw) return null;
  try {
    return JSON.parse(raw) as PendingLogin;
  } catch {
    return null;
  }
}

/** Bắt đầu đăng nhập: sinh verifier, state, lưu tạm rồi chuyển sang trang đăng nhập của Keycloak. */
export async function startOfficerLogin(returnTo: string): Promise<void> {
  const cfg = officerOidcConfig(window.location.origin);
  if (!cfg) throw new Error("Chưa cấu hình địa chỉ đăng nhập realm cán bộ.");
  const verifier = randomString(48);
  const state = randomString(16);
  savePending({ state, verifier, returnTo: safeAdminReturn(returnTo) });
  window.location.assign(buildAuthorizeUrl(cfg, state, await pkceChallenge(verifier)));
}

/**
 * Thu hồi phiên hiện tại ở sàn (và ở Keycloak, phía identity-service) trước khi rời trang.
 * Hợp đồng chưa có đường đăng xuất riêng cho cán bộ nên dùng hai đường của phiên chính mình:
 * GET /admin/me/sessions (lấy sid có is_current) rồi POST /admin/me/sessions/{sid}/revoke.
 * CẦN CHỐT: T2.13i-logout — nếu hợp đồng thêm POST đăng xuất cán bộ thì đổi sang đường đó.
 */
export async function revokeCurrentOfficerSession(): Promise<void> {
  const list = await api.identity.GET("/admin/me/sessions");
  const current = list.data?.data?.find((s) => s.is_current === true);
  if (!current?.sid) return;
  await api.identity.POST("/admin/me/sessions/{sid}/revoke", { params: { path: { sid: current.sid } } });
}

/**
 * Đăng xuất cán bộ (docs/04 QT-VR5): thu hồi phiên phía API (lỗi vẫn đăng xuất tiếp), xoá token
 * và lượt đăng nhập dở trong sessionStorage, rồi chuyển tới end-session của Keycloak với
 * id_token_hint và post_logout_redirect_uri = <origin>/admin. Keycloak trả về /admin không kèm
 * code nên khung hiển thị "Cần đăng nhập", không tự đăng nhập lại.
 * Chưa cấu hình issuer (ví dụ chạy MSW) thì chỉ quay về /admin.
 * Trả về địa chỉ đã chuyển tới.
 */
export async function logoutOfficer(navigate: (url: string) => void = (url) => window.location.assign(url)): Promise<string> {
  const idToken = loadTokens()?.idToken ?? null;
  try {
    await revokeCurrentOfficerSession();
  } catch {
    // Không thu hồi được ở sàn (mạng, 401, 403): vẫn xoá phiên phía trình duyệt và đóng phiên Keycloak.
  }
  clearTokens();
  storage()?.removeItem(PENDING_KEY);
  const cfg = officerOidcConfig(window.location.origin);
  const target = cfg ? buildLogoutUrl(cfg, idToken) : "/admin";
  navigate(target);
  return target;
}

async function currentAccessToken(): Promise<string | null> {
  const t = loadTokens();
  if (!t) return null;
  if (t.expiresAt - Date.now() > REFRESH_MARGIN_MS) return t.accessToken;
  const cfg = officerOidcConfig(window.location.origin);
  if (!cfg || !t.refreshToken) return t.accessToken;
  try {
    const next = await refreshTokens(cfg, t.refreshToken, (u, i) => globalThis.fetch(u, i));
    saveTokens(next);
    return next.accessToken;
  } catch {
    // Làm mới thất bại: bỏ token, API trả 401 và khung hiển thị yêu cầu đăng nhập lại.
    clearTokens();
    return null;
  }
}

/** Chỉ gắn token cán bộ vào vùng /admin/** — vùng công dân và công khai không mang token này. */
export function isOfficerPath(url: string): boolean {
  try {
    return new URL(url).pathname.includes("/admin/");
  } catch {
    return false;
  }
}

const officerBearer: Middleware = {
  async onRequest({ request }) {
    if (!isOfficerPath(request.url)) return undefined;
    const token = await currentAccessToken();
    if (!token) return undefined;
    request.headers.set("Authorization", `Bearer ${token}`);
    return request;
  },
};

let installed = false;

export function installOfficerAuth(): void {
  if (installed) return;
  installed = true;
  for (const client of Object.values(api)) client.use(officerBearer);
}

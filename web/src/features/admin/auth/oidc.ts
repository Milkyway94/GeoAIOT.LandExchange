// Đăng nhập cán bộ qua Keycloak realm cán bộ: Authorization Code + PKCE S256, client công khai
// officer-portal (infra/keycloak/realms/officers-realm.json, docs/04 mục 2.2, D-08).
// admin-web đổi code lấy token trực tiếp; sàn không có đường dẫn nào nhận mật khẩu cán bộ (QT-A2).
import { getRuntimeConfig } from "@/lib/runtimeConfig";

export interface OidcConfig {
  /** Ví dụ http://localhost:8180/realms/officers */
  issuer: string;
  clientId: string;
  redirectUri: string;
}

export interface TokenSet {
  accessToken: string;
  refreshToken: string | null;
  idToken: string | null;
  /** Mốc hết hạn access token, mili giây epoch. */
  expiresAt: number;
}

export interface PendingLogin {
  state: string;
  verifier: string;
  returnTo: string;
}

const DEFAULT_CLIENT_ID = "officer-portal";

/**
 * Cấu hình đọc từ biến môi trường của bản triển khai lúc chạy (OFFICER_OIDC_ISSUER, OFFICER_OIDC_CLIENT_ID; T4.20).
 * CẦN CHỐT: T2.1 — địa chỉ issuer realm cán bộ sau gateway cụm quản trị (D-08); không có thì
 * giao diện nói rõ chưa cấu hình, không tự đoán địa chỉ.
 */
export function officerOidcConfig(origin: string): OidcConfig | null {
  const runtime = getRuntimeConfig();
  const issuer = runtime.officerOidcIssuer.replace(/\/+$/, "");
  if (!issuer) return null;
  return {
    issuer,
    clientId: runtime.officerOidcClientId || DEFAULT_CLIENT_ID,
    redirectUri: `${origin}/admin`,
  };
}

export function base64UrlEncode(bytes: Uint8Array): string {
  let bin = "";
  bytes.forEach((b) => {
    bin += String.fromCharCode(b);
  });
  return btoa(bin).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

/** Chuỗi ngẫu nhiên an toàn, mã hoá base64url (RFC 7636: verifier 43–128 ký tự). */
export function randomString(byteLength = 32): string {
  const bytes = new Uint8Array(byteLength);
  crypto.getRandomValues(bytes);
  return base64UrlEncode(bytes);
}

export async function pkceChallenge(verifier: string): Promise<string> {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(verifier));
  return base64UrlEncode(new Uint8Array(digest));
}

export function buildAuthorizeUrl(cfg: OidcConfig, state: string, challenge: string): string {
  const url = new URL(`${cfg.issuer}/protocol/openid-connect/auth`);
  url.searchParams.set("client_id", cfg.clientId);
  url.searchParams.set("response_type", "code");
  url.searchParams.set("scope", "openid");
  url.searchParams.set("redirect_uri", cfg.redirectUri);
  url.searchParams.set("state", state);
  url.searchParams.set("code_challenge", challenge);
  url.searchParams.set("code_challenge_method", "S256");
  return url.toString();
}

export type CallbackParams = { kind: "code"; code: string; state: string } | { kind: "error"; error: string } | null;

/** Đọc tham số Keycloak gắn vào redirect_uri. Không có thì null (trang mở bình thường). */
export function parseCallback(search: string): CallbackParams {
  const p = new URLSearchParams(search);
  const error = p.get("error");
  if (error) return { kind: "error", error };
  const code = p.get("code");
  const state = p.get("state");
  if (code && state) return { kind: "code", code, state };
  return null;
}

interface TokenResponse {
  access_token?: unknown;
  refresh_token?: unknown;
  id_token?: unknown;
  expires_in?: unknown;
}

function toTokenSet(body: TokenResponse, now: number): TokenSet {
  if (typeof body.access_token !== "string" || body.access_token === "") {
    throw new Error("Phản hồi cấp token thiếu access_token");
  }
  const expiresIn = typeof body.expires_in === "number" ? body.expires_in : 0;
  return {
    accessToken: body.access_token,
    refreshToken: typeof body.refresh_token === "string" ? body.refresh_token : null,
    idToken: typeof body.id_token === "string" ? body.id_token : null,
    expiresAt: now + expiresIn * 1000,
  };
}

type FetchFn = (input: string, init: RequestInit) => Promise<Response>;

async function postToken(cfg: OidcConfig, form: URLSearchParams, fetchFn: FetchFn): Promise<TokenSet> {
  const res = await fetchFn(`${cfg.issuer}/protocol/openid-connect/token`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: form.toString(),
  });
  if (!res.ok) throw new Error(`Hệ thống xác thực từ chối cấp token (HTTP ${res.status})`);
  return toTokenSet((await res.json()) as TokenResponse, Date.now());
}

export function exchangeCode(cfg: OidcConfig, code: string, verifier: string, fetchFn: FetchFn): Promise<TokenSet> {
  const form = new URLSearchParams({
    grant_type: "authorization_code",
    client_id: cfg.clientId,
    code,
    redirect_uri: cfg.redirectUri,
    code_verifier: verifier,
  });
  return postToken(cfg, form, fetchFn);
}

export function refreshTokens(cfg: OidcConfig, refreshToken: string, fetchFn: FetchFn): Promise<TokenSet> {
  const form = new URLSearchParams({ grant_type: "refresh_token", client_id: cfg.clientId, refresh_token: refreshToken });
  return postToken(cfg, form, fetchFn);
}

export function buildLogoutUrl(cfg: OidcConfig, idToken: string | null): string {
  const url = new URL(`${cfg.issuer}/protocol/openid-connect/logout`);
  url.searchParams.set("client_id", cfg.clientId);
  url.searchParams.set("post_logout_redirect_uri", cfg.redirectUri);
  if (idToken) url.searchParams.set("id_token_hint", idToken);
  return url.toString();
}

/** Chỉ cho quay lại đường dẫn nội bộ của cổng quản trị. */
export function safeAdminReturn(path: string | null | undefined): string {
  if (!path || !path.startsWith("/admin") || path.startsWith("//")) return "/admin";
  return path;
}
